using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace MyApps;

/// <summary>The small parts every page is made of.</summary>
static class Ui
{
    public static T Colour<T>(this T e, DependencyProperty p, string name) where T : FrameworkElement { e.SetResourceReference(p, name); return e; }
    public static T At<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(left, top, right, bottom); return e; }
    public static T Cell<T>(this T e, int column, int row = 0, int columns = 1) where T : UIElement { Grid.SetColumn(e, column); Grid.SetRow(e, row); Grid.SetColumnSpan(e, columns); return e; }
    public static T Named<T>(this T e, string name) where T : DependencyObject { AutomationProperties.SetName(e, name); return e; }

    // Windows writes small words in a wider cut of its font. WPF does not choose it by itself.
    static readonly FontFamily small = new("Segoe UI Variable Small, Segoe UI"), usual = new("Segoe UI Variable Text, Segoe UI");
    public static TextBlock Words(string text, double size = 15, string colour = Theme.Text, bool bold = false, bool wrap = false) => new TextBlock
    { Text = text, FontSize = size, FontFamily = size < 13 ? small : usual, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis }.Colour(TextBlock.ForegroundProperty, colour);
    public static TextBlock Heading(string text, double size = 19) => Words(text, size, bold: true);

    public static StackPanel Stack(params UIElement?[] children) => Fill(new StackPanel(), children);
    public static StackPanel Row(params UIElement?[] children) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, children);
    static StackPanel Fill(StackPanel p, UIElement?[] children) { foreach (var c in children) if (c != null) p.Children.Add(c); return p; }
    /// <summary>One row: "*" takes what is left, "auto" what it needs.</summary>
    public static Grid Columns(string widths, params UIElement?[] children)
    {
        var g = new Grid(); foreach (var w in widths.Split(' ')) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == "*" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        for (var i = 0; i < children.Length; i++) if (children[i] != null) g.Children.Add(children[i]!.Cell(i)); return g;
    }
    public static Border Box(UIElement child, double padding = 18) => new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(padding), Child = child }.Colour(Border.BackgroundProperty, Theme.Card);
    public static Rectangle Rule() => new Rectangle { Height = 1, SnapsToDevicePixels = true }.Colour(Shape.FillProperty, Theme.Line);

    public static Button Button(string text, string style, Action click, string? name = null, double height = 0)
    {
        var b = new Button { Content = text }; b.SetResourceReference(FrameworkElement.StyleProperty, style); b.Click += (_, _) => click(); if (name != null) b.Named(name); if (height > 0) { b.MinHeight = height; b.Height = height; } return b;
    }
    public static Button Link(string text, Action click) { var b = Button(text, "Plain", click); b.FontWeight = FontWeights.SemiBold; b.FontSize = 14; return b; }
    public static Button Plain(UIElement content, string name, Action click) { var b = new Button { Content = content }.Named(name); b.SetResourceReference(FrameworkElement.StyleProperty, "Plain"); b.Click += (_, _) => click(); return b; }

    static readonly Dictionary<string, Geometry> shapes = new Dictionary<string, string>
    {
        ["find"] = "M12,7 A5.5,5.5 0 1 1 1,7 A5.5,5.5 0 1 1 12,7 M10.5,11 L15,15.5", ["back"] = "M7,0 L0,7 L7,14", ["updates"] = "M8,0 V12 M2,6.5 L8,12.5 L14,6.5 M1,17 H15", ["settings"] = "M0,4 H18 M0,13 H18",
        ["min"] = "M0,0 H10", ["max"] = "M0,0 H10 V10 H0 Z", ["restore"] = "M0,2.5 H7.5 V10 H0 Z M2.5,2.5 V0 H10 V7.5 H7.5", ["close"] = "M0,0 L10,10 M10,0 L0,10", ["more"] = "M0,0 L6,6 L0,12", ["down"] = "M0,0 L5,5 L10,0", ["up"] = "M0,5 L5,0 L10,5", ["chosen"] = "M0,5 L5,10 L14,0", ["bag"] = "M1,6 H17 V18 H1 Z M5.5,6 V4 A3.5,3.5 0 0 1 12.5,4 V6", ["off"] = "M0,0 L7,7 M7,0 L0,7", ["desk"] = "M0,0 H16 V16 H0 Z M4,0 V16 M0,11 H16", ["doc"] = "M1,0 H9 L14,5 V17 H1 Z M9,0 V5 H14", ["folder"] = "M0,0 H6 L8,3 H16 V14 H0 Z", ["picture"] = "M0,0 H16 V14 H0 Z M0,12 L5,7 L9,11 L12,9 L16,13", ["list"] = "M0,0 H16 M0,6 H16 M0,12 H16", ["terminal"] = "M2.5,0 H15.5 A2.5,2.5 0 0 1 18,2.5 V13.5 A2.5,2.5 0 0 1 15.5,16 H2.5 A2.5,2.5 0 0 1 0,13.5 V2.5 A2.5,2.5 0 0 1 2.5,0 Z M4.5,4.5 L8,8 L4.5,11.5 M9.5,11.5 H13.5", ["video"] = "M0,0 H16 V14 H0 Z M5.5,3.5 L11.5,7 L5.5,10.5 Z", ["pc"] = "M0,0 H16 V11 H0 Z M4,15 H12", ["tick"] = "M0,3.5 L3.5,7 L9.5,0",
    }.ToDictionary(x => x.Key, x => Geometry.Parse(x.Value));
    /// <summary>A line drawing in the colour of the text around it.</summary>
    public static Path Line(string shape, double thick = 2.2)
    {
        var p = new Path { Data = shapes[shape], StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        p.SetBinding(Shape.StrokeProperty, new Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self }); return p;
    }

    /// <summary>
    /// The button that takes a card off its list. It is seen while the pointer is on the card or the keyboard is in it, and it never moves anything.
    /// It is always there for a screen reader. A finger has no pointer: it never presses what is not seen, and has the menu of the app instead.
    /// </summary>
    public static Button Off(Panel card, Border glow, string name, Action remove)
    {
        var x = new Button { Content = Line("off", 1.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }.Named(name); x.SetResourceReference(FrameworkElement.StyleProperty, "Off"); x.Click += (_, _) => remove(); var pointed = false;
        void See() { var yes = pointed || card.IsKeyboardFocusWithin; x.Opacity = glow.Opacity = yes ? 1 : 0; x.IsHitTestVisible = yes; }
        card.MouseEnter += (_, e) => { pointed = e.StylusDevice == null; See(); }; card.MouseLeave += (_, _) => { pointed = false; See(); }; card.IsKeyboardFocusWithinChanged += (_, _) => See(); glow.IsHitTestVisible = false; See(); return x;
    }

    static T Inked<T>(T s) where T : Shape { s.SetBinding(Shape.FillProperty, new Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self }); return s; }
    /// <summary>Four small tiles: the apps.</summary>
    public static UIElement AppsArt(double size)
    {
        var g = new Grid { Width = size, Height = size }; var one = Math.Round(size * .43); foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) }) g.Children.Add(Inked(new Rectangle { Width = one, Height = one, RadiusX = 2, RadiusY = 2, HorizontalAlignment = x == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = y == 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom })); return g;
    }
    public static UIElement SettingsArt()
    {
        var c = new Canvas { Width = 18, Height = 17 }; c.Children.Add(Line("settings", 2)); foreach (var (y, x) in new[] { (4, 9), (13, 3) }) { var k = Inked(new Ellipse { Width = 7, Height = 7 }); Canvas.SetLeft(k, x); Canvas.SetTop(k, y - 3.5); c.Children.Add(k); } return c;
    }
    /// <summary>A number in a round mark.</summary>
    public static Border Count(int n)
    {
        var t = Words(n > 99 ? "99" : n.ToString(), 11, Theme.OnAccent, true); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
        return new Border { MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(4, 0, 4, 1), VerticalAlignment = VerticalAlignment.Center, Child = t }.Colour(Border.BackgroundProperty, Theme.Alert);
    }

    public static Border Tick()
    {
        var b = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Child = Line("tick", 2), VerticalAlignment = VerticalAlignment.Center }.Colour(Border.BackgroundProperty, Theme.Tonal); return b.Colour(System.Windows.Documents.TextElement.ForegroundProperty, Theme.OnTonal);
    }

    /// <summary>Relay has no icon of its own yet: a stand-in, one block that hands a piece to the next.</summary>
    public static Border Relay(double size)
    {
        var c = new Canvas { Width = 100, Height = 100 };
        foreach (var (fill, shape) in new[] { ("#2415131A", "M65.16,40 L87.89,53.12 L37.01,82.5 L14.28,69.38 Z"), ("#A39EDC", "M65.16,19.38 L82.48,29.38 L67.32,38.12 L50,28.12 Z"), ("#7F78CF", "M50,28.12 L67.32,38.12 L67.32,61.88 L50,51.88 Z"), ("#5F5A99", "M82.48,29.38 L67.32,38.12 L67.32,61.88 L82.48,53.12 Z"),
            ("#F5D694", "M53.79,37.81 L63.53,43.44 L48.38,52.19 L38.63,46.56 Z"), ("#F1C66B", "M38.63,46.56 L48.38,52.19 L48.38,59.69 L38.63,54.06 Z"), ("#AF9053", "M63.53,43.44 L48.38,52.19 L48.38,59.69 L63.53,50.94 Z"),
            ("#85C8BA", "M34.84,36.88 L52.17,46.88 L37.01,55.62 L19.69,45.62 Z"), ("#56B39F", "M19.69,45.62 L37.01,55.62 L37.01,79.38 L19.69,69.38 Z"), ("#428377", "M52.17,46.88 L37.01,55.62 L37.01,79.38 L52.17,70.62 Z") })
        {
            var b = (Brush)new BrushConverter().ConvertFromString(fill); c.Children.Add(new Path { Data = Geometry.Parse(shape), Fill = b, Stroke = fill.Length > 7 ? null : b, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round });
        }
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .21), VerticalAlignment = VerticalAlignment.Center, Child = new Viewbox { Child = c } }.Colour(Border.BackgroundProperty, Theme.RelayBack);
    }

    static readonly Dictionary<string, Task<ImageSource?>> pictures = [];
    /// <summary>Pictures stay in memory while the window is open: see <see cref="Forget"/>.</summary>
    public static void Forget() => pictures.Clear();
    static async Task<ImageSource?> Fetch(string path, int width)
    {
        try
        {
            var bytes = await Store.Picture(path);
            return await Task.Run<ImageSource?>(() => { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = width; i.StreamSource = new MemoryStream(bytes); i.EndInit(); i.Freeze(); return i; });
        }
        catch (Exception e) { Log.Write($"{path}: {e.Message}"); return null; } // a missing or broken picture leaves its coloured place
    }
    static async void Show(string? path, int width, Action<ImageSource> put, Action? missing = null)
    {
        if (path == null) return; var key = path + width;
        if (!pictures.TryGetValue(key, out var t)) pictures[key] = t = Fetch(path, width);
        if (t.IsCompleted) await Task.Yield(); if (await t is { } i) put(i); else { pictures.Remove(key); missing?.Invoke(); }
    }
    public static Border Picture(string? path, Brush behind, CornerRadius round, int width)
    {
        Border? back = null; var top = new Border { CornerRadius = round }; Show(path, width, i => { var b = new ImageBrush(i) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); top.Background = b; back!.Background = null; }, () => back!.Background = behind);
        back = new Border { CornerRadius = round, Background = behind, Child = top, SnapsToDevicePixels = true }; return back;
    }
    static readonly Dictionary<string, Color> edges = [];
    /// <summary>
    /// The picture of an app without its frame: it lies on its own colour, which goes on over the whole card. <paramref name="known"/> gets that colour, at once when the picture was there before.
    /// </summary>
    public static Border Art(StoreApp a, AlignmentX side, Action<Color> known)
    {
        var top = new Border { IsHitTestVisible = false }; if (a.Banner == null) { known(Theme.ColorOf(a)); return top; } var had = edges.TryGetValue(a.Banner, out var c); if (had) known(c);
        Show(a.Banner, 1000, i =>
        {
            var b = new ImageBrush(i) { Stretch = Stretch.Uniform, AlignmentX = side }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); top.Background = b; if (had) return;
            var s = new FormatConvertedBitmap((BitmapSource)i, PixelFormats.Bgr32, null, 0); var p = new byte[4]; s.CopyPixels(new Int32Rect(1, s.PixelHeight / 2, 1, 1), p, 4, 0); known(edges[a.Banner] = Color.FromRgb(p[2], p[1], p[0]));
        }, () => { if (!had) known(Theme.ColorOf(a)); }); return top;
    }
    public static Border Icon(StoreApp a, double size, double? scale = null) { var b = Picture(a.Icon, new SolidColorBrush(Theme.ColorOf(a)), new CornerRadius(size * .21), Math.Min(256, Pixels(size, scale))); b.Width = b.Height = size; b.VerticalAlignment = VerticalAlignment.Center; return b; }
    /// <summary>The icon of an app from this PC; when it has none, its first letter.</summary>
    static int Pixels(double size, double? scale) => scale is { } s ? (int)Math.Round(size * s) : Monitors.Pixels(size);
    public static FrameworkElement Icon(LocalApp a, double size, double? scale = null)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .2), VerticalAlignment = VerticalAlignment.Center };
        if (a.Icon == "") { var letter = Words(a.Name.Substring(0, 1).ToUpper(System.Globalization.CultureInfo.CurrentCulture), size * .5, Theme.Muted, true); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center; b.Child = letter; return b.Colour(Border.BackgroundProperty, Theme.Selected); }
        var i = new Image { Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); b.Child = i; LocalApps.Show(a, Pixels(size, scale), s => i.Source = s); return b;
    }
    /// <param name="scale">Of the screen that shows it; without it the sharpest one counts.</param>
    public static FrameworkElement Icon(Entry e, double size, double? scale = null) => e.Own is { } a ? Icon(a, size, scale) : Icon(e.Here!, size, scale);
    public static Image Shot(string path, string name, double height) { var i = new Image { Height = height, Stretch = Stretch.Uniform }.Named(name); RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); Show(path, 900, s => i.Source = s); return i; }
    public static Image Art(string name, double width) { var i = new Image { Source = new BitmapImage(new Uri($"pack://application:,,,/art/{name}.png")), Width = width }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); return i; }
    public static Border Code(string text, double size) => new Border { Width = size, Height = size, CornerRadius = new CornerRadius(14), Background = Brushes.White, Padding = new Thickness(size / 20), Child = new Image { Source = Qr.Picture(text) } }.Named("Scan code for " + text);

    /// <summary>A grey place for something that is still loading.</summary>
    public static Border Waiting(double height, double width = double.NaN)
    {
        var b = new Border { Height = height, Width = width, CornerRadius = new CornerRadius(8), HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left }.Colour(Border.BackgroundProperty, Theme.Line);
        if (SystemParameters.ClientAreaAnimation) b.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, .5, TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }); return b;
    }
}

/// <summary>Equal columns, as many as fit; a row is as high as its highest child.</summary>
sealed class Tiles(double least, double gap, double down = -1, int most = int.MaxValue) : Panel
{
    (int Count, double Width) Split(double w) { if (double.IsInfinity(w)) w = least; var n = Math.Max(1, Math.Min(most, (int)((w + gap) / (least + gap)))); return (n, Math.Max(0, Math.Floor((w - gap * (n - 1)) / n))); } // whole widths, or an edge can fall between two pixels
    double Lay(double width, bool arrange)
    {
        var (n, w) = Split(width); double y = 0;
        for (var i = 0; i < InternalChildren.Count; i += n)
        {
            var row = Enumerable.Range(i, Math.Min(n, InternalChildren.Count - i)).Select(k => InternalChildren[k]).ToList();
            if (!arrange) foreach (var c in row) c.Measure(new Size(w, double.PositiveInfinity));
            var h = row.Max(c => c.DesiredSize.Height);
            if (arrange) for (var k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (w + gap), y, w, h));
            y += h + (down < 0 ? gap : down);
        }
        return Math.Max(0, y - (down < 0 ? gap : down));
    }
    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? least : s.Width, Lay(s.Width, false));
    protected override Size ArrangeOverride(Size s) { Lay(s.Width, true); return s; }
}

/// <summary>The first child on the left with the others in a column beside it, or all under each other when there is less room.</summary>
sealed class Beside(double column, double gap, double least) : Panel
{
    double Lay(double width, bool arrange)
    {
        var two = width >= least; var first = InternalChildren[0]; var left = two ? width - column - gap : width; var other = two ? column : width; double y = 0;
        if (!arrange) first.Measure(new Size(left, double.PositiveInfinity)); else first.Arrange(new Rect(0, 0, left, first.DesiredSize.Height));
        if (!two) y = first.DesiredSize.Height + gap;
        for (var i = 1; i < InternalChildren.Count; i++)
        {
            var c = InternalChildren[i]; if (!arrange) c.Measure(new Size(other, double.PositiveInfinity)); else c.Arrange(new Rect(width - other, y, other, c.DesiredSize.Height));
            y += c.DesiredSize.Height + gap;
        }
        return Math.Max(first.DesiredSize.Height, y - gap);
    }
    protected override Size MeasureOverride(Size s) => new(s.Width, Lay(s.Width, false));
    protected override Size ArrangeOverride(Size s) { Lay(s.Width, true); return s; }
}
