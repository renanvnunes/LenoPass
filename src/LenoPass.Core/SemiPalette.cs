using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace LenoPass;

// Retints the Semi dark and light palettes with the app colors. Semi wires its component tokens to these brushes
// with StaticResource, so redefining the keys has no effect; changing the shared brush instances does.
public static class SemiPalette
{
    // Kept in step with the App*Brush tokens in App.axaml.
    private static readonly (string Key, string Color)[] DarkColors =
    [
        ("SemiColorPrimary", "#A78BFA"),
        ("SemiColorPrimaryPointerover", "#B9A2FB"),
        ("SemiColorPrimaryActive", "#9575F0"),
        ("SemiColorPrimaryDisabled", "#4A4060"),
        // These three keep Semi's own opacity (0.2 / 0.3 / 0.4) over the new color.
        ("SemiColorPrimaryLight", "#A78BFA"),
        ("SemiColorPrimaryLightPointerover", "#A78BFA"),
        ("SemiColorPrimaryLightActive", "#A78BFA"),
        ("SemiColorFocusBorder", "#A78BFA"),
        ("SemiColorLink", "#C4B5FD"),
        ("SemiColorLinkPointerover", "#DDD6FE"),
        ("SemiColorLinkActive", "#A78BFA"),
        ("SemiColorLinkVisited", "#C4B5FD"),
        ("SemiColorBackground0", "#181818"),
        ("SemiColorBackground1", "#1E1E1E"),
        ("SemiColorBackground2", "#222222"),
        ("SemiColorBackground3", "#2A2A2A"),
        ("SemiColorBackground4", "#333333"),
        ("SemiColorText0", "#ECECF1"),
    ];

    private static readonly (string Key, string Color)[] LightColors =
    [
        ("SemiColorPrimary", "#6E4FD8"),
        ("SemiColorPrimaryPointerover", "#5F42C4"),
        ("SemiColorPrimaryActive", "#5236B0"),
        ("SemiColorPrimaryDisabled", "#C9BEF5"),
        ("SemiColorPrimaryLight", "#6E4FD8"),
        ("SemiColorPrimaryLightPointerover", "#6E4FD8"),
        ("SemiColorPrimaryLightActive", "#6E4FD8"),
        ("SemiColorFocusBorder", "#6E4FD8"),
        ("SemiColorLink", "#5B3FC4"),
        ("SemiColorLinkPointerover", "#6E4FD8"),
        ("SemiColorLinkActive", "#5236B0"),
        ("SemiColorLinkVisited", "#5B3FC4"),
        ("SemiColorBackground0", "#EEEEF3"),
        ("SemiColorBackground1", "#FFFFFF"),
        ("SemiColorBackground2", "#F2F2F6"),
        ("SemiColorBackground3", "#E4E4EA"),
        ("SemiColorBackground4", "#D9D9E0"),
        ("SemiColorText0", "#17171C"),
    ];

    public static void Apply(Application application)
    {
        Apply(application, ThemeVariant.Dark, DarkColors);
        Apply(application, ThemeVariant.Light, LightColors);
    }

    private static void Apply(Application application, ThemeVariant variant, (string Key, string Color)[] colors)
    {
        foreach (var (key, color) in colors)
        {
            if (application.Styles.TryGetResource(key, variant, out var value) && value is SolidColorBrush brush)
            {
                brush.Color = Color.Parse(color);
            }
        }
    }
}
