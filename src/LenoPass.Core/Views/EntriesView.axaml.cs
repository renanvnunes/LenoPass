using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LenoPass.Api;
using LenoPass.Models;
using LenoPass.Services;

namespace LenoPass.Views;

/// <summary>Página Cofre: lista com busca e edição da entrada escolhida.</summary>
public partial class EntriesView : UserControl
{
    // Abaixo disso mostra só a lista ou só a entrada (celular, janela estreita)
    private const double NarrowWidth = 720;

    private readonly VaultSession _session;
    private VaultEntry? _editing;
    private bool _narrow;

    // Ícones dos sites, buscados em segundo plano enquanto o cofre está aberto
    private static readonly TimeSpan IconRetry = TimeSpan.FromDays(30);
    private const int IconParallelism = 4;
    private readonly CancellationTokenSource _iconsCts = new();
    private bool _fillingIcons, _fillIconsAgain;

    public event Action? SessionExpired;

    public EntriesView(VaultSession session)
    {
        _session = session;
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => RefreshList();
        TitleBox.TextChanged += (_, _) =>
            EditorInitial.Text = string.IsNullOrWhiteSpace(TitleBox.Text) ? "?" : TitleBox.Text.Trim()[..1].ToUpperInvariant();
        // O aviso de campo obrigatório some assim que o usuário digita
        foreach (var box in new[] { UsernameBox, PasswordBox })
            box.TextChanged += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(box.Text)) box.Classes.Remove("invalid");
            };
        SizeChanged += (_, e) => SetNarrow(e.NewSize.Width < NarrowWidth);
        AttachedToVisualTree += (_, _) => FillIcons();
        DetachedFromVisualTree += (_, _) => _iconsCts.Cancel(); // bloqueou: para de buscar
        RefreshList();
    }

    /// <summary>Atalhos da página, recebidos da janela inteira (ver VaultView).</summary>
    public void HandleShortcut(KeyEventArgs e)
    {
        if (ConfirmOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                ConfirmOverlay.IsVisible = false;
                e.Handled = true;
            }
            return; // com a confirmação aberta, os atalhos ficam parados
        }
        if (e.KeyModifiers != KeyModifiers.Control) return;
        switch (e.Key)
        {
            case Key.K: FocusSearch(); e.Handled = true; break;
            case Key.N: OnNew(null, new RoutedEventArgs()); e.Handled = true; break;
            case Key.S when Editor.IsVisible: OnSave(null, new RoutedEventArgs()); e.Handled = true; break;
        }
    }

    /// <summary>O cofre mudou fora desta página (importação).</summary>
    public void Reload()
    {
        // Se o cofre foi recarregado, a entrada aberta é de uma cópia antiga: fecha para não duplicar ao salvar
        if (_editing is not null && DeleteButton.IsVisible && !_session.Data.Entries.Contains(_editing))
            CloseEditor();
        RefreshList();
        FillIcons(); // entrada nova vinda da importação ou da extensão
    }

    public void FocusSearch()
    {
        if (_narrow && _editing is not null) CloseEditor(); // na tela estreita, a busca fica na lista
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    // ───────────── Layout ─────────────

    private void SetNarrow(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        Body.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(300);
        Body.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        UpdatePanes();
    }

    /// <summary>Na tela estreita, a entrada aberta ocupa o lugar da lista.</summary>
    private void UpdatePanes()
    {
        var showDetail = _narrow && _editing is not null;
        Grid.SetColumn(DetailPane, showDetail ? 0 : 1);
        ListPane.IsVisible = !showDetail;
        DetailPane.IsVisible = !_narrow || showDetail;
        DetailPane.Margin = _narrow ? new Avalonia.Thickness(0) : new Avalonia.Thickness(16, 0, 0, 0);
        BackButton.IsVisible = _narrow;
    }

    private void OnBack(object? sender, RoutedEventArgs e) => CloseEditor();

    // ───────────── Lista ─────────────

    private void RefreshList()
    {
        var query = SearchBox.Text?.Trim() ?? "";
        var items = _session.Data.Entries
            .Where(x => query == "" ||
                        x.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        x.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        x.Url.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.DisplayTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();
        EntryList.ItemsSource = items;
        EntryList.SelectedItem = _editing is not null && items.Contains(_editing) ? _editing : null;

        var total = _session.Data.Entries.Count;
        CountText.Text = total == 1 ? "1 item" : $"{total} itens";
        EmptyListText.IsVisible = items.Count == 0;
        EmptyListText.Text = total == 0 ? "Seu cofre está vazio.\nClique em Nova para guardar a primeira senha." : "Nada encontrado.";
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (EntryList.SelectedItem is VaultEntry entry && entry != _editing) Edit(entry);
    }

    private void OnNew(object? sender, RoutedEventArgs e)
    {
        EntryList.SelectedItem = null;
        Edit(new VaultEntry());
        TitleBox.Focus();
    }

    private void Edit(VaultEntry entry)
    {
        _editing = entry;
        TitleBox.Text = entry.Title;
        UsernameBox.Text = entry.Username;
        PasswordBox.Text = entry.Password;
        UrlBox.Text = entry.Url;
        NotesBox.Text = entry.Notes;
        ShowEditorIcon();
        RevealButton.IsChecked = false;
        SetStatus("");
        UsernameBox.Classes.Remove("invalid");
        PasswordBox.Classes.Remove("invalid");
        DeleteButton.IsVisible = _session.Data.Entries.Contains(entry);
        EmptyDetail.IsVisible = false;
        if (Editor.IsVisible)
        {
            // Já aberto: repete o fade trocando a classe (a animação roda quando o estilo volta a valer)
            Editor.Classes.Remove("enter");
            Dispatcher.UIThread.Post(() => Editor.Classes.Add("enter"), DispatcherPriority.Background);
        }
        Editor.IsVisible = true;
        UpdatePanes();
    }

    private void CloseEditor()
    {
        _editing = null;
        EntryList.SelectedItem = null;
        Editor.IsVisible = false;
        EmptyDetail.IsVisible = true;
        UpdatePanes();
    }

    // ───────────── Edição ─────────────

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (_editing is null || !ValidateRequired()) return;
        _editing.Title = TitleBox.Text?.Trim() ?? "";
        _editing.Username = UsernameBox.Text ?? "";
        _editing.Password = PasswordBox.Text ?? "";
        _editing.Url = UrlBox.Text?.Trim() ?? "";
        _editing.Notes = NotesBox.Text ?? "";
        _editing.Updated = DateTimeOffset.UtcNow;
        if (!_session.Data.Entries.Contains(_editing))
            _session.Data.Entries.Add(_editing);

        if (await SaveVault())
        {
            SetStatus("Salvo");
            DeleteButton.IsVisible = true;
            RefreshList();
            FillIcons(); // site novo ou trocado: busca o ícone
        }
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (_editing is null) return;
        ConfirmText.Text = $"“{_editing.DisplayTitle}” será apagado do cofre em todos os aparelhos. Não dá para desfazer.";
        ConfirmOverlay.IsVisible = true;
        CancelDeleteButton.Focus(); // Enter por engano cancela, não exclui
    }

    private void OnCancelDelete(object? sender, RoutedEventArgs e) => ConfirmOverlay.IsVisible = false;

    // Clique fora do cartão cancela
    private void OnOverlayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == ConfirmOverlay) ConfirmOverlay.IsVisible = false;
    }

    private async void OnConfirmDelete(object? sender, RoutedEventArgs e)
    {
        ConfirmOverlay.IsVisible = false;
        if (_editing is null) return;
        _session.Data.Entries.Remove(_editing);
        if (await SaveVault())
        {
            CloseEditor();
            RefreshList();
        }
    }

    /// <summary>Usuário e senha são obrigatórios: marca os campos vazios e foca o primeiro.</summary>
    private bool ValidateRequired()
    {
        var missing = new List<TextBox>();
        foreach (var box in new[] { UsernameBox, PasswordBox })
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                box.Classes.Add("invalid");
                missing.Add(box);
            }
        }
        if (missing.Count == 0) return true;

        missing[0].Focus();
        SetStatus(missing.Count == 2 ? "Preencha usuário e senha" : $"Preencha {(missing[0] == UsernameBox ? "o usuário" : "a senha")}", error: true);
        return false;
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Classes.Set("error", error);
        StatusText.Classes.Set("muted", !error);
    }

    /// <returns>true se o servidor aceitou.</returns>
    private async Task<bool> SaveVault()
    {
        SaveButton.IsEnabled = false;
        try
        {
            await _session.SaveAsync();
            return true;
        }
        catch (ApiException ex) when (ex.Code == ApiErrors.Conflict)
        {
            // Outro aparelho salvou antes: recarrega para não sobrescrever (a alteração local se perde)
            await _session.ReloadAsync();
            CloseEditor();
            RefreshList();
            CountText.Text = "O cofre mudou em outro aparelho e foi recarregado. Refaça a alteração.";
        }
        catch (ApiException ex) when (ex.Status == HttpStatusCode.Unauthorized)
        {
            SessionExpired?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            SetStatus("Sem conexão: não salvou", error: true);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
        return false;
    }

    private void OnRevealChanged(object? sender, RoutedEventArgs e)
    {
        var reveal = RevealButton.IsChecked == true;
        PasswordBox.PasswordChar = reveal ? '\0' : '•';
        RevealIcon.Data = AppResources.Icon(reveal ? "IconEyeOff" : "IconEye");
    }

    private void OnGenerate(object? sender, RoutedEventArgs e)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*-_=+?";
        PasswordBox.Text = RandomNumberGenerator.GetString(chars, 20);
        RevealButton.IsChecked = true;
    }

    private async void OnCopyUsername(object? sender, RoutedEventArgs e)
    {
        if (await SecureClipboard.CopyAsync(this, UsernameBox.Text, sensitive: false))
            SetStatus("Usuário copiado");
    }

    private async void OnCopyPassword(object? sender, RoutedEventArgs e)
    {
        if (await SecureClipboard.CopyAsync(this, PasswordBox.Text, sensitive: true))
            SetStatus($"Senha copiada (some em {SecureClipboard.ClearAfter.TotalSeconds:0} s)");
    }

    // ───────────── Ícones ─────────────

    private void ShowEditorIcon()
    {
        var image = _editing?.IconImage;
        EditorIcon.Source = image;
        EditorIconTile.IsVisible = image is not null;
    }

    private static bool NeedsIcon(VaultEntry entry)
    {
        var host = FaviconService.HostOf(entry.Url);
        if (host is null) return false;
        if (entry.IconHost != host) return true; // nunca buscou ou o site mudou
        return entry.Icon is null && (entry.IconChecked is null || DateTimeOffset.UtcNow - entry.IconChecked > IconRetry);
    }

    /// <summary>
    /// Busca os ícones que faltam (um por site, alguns em paralelo) e salva o cofre uma vez no fim.
    /// Falhas são silenciosas: sem rede ou com conflito, tenta de novo no próximo desbloqueio.
    /// </summary>
    private async void FillIcons()
    {
        if (_fillingIcons)
        {
            _fillIconsAgain = true;
            return;
        }
        _fillingIcons = true;
        var ct = _iconsCts.Token;
        try
        {
            do
            {
                _fillIconsAgain = false;
                var sites = _session.Data.Entries.Where(NeedsIcon).GroupBy(e => FaviconService.HostOf(e.Url)!).ToList();
                if (sites.Count == 0) break;

                using var gate = new SemaphoreSlim(IconParallelism);
                await Task.WhenAll(sites.Select(async site =>
                {
                    await gate.WaitAsync(ct);
                    string? icon;
                    try
                    {
                        icon = await Task.Run(() => FaviconService.FetchAsync(site.Key, ct), ct);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        icon = null;
                    }
                    finally
                    {
                        gate.Release();
                    }

                    // De volta na thread da interface
                    foreach (var entry in site)
                    {
                        if (FaviconService.HostOf(entry.Url) != site.Key) continue; // trocou de site no meio
                        if (icon is not null || entry.IconHost != site.Key) entry.Icon = icon;
                        entry.IconHost = site.Key;
                        entry.IconChecked = DateTimeOffset.UtcNow;
                        if (entry == _editing) ShowEditorIcon();
                    }
                }));

                await _session.SaveAsync();
            } while (_fillIconsAgain && !ct.IsCancellationRequested);
        }
        catch (Exception e)
        {
            if (e is not OperationCanceledException)
                Console.Error.WriteLine($"[LenoPass] ícones: {e.Message}");
        }
        finally
        {
            _fillingIcons = false;
        }
    }
}
