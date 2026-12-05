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
        vault.Locked += () =>
        {
            session.Dispose();
            ShowLogin();
        };
        Host.Content = vault;
    }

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
