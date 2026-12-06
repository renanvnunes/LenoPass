using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LenoPass.Services;

namespace LenoPass.Views;

/// <summary>Cofre aberto: barra lateral (Cofre, Segurança, Bloquear) e a página escolhida.</summary>
public partial class VaultView : UserControl
{
    private static readonly TimeSpan IdleLock = TimeSpan.FromMinutes(5);

    private readonly VaultSession _session;
    private readonly DispatcherTimer _idleTimer;
    private readonly EntriesView _entries;
    private readonly SecurityView _security;
    private bool _locked;
    private TopLevel? _topLevel;

    public event Action? Locked;

    /// <summary>Atualiza a lista depois de uma mudança feita fora daqui (extensão do navegador).</summary>
    public void Reload() => _entries.Reload();

    public VaultView(VaultSession session, AppSettings settings)
    {
        _session = session;
        InitializeComponent();
        AccountLabel.Text = session.Email;

        _entries = new EntriesView(session);
        _security = new SecurityView(session, settings) { IsVisible = false };
        _entries.SessionExpired += Lock;
        _security.SessionExpired += Lock;
        _security.VaultChanged += _entries.Reload;
        Pages.Children.Add(_entries);
        Pages.Children.Add(_security);

        // Bloqueia sozinho depois de um tempo sem uso
        _idleTimer = new DispatcherTimer { Interval = IdleLock };
        _idleTimer.Tick += (_, _) => Lock();
        _idleTimer.Start();
        AddHandler(PointerMovedEvent, (_, _) => RestartIdle(), RoutingStrategies.Tunnel, handledEventsToo: true);

        // Atalhos valem na janela inteira, com o foco em qualquer lugar (ou em nenhum)
        AttachedToVisualTree += (_, _) =>
        {
            _topLevel = TopLevel.GetTopLevel(this);
            _topLevel?.AddHandler(KeyDownEvent, OnAnyKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _idleTimer.Stop();
            _topLevel?.RemoveHandler(KeyDownEvent, OnAnyKeyDown);
            _topLevel = null;
        };

        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 760;
            Sidebar.Classes.Set("compact", compact);
            Sidebar.Width = compact ? 60 : 208;
        };
    }

    private void OnAnyKeyDown(object? sender, KeyEventArgs e)
    {
        RestartIdle();
        if (e.Handled) return;
        if (e.Key == Key.L && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            Lock();
            return;
        }
        // Buscar e criar levam para o Cofre se estiver em Segurança
        if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.K or Key.N && !_entries.IsVisible)
            ShowPage(entries: true);
        if (_entries.IsVisible)
            _entries.HandleShortcut(e);
    }

    private void RestartIdle()
    {
        _idleTimer.Stop();
        _idleTimer.Start();
    }

    public async void Lock()
    {
        if (_locked) return;
        _locked = true;
        _idleTimer.Stop();
        await _session.LogoutAsync();
        Locked?.Invoke();
    }

    private void OnLock(object? sender, RoutedEventArgs e) => Lock();

    private void OnShowEntries(object? sender, RoutedEventArgs e) => ShowPage(entries: true);

    private void OnShowSecurity(object? sender, RoutedEventArgs e)
    {
        ShowPage(entries: false);
        _security.Refresh();
    }

    private void ShowPage(bool entries)
    {
        _entries.IsVisible = entries;
        _security.IsVisible = !entries;
        EntriesNav.Classes.Set("selected", entries);
        SecurityNav.Classes.Set("selected", !entries);
    }
}
