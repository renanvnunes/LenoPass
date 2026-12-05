using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace LenoPass.Views;

/// <summary>Copia textos; senhas e códigos saem da área de transferência sozinhos depois de um tempo.</summary>
public static class SecureClipboard
{
    public static readonly TimeSpan ClearAfter = TimeSpan.FromSeconds(30);

    /// <returns>false se não há área de transferência disponível.</returns>
    public static async Task<bool> CopyAsync(Control anchor, string? text, bool sensitive)
    {
        if (string.IsNullOrEmpty(text) || TopLevel.GetTopLevel(anchor)?.Clipboard is not { } clipboard)
            return false;
        await clipboard.SetTextAsync(text);
        if (sensitive)
            _ = ClearLaterAsync(clipboard, text);
        return true;
    }

    private static async Task ClearLaterAsync(IClipboard clipboard, string text)
    {
        await Task.Delay(ClearAfter);
        // Só limpa se ainda for o que copiamos (não apaga algo que o usuário copiou depois)
        if (await clipboard.TryGetTextAsync() == text)
            await clipboard.ClearAsync();
    }
}
