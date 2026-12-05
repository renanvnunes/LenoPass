using Avalonia.Controls;
using LenoPass.Services;

namespace LenoPass.Views;

/// <summary>Raiz do app (janela no desktop, tela inteira no Android): alterna entre login e cofre.</summary>
public partial class MainView : UserControl
{
    private readonly AppSettings _settings = AppSettings.Load();

    public MainView()
    {
        InitializeComponent();
        ShowLogin();
    }

    private void ShowLogin()
    {
        var login = new LoginView(_settings);
        login.Unlocked += ShowVault;
        Host.Content = login;
    }

    private void ShowVault(VaultSession session)
    {
        var vault = new VaultView(session);
        vault.Locked += () =>
        {
            session.Dispose();
            ShowLogin();
        };
        Host.Content = vault;
    }
}
