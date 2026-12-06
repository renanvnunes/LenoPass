using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using LenoPass.Services;
using LenoPass.Views;

namespace LenoPass;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private SingleInstance? _ipc;
    private BrowserBridge? _browser;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        SemiPalette.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _mainWindow = new MainWindow();
            _mainWindow.Closing += OnMainWindowClosing;
            desktop.MainWindow = _mainWindow;
            // A janela escondida na bandeja não conta como "fechada": só o Sair encerra
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) =>
            {
                _ipc?.Dispose();
                _browser?.Dispose();
            };

            SetupTrayIcon();
            // Abrir o LenoPass de novo (menu, atalho) mostra esta janela em vez de abrir outro app
            try { _ipc = SingleInstance.StartServer(cmd => Dispatcher.UIThread.Post(() => HandleCommand(cmd))); }
            catch (Exception ex) { Console.Error.WriteLine($"[LenoPass] instância única indisponível: {ex.Message}"); }

            // Extensão do navegador: registra o host e atende os pedidos dela
            _ = Task.Run(BrowserIntegration.Register);
            var main = _mainWindow.MainContent;
            try
            {
                _browser = new BrowserBridge(main.Settings, () => main.CurrentSession,
                    async (browser, code) =>
                    {
                        ShowMainWindow();
                        return await main.ConfirmBrowserAsync(browser, code);
                    },
                    ShowMainWindow,
                    main.RefreshVault);
            }
            catch (Exception ex) { Console.Error.WriteLine($"[LenoPass] extensão do navegador indisponível: {ex.Message}"); }
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = new MainView();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void HandleCommand(string command)
    {
        switch (command)
        {
            case "show": ShowMainWindow(); break;
            case "lock": _mainWindow?.MainContent.LockVault(); break;
        }
    }

    private void SetupTrayIcon()
    {
        var menu = new NativeMenu();

        var open = new NativeMenuItem("Abrir");
        open.Click += (_, _) => ShowMainWindow();
        menu.Add(open);

        var lockItem = new NativeMenuItem("Bloquear");
        lockItem.Click += (_, _) => _mainWindow?.MainContent.LockVault();
        menu.Add(lockItem);

        menu.Add(new NativeMenuItemSeparator());

        var exit = new NativeMenuItem("Sair");
        exit.Click += (_, _) => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        menu.Add(exit);

        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://LenoPass.Core/Assets/lenopass.png"))),
            ToolTipText = "LenoPass",
            Menu = menu,
        };
        tray.Clicked += (_, _) => ToggleMainWindow();
        TrayIcon.SetIcons(this, [tray]);
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is { IsVisible: true, IsActive: true })
            _mainWindow.Hide();
        else
            ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    // Fechar a janela só esconde (o app continua na bandeja); sair de verdade é pelo menu da bandeja.
    // O cofre continua aberto escondido, mas se bloqueia sozinho depois do tempo sem uso.
    private void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
            return;
        e.Cancel = true;
        _mainWindow?.Hide();
    }
}
