using Avalonia;
using Avalonia.Media;

namespace LenoPass.Views;

/// <summary>Recursos do App.axaml (ícones, cores, fontes) para views montadas no código.</summary>
internal static class AppResources
{
    public static T Get<T>(string key) where T : class =>
        Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) && value is T result
            ? result
            : throw new KeyNotFoundException(key);

    public static Geometry Icon(string key) => Get<Geometry>(key);
}
