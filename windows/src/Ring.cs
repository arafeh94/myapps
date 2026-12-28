using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MyApps;

/// <summary>
/// What a button turns into while its app downloads: it shrinks to a ring that fills, with a square to stop.
/// <see cref="Shape"/> goes from 0 (the button) to 1 (the ring). Without an amount a short arc turns instead.
/// </summary>
sealed class Ring : FrameworkElement
{
    public static readonly Duration Change = TimeSpan.FromMilliseconds(300);
    static DependencyProperty Drawn(string name, Type type, object? first) => DependencyProperty.Register(name, type, typeof(Ring), new FrameworkPropertyMetadata(first, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShapeProperty = Drawn("Shape", typeof(double), 1d), FilledProperty = Drawn("Filled", typeof(double), 0d), TurnProperty = Drawn("Turn", typeof(double), 0d),
        LineProperty = Drawn("Line", typeof(Brush), null), AccentProperty = Drawn("Accent", typeof(Brush), null), ButtonProperty = Drawn("Button", typeof(Brush), null);
    double Shape => (double)GetValue(ShapeProperty); double Filled => (double)GetValue(FilledProperty); double Turn => (double)GetValue(TurnProperty);
    readonly double wide; readonly bool left; bool? turning; bool canStop = true;

    /// <param name="button">The colour of the button it was, or becomes.</param>
    /// <param name="wide">How wide that button is.</param>
    /// <param name="left">Shrinks towards the left instead of the middle.</param>
    public Ring(string button, double wide, double height, bool left)
    {
        this.wide = wide; this.left = left; Height = height; Width = left ? height : wide; IsHitTestVisible = false;
        this.Colour(LineProperty, Theme.Line).Colour(AccentProperty, Theme.Accent).Colour(ButtonProperty, button);
        Unloaded += (_, _) => { BeginAnimation(TurnProperty, null); turning = null; }; // an endless animation would go on for a page nobody sees
    }

    /// <summary>Starts part of the way when the page was drawn again meanwhile.</summary>
    public void Become(double shape, TimeSpan since, Action? then = null)
    {
        var rest = Change.TimeSpan - since; if (rest <= TimeSpan.Zero || !SystemParameters.ClientAreaAnimation) { SetValue(ShapeProperty, shape); then?.Invoke(); return; }
        var from = since.TotalMilliseconds / Change.TimeSpan.TotalMilliseconds; if (shape == 0) from = 1 - from;
        var a = new DoubleAnimation(from, shape, rest); if (then != null) a.Completed += (_, _) => then(); BeginAnimation(ShapeProperty, a);
    }

    /// <summary>How far it is, from 0 to 1, or null when that can't be known.</summary>
    public void Show(double? amount, bool canStop)
    {
        if (this.canStop != canStop) { this.canStop = canStop; InvalidateVisual(); }
        var moves = SystemParameters.ClientAreaAnimation;
        if (amount is { } to) { if (turning != false || !moves) { BeginAnimation(FilledProperty, null); SetValue(FilledProperty, to); } else BeginAnimation(FilledProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(250))); }
        if (turning == amount is null) return;
        turning = amount is null; BeginAnimation(TurnProperty, turning.Value && moves ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever } : null); InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        var h = ActualHeight; var middle = new Point(left ? h / 2 : ActualWidth / 2, h / 2); var shape = Shape;
        if (shape < 1)
        {
            var w = wide + (h - wide) * shape; d.PushOpacity(1 - shape * shape);
            d.DrawRoundedRectangle((Brush)GetValue(ButtonProperty), null, new Rect(left ? 0 : middle.X - w / 2, 0, w, h), 5 + (h / 2 - 5) * shape, 5 + (h / 2 - 5) * shape); d.Pop();
        }
        var seen = Math.Max(0, shape * 2 - 1); if (seen <= 0) return;
        d.PushOpacity(seen); var accent = (Brush)GetValue(AccentProperty); var r = h / 2 - 2; d.DrawEllipse(null, new Pen((Brush)GetValue(LineProperty), 4), middle, r, r);
        var start = turning == true ? Turn : 0; var sweep = turning == true ? 90 : 360 * Math.Min(1, Filled); var pen = new Pen(accent, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (sweep >= 359.9) d.DrawEllipse(null, pen, middle, r, r);
        else if (sweep > 0)
        {
            Point At(double degrees) => new(middle.X + r * Math.Sin(degrees * Math.PI / 180), middle.Y - r * Math.Cos(degrees * Math.PI / 180));
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(At(start), false, false); c.ArcTo(At(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false); } g.Freeze(); d.DrawGeometry(null, pen, g);
        }
        if (canStop) d.DrawRoundedRectangle(accent, null, new Rect(middle.X - 5, middle.Y - 5, 10, 10), 2.5, 2.5);
        d.Pop();
    }
}
