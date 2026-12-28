using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MyApps;

/// <summary>
/// How things move: only their place, their size on the screen and how clear they are, so nothing is laid out again. Nobody waits for it:
/// everything can be pressed from the first moment. Without "Animation effects" in Windows' settings nothing moves.
/// </summary>
static class Motion
{
    public const int Page = 560, Lifting = 200, Growing = 440;
#if TEST
    /// <summary>Tests look at the end of a movement, except the ones about it.</summary>
    public static bool On;
#else
    public static bool On => SystemParameters.ClientAreaAnimation;
#endif
    static readonly KeySpline soft = Soft(); static KeySpline Soft() { var k = new KeySpline(.16, 1, .3, 1); k.Freeze(); return k; }

    static DoubleAnimationUsingKeyFrames From(double from, double to, int time, int wait = 0, FillBehavior end = FillBehavior.Stop)
    {
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(wait + time), FillBehavior = end }; a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero)); if (wait > 0) a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.FromMilliseconds(wait)));
        a.KeyFrames.Add(new SplineDoubleKeyFrame(to, TimeSpan.FromMilliseconds(wait + time), soft)); return a;
    }
    /// <summary>Comes up from a little lower. <paramref name="all"/> is the time until it stands, its wait included.</summary>
    public static void Rise(FrameworkElement e, double down, int all, int wait = 0)
    {
        if (!On) return; var t = new TranslateTransform(); e.RenderTransform = t; t.BeginAnimation(TranslateTransform.YProperty, From(down, 0, all - wait, wait)); e.BeginAnimation(UIElement.OpacityProperty, From(0, 1, all - wait, wait));
    }
    /// <summary>Everything in a panel, one row after the other. What is far down is not seen, and does not move.</summary>
    public static void Rise(Panel p, int first = 0) { for (var i = 0; On && i < p.Children.Count && i < 40; i++) Rise((FrameworkElement)p.Children[i], 26 + Math.Min(i, 20), Page, Math.Min(first + i * 14, 240)); }
    /// <summary>A card comes up a little under the pointer. It lies in something that stays, or it would run away from a pointer at its lower edge.</summary>
    public static FrameworkElement Lift(FrameworkElement card)
    {
        var still = new Grid { Background = Brushes.Transparent }; still.Children.Add(card); var t = new TranslateTransform(); card.RenderTransform = t;
        void To(double y) { if (On) t.BeginAnimation(TranslateTransform.YProperty, From(t.Y, y, Lifting, 0, FillBehavior.HoldEnd)); else { t.BeginAnimation(TranslateTransform.YProperty, null); t.Y = 0; } }
        still.MouseEnter += (_, _) => To(-10); still.MouseLeave += (_, _) => To(0); return still;
    }
    /// <summary>How far something is seen from where it lies.</summary>
    public static Vector Of(FrameworkElement e) => e.RenderTransform is TranslateTransform t ? new Vector(t.X, t.Y) : default;
    /// <summary>Goes to a place beside the one where it lies, from where it is seen now or from <paramref name="from"/>.</summary>
    public static void Shift(FrameworkElement e, Vector to, Vector? from = null, bool now = false)
    {
        var at = from ?? Of(e); if (at == to && Of(e) == to) return; if (e.RenderTransform is not TranslateTransform { IsFrozen: false } t) e.RenderTransform = t = new TranslateTransform(); t.BeginAnimation(TranslateTransform.XProperty, null); t.BeginAnimation(TranslateTransform.YProperty, null); t.X = to.X; t.Y = to.Y;
        if (now || !On || at == to) return; t.BeginAnimation(TranslateTransform.XProperty, From(at.X, to.X, Lifting)); t.BeginAnimation(TranslateTransform.YProperty, From(at.Y, to.Y, Lifting));
    }
    /// <summary>A picture grows out of the place where it was.</summary>
    public static void Grow(FrameworkElement e, Rect was, Rect now)
    {
        if (!On || was.Width < 1 || now.Width < 1) return; var s = new ScaleTransform(); var t = new TranslateTransform(); e.RenderTransformOrigin = default; e.RenderTransform = new TransformGroup { Children = { s, t } };
        s.BeginAnimation(ScaleTransform.ScaleXProperty, From(was.Width / now.Width, 1, Growing)); s.BeginAnimation(ScaleTransform.ScaleYProperty, From(was.Height / now.Height, 1, Growing)); t.BeginAnimation(TranslateTransform.XProperty, From(was.X - now.X, 0, Growing)); t.BeginAnimation(TranslateTransform.YProperty, From(was.Y - now.Y, 0, Growing));
    }
}
