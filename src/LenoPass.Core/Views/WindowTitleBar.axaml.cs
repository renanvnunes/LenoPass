using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace LenoPass.Views;

public partial class WindowTitleBar : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WindowTitleBar, string?>(nameof(Title));

    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<WindowTitleBar, object?>(nameof(Actions));

    public static readonly StyledProperty<bool> ShowMinimizeProperty =
        AvaloniaProperty.Register<WindowTitleBar, bool>(nameof(ShowMinimize), defaultValue: true);

    static WindowTitleBar()
    {
        TitleProperty.Changed.AddClassHandler<WindowTitleBar>((bar, e) => bar.TitleText.Text = e.NewValue as string);
        ActionsProperty.Changed.AddClassHandler<WindowTitleBar>((bar, e) => bar.ActionsPresenter.Content = e.NewValue);
        ShowMinimizeProperty.Changed.AddClassHandler<WindowTitleBar>((bar, e) => bar.MinimizeButton.IsVisible = e.NewValue is true);
    }

    public WindowTitleBar()
    {
        InitializeComponent();
        Bar.PointerPressed += OnBarPointerPressed;
        MinimizeButton.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                window.WindowState = WindowState.Minimized;
            }
        };
        CloseButton.Click += (_, _) => (TopLevel.GetTopLevel(this) as Window)?.Close();
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public bool ShowMinimize
    {
        get => GetValue(ShowMinimizeProperty);
        set => SetValue(ShowMinimizeProperty, value);
    }

    private void OnBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && TopLevel.GetTopLevel(this) is Window window)
        {
            window.BeginMoveDrag(e);
        }
    }
}
