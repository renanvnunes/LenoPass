using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LenoPass.Services;

namespace LenoPass.Views;

/// <summary>Raiz do app (janela no desktop, tela inteira no Android): alterna entre login e cofre.</summary>
public partial class MainView : UserControl
{
    private readonly AppSettings _settings = AppSettings.Load();
    private bool _updateDismissed;
    private TaskCompletionSource<bool>? _pairing;

    /// <summary>Configurações do app (uma instância só, para ninguém sobrescrever o que o outro salvou).</summary>
    public AppSettings Settings => _settings;

    /// <summary>Cofre aberto agora, ou null se está bloqueado.</summary>
    public VaultSession? CurrentSession { get; private set; }

    public MainView()
    {
        InitializeComponent();
        ShowLogin();

        if (UpdateService.IsSupported)
        {
            UpdateService.AvailableChanged += ShowUpdateBanner;
            // Busca ao abrir e, com o app aberto por dias, de novo a cada 6 h (respeitando o limite de 1 por dia)
            _ = UpdateService.AutoCheckAsync(_settings);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
            timer.Tick += (_, _) => _ = UpdateService.AutoCheckAsync(_settings);
            timer.Start();
        }
    }

    /// <summary>O cofre mudou fora das telas (extensão do navegador salvou um login).</summary>
    public void RefreshVault()
    {
        if (Host.Content is VaultView vault) vault.Reload();
    }

    /// <summary>Bloqueia o cofre, se estiver aberto (menu da bandeja).</summary>
    public void LockVault()
    {
        if (Host.Content is VaultView vault) vault.Lock();
    }

    private void ShowLogin()
    {
        var login = new LoginView(_settings);
        login.Unlocked += ShowVault;
        Host.Content = login;
    }

    private void ShowVault(VaultSession session)
    {
        var vault = new VaultView(session, _settings);
        CurrentSession = session;
        vault.Locked += () =>
        {
            CurrentSession = null;
            session.Dispose();
            ShowLogin();
        };
        Host.Content = vault;
    }

    // ───────────── Navegador ─────────────

    /// <summary>Mostra o pedido de pareamento da extensão e espera o usuário (recusa sozinho em 2 min).</summary>
    public async Task<bool> ConfirmBrowserAsync(string browser, string code)
    {
        _pairing?.TrySetResult(false);
        var pairing = _pairing = new TaskCompletionSource<bool>();
        PairTitle.Text = $"Conectar {browser}?";
        PairCode.Text = $"{code[..3]} {code[3..]}";
        PairOverlay.IsVisible = true;
        PairDenyButton.Focus(); // Enter por engano recusa

        var timeout = Task.Delay(TimeSpan.FromMinutes(2));
        var allowed = await Task.WhenAny(pairing.Task, timeout) == pairing.Task && pairing.Task.Result;
        if (_pairing == pairing)
        {
            PairOverlay.IsVisible = false;
            _pairing = null;
        }
        return allowed;
    }

    private void OnPairAllow(object? sender, RoutedEventArgs e) => _pairing?.TrySetResult(true);
    private void OnPairDeny(object? sender, RoutedEventArgs e) => _pairing?.TrySetResult(false);

    // ───────────── Atualização ─────────────

    private void ShowUpdateBanner()
    {
        var update = UpdateService.Available;
        UpdateBanner.IsVisible = update is not null && !_updateDismissed;
        if (update is null) return;
        UpdateText.Text = $"LenoPass {update.Version} disponível (você está na {UpdateService.CurrentVersion}).";
        UpdateButton.IsEnabled = UpdateLaterButton.IsEnabled = true;
        UpdateButton.Content = "Atualizar";
    }

    private void OnUpdateLater(object? sender, RoutedEventArgs e)
    {
        _updateDismissed = true; // volta a aparecer na próxima vez que o app abrir
        UpdateBanner.IsVisible = false;
    }

    private async void OnUpdate(object? sender, RoutedEventArgs e)
    {
        if (UpdateService.Available is not { } update) return;
        UpdateButton.IsEnabled = UpdateLaterButton.IsEnabled = false;
        UpdateButton.Content = "Baixando…";
        UpdateText.Text = OperatingSystem.IsWindows()
            ? $"Baixando o LenoPass {update.Version}. O app fecha e abre sozinho."
            : $"Baixando o LenoPass {update.Version}. O sistema vai pedir sua senha para instalar.";

        if (await UpdateService.InstallAsync(update) is { } error)
        {
            UpdateText.Text = error;
            UpdateButton.Content = "Tentar de novo";
            UpdateButton.IsEnabled = UpdateLaterButton.IsEnabled = true;
        }
    }
}
