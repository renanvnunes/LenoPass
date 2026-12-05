using System.Net;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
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

    public SecurityView(VaultSession session, AppSettings settings)
    {
        _session = session;
        _settings = settings;
        InitializeComponent();

        VersionText.Text = $"Versão {UpdateService.CurrentVersion}";
        AppCard.IsVisible = UpdateService.IsSupported;
        AutoUpdateSwitch.IsChecked = settings.AutoUpdate;
        AutoUpdateSwitch.IsCheckedChanged += (_, _) =>
        {
            _settings.AutoUpdate = AutoUpdateSwitch.IsChecked == true;
            _settings.Save();
        };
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
