using System.Net;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LenoPass.Api;
using LenoPass.Services;

namespace LenoPass.Views;

/// <summary>Página Segurança: 2FA e códigos de recuperação, troca da senha mestra e aparelhos.</summary>
public partial class SecurityView : UserControl
{
    private readonly VaultSession _session;
    private readonly AppSettings _settings;
    private string[] _recoveryCodes = [];

    public event Action? SessionExpired;

    /// <summary>O cofre mudou por aqui (importação): a lista precisa ser atualizada.</summary>
    public event Action? VaultChanged;

    public SecurityView(VaultSession session, AppSettings settings)
    {
        _session = session;
        _settings = settings;
        InitializeComponent();

        VersionText.Text = $"Versão {UpdateService.CurrentVersion}";
        AppCard.IsVisible = UpdateService.IsSupported;
        BrowserCard.IsVisible = !OperatingSystem.IsAndroid();
        ShowBrowsers();
        AutoUpdateSwitch.IsChecked = settings.AutoUpdate;
        AutoUpdateSwitch.IsCheckedChanged += (_, _) =>
        {
            _settings.AutoUpdate = AutoUpdateSwitch.IsChecked == true;
            _settings.Save();
        };
    }

    // ───────────── Navegador ─────────────

    private void ShowBrowsers()
    {
        var count = _settings.BrowserKeys.Count;
        BrowserText.Text = count switch
        {
            0 => "Nenhuma extensão conectada. Instale a extensão do LenoPass no Chrome, Edge ou Brave e clique em Conectar nela.",
            1 => "1 extensão conectada. Ela preenche logins enquanto este app estiver aberto e desbloqueado.",
            _ => $"{count} extensões conectadas. Elas preenchem logins enquanto este app estiver aberto e desbloqueado.",
        };
        BrowserRevokeButton.IsVisible = count > 0;
    }

    private void OnRevokeBrowsers(object? sender, RoutedEventArgs e)
    {
        _settings.BrowserKeys.Clear();
        _settings.Save();
        ShowBrowsers();
    }

    // ───────────── Aplicativo ─────────────

    private async void OnCheckUpdate(object? sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        Show(UpdateMessage, "Buscando…");
        var result = await UpdateService.CheckAsync(_settings);
        CheckUpdateButton.IsEnabled = true;
        if (result.Error is { } error)
            Show(UpdateMessage, error, error: true);
        else if (result.Update is { } update)
            Show(UpdateMessage, $"Versão {update.Version} disponível: use o botão Atualizar no topo da janela.");
        else
            Show(UpdateMessage, "Você já está na versão mais recente.");
    }

    /// <summary>Recarrega status do 2FA e aparelhos (chamado ao abrir a página).</summary>
    public async void Refresh()
    {
        ShowBrowsers();
        await Call(async () =>
        {
            var account = await _session.Api.GetAccountAsync();
            ShowTotpStatus(account.TotpEnabled, account.RecoveryCodesLeft);
            ShowDevices(await _session.Api.GetDevicesAsync());
        });
    }

    /// <summary>Executa uma chamada à API tratando sessão expirada e falta de conexão.</summary>
    private async Task<bool> Call(Func<Task> action, TextBlock? errorTarget = null)
    {
        var target = errorTarget ?? PageError;
        PageError.IsVisible = false;
        try
        {
            await action();
            return true;
        }
        catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized && ex.Code != ApiErrors.InvalidCredentials)
        {
            SessionExpired?.Invoke();
        }
        catch (ApiException ex)
        {
            Show(target, ex.Code switch
            {
                ApiErrors.InvalidTotp => "Código inválido. Confira se o relógio do celular está certo.",
                ApiErrors.InvalidCredentials => "Senha atual incorreta.",
                ApiErrors.Conflict => "O cofre mudou em outro aparelho. Bloqueie, entre de novo e tente outra vez.",
                _ => $"Erro do servidor: {ex.Code}",
            }, error: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Show(target, "Sem conexão com o servidor.", error: true);
        }
        return false;
    }

    private static void Show(TextBlock target, string text, bool error = false)
    {
        target.Text = text;
        target.Classes.Set("error", error);
        target.Classes.Set("muted", !error);
        target.IsVisible = true;
    }

    // ───────────── 2FA ─────────────

    private void ShowTotpStatus(bool enabled, int recoveryLeft)
    {
        TotpStatus.Classes.Set("on", enabled);
        TotpStatusText.Text = enabled ? "Ativada" : "Desativada";
        TotpSetupButton.Content = enabled ? "Trocar de celular" : "Ativar";
        RecoveryLeftText.IsVisible = enabled;
        RecoveryLeftText.Text = recoveryLeft == 1
            ? "1 código de recuperação restante."
            : $"{recoveryLeft} códigos de recuperação restantes.";
    }

    private async void OnSetupTotp(object? sender, RoutedEventArgs e)
    {
        TotpMessage.IsVisible = false;
        await Call(async () =>
        {
            var setup = await _session.Api.SetupTotpAsync();
            // Em grupos de 4, mais fácil de digitar no celular
            TotpSecretText.Text = string.Join(' ', setup.Secret.Chunk(4).Select(c => new string(c)));
            TotpQr.Text = setup.Uri;
            TotpCodeBox.Text = "";
            TotpSetupPanel.IsVisible = true;
            TotpSetupButton.IsVisible = false;
            TotpCodeBox.Focus();
        }, TotpMessage);
    }

    private async void OnEnableTotp(object? sender, RoutedEventArgs e)
    {
        await Call(async () =>
        {
            var result = await _session.Api.EnableTotpAsync(TotpCodeBox.Text?.Trim() ?? "");
            _session.MarkTotpEnabled();
            TotpSetupPanel.IsVisible = false;
            TotpSetupButton.IsVisible = true;
            TotpMessage.IsVisible = false;
            TotpQr.Text = null; // o segredo não fica na tela depois de ativar
            ShowTotpStatus(true, result.RecoveryCodes.Length);
            ShowRecoveryCodes(result.RecoveryCodes);
        }, TotpMessage);
    }

    private void OnCancelTotp(object? sender, RoutedEventArgs e)
    {
        TotpQr.Text = null;
        TotpSetupPanel.IsVisible = false;
        TotpSetupButton.IsVisible = true;
        TotpMessage.IsVisible = false;
    }

    private async void OnCopySecret(object? sender, RoutedEventArgs e) =>
        await SecureClipboard.CopyAsync(this, TotpSecretText.Text?.Replace(" ", ""), sensitive: true);

    private void ShowRecoveryCodes(string[] codes)
    {
        _recoveryCodes = codes;
        RecoveryCodes.Children.Clear();
        foreach (var code in codes)
        {
            RecoveryCodes.Children.Add(new Border
            {
                Classes = { "code" },
                Child = new SelectableTextBlock { Text = code, FontFamily = AppResources.Get<FontFamily>("AppMonoFont") },
            });
        }
        RecoveryPanel.IsVisible = true;
    }

    private async void OnCopyRecovery(object? sender, RoutedEventArgs e) =>
        await SecureClipboard.CopyAsync(this, string.Join(Environment.NewLine, _recoveryCodes), sensitive: true);

    private void OnHideRecovery(object? sender, RoutedEventArgs e)
    {
        _recoveryCodes = [];
        RecoveryCodes.Children.Clear();
        RecoveryPanel.IsVisible = false;
    }

    // ───────────── Senha mestra ─────────────

    private async void OnChangePassword(object? sender, RoutedEventArgs e)
    {
        var current = CurrentPasswordBox.Text ?? "";
        var next = NewPasswordBox.Text ?? "";
        if (current == "" || next == "")
        {
            Show(PasswordMessage, "Preencha a senha atual e a nova.", error: true);
            return;
        }
        if (next.Length < 12)
        {
            Show(PasswordMessage, "A nova senha precisa ter pelo menos 12 caracteres.", error: true);
            return;
        }
        if (next != ConfirmPasswordBox.Text)
        {
            Show(PasswordMessage, "A confirmação não bate com a nova senha.", error: true);
            return;
        }

        ChangePasswordButton.IsEnabled = false;
        Show(PasswordMessage, "Recifrando o cofre…");
        var changed = false;
        var ok = await Call(async () => changed = await _session.ChangePasswordAsync(current, next), PasswordMessage);
        ChangePasswordButton.IsEnabled = true;

        if (changed)
        {
            CurrentPasswordBox.Text = NewPasswordBox.Text = ConfirmPasswordBox.Text = "";
            Show(PasswordMessage, "Senha trocada. Os outros aparelhos foram desconectados.");
        }
        else if (ok) // a chamada não falhou: a senha atual não confere
        {
            Show(PasswordMessage, "Senha atual incorreta.", error: true);
        }
    }

    // ───────────── Exportar e importar ─────────────

    private const long MaxImportBytes = 20 * 1024 * 1024;
    private static readonly FilePickerFileType CsvType = new("CSV") { Patterns = ["*.csv"], MimeTypes = ["text/csv"] };

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage) return;
        if (string.IsNullOrEmpty(ExportPasswordBox.Text))
        {
            Show(TransferMessage, "Digite a senha mestra para exportar.", error: true);
            ExportPasswordBox.Focus();
            return;
        }

        ExportButton.IsEnabled = false;
        try
        {
            Show(TransferMessage, "Conferindo a senha…");
            if (!await _session.VerifyPasswordAsync(ExportPasswordBox.Text))
            {
                Show(TransferMessage, "Senha mestra incorreta.", error: true);
                return;
            }
            ExportPasswordBox.Text = "";

            IStorageFile? file;
            using (ProcessHardening.SuspendForPortal())
                file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Exportar senhas",
                    SuggestedFileName = $"lenopass-{DateTime.Now:yyyy-MM-dd}.csv",
                    DefaultExtension = "csv",
                    FileTypeChoices = [CsvType],
                    ShowOverwritePrompt = true,
                });
            if (file is null)
            {
                TransferMessage.IsVisible = false;
                return;
            }

            await using (var stream = await file.OpenWriteAsync())
            {
                if (stream.CanSeek) stream.SetLength(0);
                await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                await writer.WriteAsync(VaultCsv.Export(_session.Data.Entries));
            }
            // Só o dono lê o arquivo (no Linux)
            if (!OperatingSystem.IsWindows() && file.TryGetLocalPath() is { } path)
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            var count = _session.Data.Entries.Count;
            Show(TransferMessage, $"{count} {(count == 1 ? "item exportado" : "itens exportados")} para {file.Name}. O arquivo não é criptografado: apague quando não precisar mais.");
        }
        catch (Exception ex)
        {
            Show(TransferMessage, $"Não foi possível gravar o arquivo: {ex.Message}", error: true);
        }
        finally
        {
            ExportButton.IsEnabled = true;
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) return;
        IReadOnlyList<IStorageFile> files;
        try
        {
            using (ProcessHardening.SuspendForPortal())
                files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Importar senhas",
                    AllowMultiple = false,
                    FileTypeFilter = [CsvType, FilePickerFileTypes.All],
                });
        }
        catch (Exception ex)
        {
            Show(TransferMessage, $"Não foi possível abrir o seletor de arquivos: {ex.Message}", error: true);
            return;
        }
        if (files.Count == 0) return;

        ImportButton.IsEnabled = false;
        try
        {
            string text;
            await using (var stream = await files[0].OpenReadAsync())
            {
                if (stream.CanSeek && stream.Length > MaxImportBytes)
                {
                    Show(TransferMessage, "Arquivo grande demais (máximo 20 MB).", error: true);
                    return;
                }
                using var reader = new StreamReader(stream); // detecta UTF-8 com ou sem BOM
                text = await reader.ReadToEndAsync();
            }

            var import = VaultCsv.Import(text);
            Show(TransferMessage, "Importando…");
            var added = 0;
            var saved = await Call(async () =>
            {
                try
                {
                    added = await MergeAndSave(import.Entries);
                }
                catch (ApiException ex) when (ex.Code == ApiErrors.Conflict)
                {
                    // Outro aparelho salvou antes: pega a versão atual e mescla de novo
                    await _session.ReloadAsync();
                    VaultChanged?.Invoke();
                    added = await MergeAndSave(import.Entries);
                }
            }, TransferMessage);
            if (!saved) return;

            if (added == 0)
            {
                Show(TransferMessage, import.Entries.Count == 0
                    ? "Nenhum login encontrado no arquivo."
                    : "Todos os itens do arquivo já estão no cofre.");
                return;
            }
            var repeated = import.Entries.Count - added;
            VaultChanged?.Invoke();
            var msg = added == 1 ? "1 item importado" : $"{added} itens importados";
            if (repeated > 0) msg += $", {repeated} já existia{(repeated == 1 ? "" : "m")}";
            if (import.Skipped > 0) msg += $", {import.Skipped} sem usuário e senha ignorado{(import.Skipped == 1 ? "" : "s")}";
            Show(TransferMessage, msg + ".");
        }
        catch (FormatException ex)
        {
            Show(TransferMessage, ex.Message, error: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(TransferMessage, $"Não foi possível ler o arquivo: {ex.Message}", error: true);
        }
        finally
        {
            ImportButton.IsEnabled = true;
        }
    }

    /// <returns>Quantos itens eram novos. Se o servidor recusar, o cofre local volta ao que era.</returns>
    private async Task<int> MergeAndSave(List<Models.VaultEntry> incoming)
    {
        var seen = _session.Data.Entries.Select(VaultCsv.LoginKey).ToHashSet();
        var fresh = incoming.Where(n => seen.Add(VaultCsv.LoginKey(n))).ToList(); // também tira repetidos do próprio arquivo
        if (fresh.Count == 0) return 0;
        _session.Data.Entries.AddRange(fresh);
        try
        {
            await _session.SaveAsync();
        }
        catch
        {
            foreach (var entry in fresh) _session.Data.Entries.Remove(entry);
            throw;
        }
        return fresh.Count;
    }

    // ───────────── Aparelhos ─────────────

    private void ShowDevices(List<DeviceInfo> devices)
    {
        DeviceList.Children.Clear();
        foreach (var device in devices)
            DeviceList.Children.Add(DeviceRow(device));
    }

    private Control DeviceRow(DeviceInfo device)
    {
        var icon = new Icon
        {
            Data = AppResources.Icon(device.Name.StartsWith("Android", StringComparison.Ordinal) ? "IconPhone" : "IconMonitor"),
            Foreground = AppResources.Get<IBrush>("AppTextSecondaryBrush"),
        };
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        name.Children.Add(new TextBlock { Text = device.Name, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center });
        if (device.Current)
            name.Children.Add(new Border { Classes = { "tag-chip" }, Margin = new Thickness(0), Child = new TextBlock { Text = "Este aparelho" } });

        var info = new StackPanel { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(name);
        info.Children.Add(new TextBlock
        {
            Classes = { "muted" },
            Text = $"Último acesso {FormatDate(device.LastUsed)} · conectado em {FormatDate(device.Created)}",
        });

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 6) };
        row.Children.Add(icon);
        Grid.SetColumn(info, 1);
        row.Children.Add(info);

        if (!device.Current)
        {
            var remove = new Button { Classes = { "ghost" }, Content = "Remover", VerticalAlignment = VerticalAlignment.Center };
            remove.Click += async (_, _) =>
            {
                remove.IsEnabled = false;
                if (await Call(() => _session.Api.DeleteDeviceAsync(device.Id)))
                    DeviceList.Children.Remove(row);
                else
                    remove.IsEnabled = true;
            };
            Grid.SetColumn(remove, 2);
            row.Children.Add(remove);
        }
        return row;
    }

    private static string FormatDate(long unixSeconds)
    {
        var date = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
        var days = (DateTimeOffset.Now.Date - date.Date).Days;
        return days switch
        {
            0 => $"hoje às {date:HH:mm}",
            1 => $"ontem às {date:HH:mm}",
            _ => date.ToString("dd/MM/yyyy"),
        };
    }
}
