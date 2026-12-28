using System;
using System.Windows;
using System.Windows.Media;

namespace MyApps;

/// <summary>The sign of My Apps on the taskbar: four tiles, one lifted, and nothing behind them. Drawn for the pixels of the screen, so the straight edges are sharp.</summary>
sealed class TaskIcon : FrameworkElement
{
    static readonly Brush violet = Solid(0xA4, 0x8F, 0xFF), blue = Solid(0x62, 0xA8, 0xFF), green = Solid(0x52, 0xD9, 0xAE), orange = Solid(0xFF, 0xB6, 0x5E);
    static Brush Solid(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

    public TaskIcon(double size) { Width = Height = size; VerticalAlignment = VerticalAlignment.Center; HorizontalAlignment = HorizontalAlignment.Center; }
    protected override void OnRender(DrawingContext d) => Draw(d, Width, VisualTreeHelper.GetDpi(this).DpiScaleX);

    /// <summary>The three straight tiles in whole pixels, on a field of `size` at `scale`: all of one size, with the same space between them at every scale.</summary>
    internal static (Rect Violet, Rect Blue, Rect Green) Straight(double size, double scale)
    {
        var u = size * scale / 100; double w = Math.Round(40 * u), gap = Math.Max(1, Math.Round(5 * u)), x = Math.Round(4 * u), y = Math.Round(10 * u); Rect At(double a, double b) => new(a, b, w, w); return (At(x, y), At(x, y + w + gap), At(x + w + gap, y + w + gap));
    }
    internal static void Draw(DrawingContext d, double size, double scale)
    {
        var (a, b, c) = Straight(size, scale); var u = size * scale / 100; var r = 11 * u; d.PushTransform(new ScaleTransform(1 / scale, 1 / scale)); // from here on in pixels
        d.DrawRoundedRectangle(violet, null, a, r, r); d.DrawRoundedRectangle(blue, null, b, r, r); d.DrawRoundedRectangle(green, null, c, r, r);
        d.PushTransform(new RotateTransform(14, 73.5 * u, 25.5 * u)); d.DrawRoundedRectangle(orange, null, new Rect(53 * u, 5 * u, 41 * u, 41 * u), r, r); d.Pop(); d.Pop();
    }
}
