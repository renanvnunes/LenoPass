using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using QRCoder;

namespace LenoPass.Views;

/// <summary>QR code desenhado como vetor (nítido em qualquer escala), preto sobre branco para os leitores de câmera.</summary>
public sealed class QrCodeView : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<QrCodeView, string?>(nameof(Text));

    private List<BitArray>? _modules;

    static QrCodeView()
    {
        AffectsRender<QrCodeView>(TextProperty);
        TextProperty.Changed.AddClassHandler<QrCodeView>((view, _) => view.Encode());
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void Encode()
    {
        if (string.IsNullOrEmpty(Text))
        {
            _modules = null;
            return;
        }
        using var generator = new QRCodeGenerator();
        // Inclui a margem branca de 4 módulos que os leitores precisam
        _modules = generator.CreateQrCode(Text, QRCodeGenerator.ECCLevel.M).ModuleMatrix;
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        context.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size), 10, 10);
        if (_modules is null) return;

        var count = _modules.Count;
        // Módulos com tamanho inteiro em pixels: sem fiapos entre quadrados vizinhos
        var module = Math.Floor(size / count);
        var offset = Math.Floor((size - module * count) / 2);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            for (var y = 0; y < count; y++)
            for (var x = 0; x < count; x++)
            {
                if (!_modules[y][x]) continue;
                var left = offset + x * module;
                var top = offset + y * module;
                ctx.BeginFigure(new Point(left, top), true);
                ctx.LineTo(new Point(left + module, top));
                ctx.LineTo(new Point(left + module, top + module));
                ctx.LineTo(new Point(left, top + module));
                ctx.EndFigure(true);
            }
        }
        // Sem antialiasing: quadrados de borda dura são mais fáceis para a câmera ler
        using (context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
            context.DrawGeometry(Brushes.Black, null, geometry);
    }
}
