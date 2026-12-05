using Avalonia.Controls;

namespace LenoPass.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // CanMaximize já tira a opção, mas alguns gerenciadores de janela (duplo clique, Super+↑) maximizam mesmo assim
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && WindowState is WindowState.Maximized or WindowState.FullScreen)
                WindowState = WindowState.Normal;
        };
    }
}
