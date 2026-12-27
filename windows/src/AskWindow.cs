using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace MyApps;

/// <summary>A small window of its own that asks one thing. The answer is false when it is closed, or when the app that asked gives up.</summary>
abstract class Card : Window
{
    protected readonly TaskCompletionSource<bool> answer = new(); protected readonly ContentControl body = new() { IsTabStop = false };
    public Task<bool> Answer => answer.Task;

    protected Card(string title, CancellationToken left)
    {
        Title = title; Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Icon = BitmapFrame.Create(new Uri("pack://application:,,,/art/icon.ico")); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal); this.Colour(BackgroundProperty, Theme.Background);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48, ResizeBorderThickness = default, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = default, UseAeroCaptionButtons = false });
        var close = new Button { Content = Ui.Line("close", 1.2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top }.Named("Close").At(0, 6, 6); close.SetResourceReference(StyleProperty, "Caption"); close.Click += (_, _) => Close(); WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        var all = new Grid(); all.Children.Add(body); all.Children.Add(close); Content = all;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } }; Closed += (_, _) => answer.TrySetResult(false);
        if (left.CanBeCanceled) { var r = left.Register(() => Dispatcher.BeginInvoke(new Action(Close))); Closed += (_, _) => r.Dispose(); }
#if TEST
        Hooks.Hide(this); Hooks.Play(this);
#endif
    }

    protected static TextBlock Centre(TextBlock t) { t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; return t; }
    protected static T Low<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }

    /// <summary>"May this app ...?" with what it could do then, and Allow.</summary>
    protected UIElement Question(StoreApp app, FrameworkElement to, string ask, string from, double least, params (string What, string How)[] can)
    {
        var dots = Ui.Row(Enumerable.Range(0, 3).Select(i => (UIElement)new Ellipse { Width = 5, Height = 5, VerticalAlignment = VerticalAlignment.Center }.Colour(Shape.FillProperty, Theme.Muted).At(i == 0 ? 0 : 5)).ToArray()).At(12, 0, 12); var top = Low(Ui.Row(Ui.Icon(app, 80), dots, to));
        var lines = Ui.Stack(can.Select(c => c.What == "" ? (UIElement)Ui.Words(c.How, 14, Theme.Muted, wrap: true) : Ui.Columns("auto *", Ui.Tick(), Ui.Stack(Ui.Words(c.What, 16, bold: true, wrap: true), Ui.Words(c.How, 14, Theme.Muted, wrap: true)).At(14)).At(0, 0, 0, c == can[can.Length - 1] ? 0 : 16)).ToArray());
        var yes = Ui.Button("Allow", "Strong", () => { answer.TrySetResult(true); Close(); }, "Allow", 52); yes.FontSize = 15; var no = Ui.Link("Don't allow", Close).Named("Don't allow"); no.HorizontalAlignment = HorizontalAlignment.Center; no.FontSize = 15;
        return Ui.Stack(top, Centre(Ui.Words(ask, 23, bold: true, wrap: true)).At(0, 24, 0, 2), Centre(Ui.Words(from, 15, Theme.Muted)), Ui.Box(lines, 20).At(0, 18, 0, least), yes, no.At(0, 18)).At(40, 60, 40, 28);
    }
}

/// <summary>"ClipVault wants to ask your AI". It says who gets the text, and that nothing can be done with it.</summary>
sealed class AiAskWindow : Card
{
    public AiAskWindow(StoreApp app, AiForApps ai, string from, CancellationToken left = default) : base($"{app.Name} and your AI", left)
    {
        ShowActivated = !app.IsPhone; // asked from a phone, it must not take the keyboard from what the person does here
        body.Content = Question(app, Ui.Relay(80), $"{app.Name} wants to ask your AI", from, 28, ($"Sends text to {ai.Maker}", $"Up to {ai.Settings.AiLimit} questions a day"), ($"{ai.Maker} only answers", "It can't open your files or change anything"));
#if TEST
        Hooks.Hide(this);
#endif
    }
}

/// <summary>
/// Signing in, and "Let ClipVault use your account?". Without an app it is My Apps' own sign-in. The answer is true once the person
/// is signed in and, for an app, pressed Allow.
/// </summary>
sealed class AskWindow : Card
{
    readonly Account account; readonly StoreApp? app; CancellationTokenSource? google;

    public AskWindow(Account account, StoreApp? app, CancellationToken left = default) : base(app == null ? "Sign in" : $"{app.Name} and My Apps", left)
    {
        this.account = account; this.app = app; Closed += (_, _) => { google?.Cancel(); Theme.Changed -= Draw; account.Changed -= Draw; };
        Theme.Changed += Draw; account.Changed += Draw; Draw();
    }

    string? problem;
    void Draw() => body.Content = account.SignedIn && app != null ? AllowPage() : SignInPage();

    UIElement SignInPage()
    {
        var picture = new Border { Height = 212, CornerRadius = new CornerRadius(24), Child = Ui.Art("sync", 412) }.Colour(Border.BackgroundProperty, Theme.Tonal);
        var s = Ui.Stack(picture, Centre(Ui.Heading(app == null ? "Sign in to My Apps" : $"Sync {app.Name}", 28)).At(0, 24, 0, 6), Centre(Ui.Words("Your things in every app,\nthe same on all your devices.", 16, Theme.Muted, wrap: true))).At(24, 56, 24, 28);
        if (google != null)
        {
            var bar = new ProgressBar { IsIndeterminate = true, Width = 160 }.Named("Waiting for the browser").At(0, 16, 0, 20); bar.SetResourceReference(StyleProperty, "Endless");
            s.Children.Add(Centre(Ui.Words("Continue in your browser", 15, bold: true)).At(0, 26)); s.Children.Add(bar); s.Children.Add(Low(Ui.Button("Cancel", "Outline", () => google?.Cancel(), "Cancel"))); return s;
        }
        if (problem != null) { var t = Centre(Ui.Words(problem, 14, Theme.Text, wrap: true)); AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Assertive); s.Children.Add(t.At(0, 18)); }
        s.Children.Add(GoogleButton().At(24, problem == null ? 34 : 18, 24, 20)); var no = Ui.Link("Not now", Close).Named("Not now"); no.HorizontalAlignment = HorizontalAlignment.Center; no.FontSize = 15; s.Children.Add(no); return s;
    }

    /// <summary>Google's own look for this button: white, with its letter, in both themes.</summary>
    Button GoogleButton()
    {
        var g = new Canvas { Width = 48, Height = 48 };
        foreach (var (colour, shape) in new[] { ("#EA4335", "M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z"), ("#4285F4", "M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z"), ("#FBBC05", "M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z"), ("#34A853", "M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z") })
            g.Children.Add(new Path { Data = Geometry.Parse(shape), Fill = (Brush)new BrushConverter().ConvertFromString(colour) });
        var b = Ui.Button("", "Google", SignIn, "Continue with Google", 52); b.Content = Ui.Row(new Viewbox { Width = 20, Height = 20, Child = g, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = "Continue with Google", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }.At(12)); return b;
    }

    async void SignIn()
    {
        if (google != null) return; google = new CancellationTokenSource(); problem = null; Draw();
        try { await account.SignIn(google.Token); if (IsLoaded) { if (app == null) { answer.TrySetResult(true); Close(); } else ToFront(); } }
        catch (OperationCanceledException) { }
        catch (Exception e) when (Account.Expected(e)) { Log.Write(e); problem = Account.Say(e); }
        finally { google = null; if (IsLoaded) Draw(); }
    }
    void ToFront()
    {
#if !TEST
        Activate();
#endif
    }

    UIElement AllowPage() => Question(app!, MainWindow.Face(account, 80), $"Let {app!.Name} use your account?", account.Email, 24,
        ("Save its own data", "Encrypted, and kept apart from other apps"), ("See your name and email", "To show who is signed in"), ("", "It can't see what your other apps save."));
}

/// <summary>"Laptop was added", on the devices that were already signed in.</summary>
sealed class DeviceToast : Window
{
    public DeviceToast(Device d, Action signOut)
    {
        Title = $"{d.Name} was added"; SizeToContent = SizeToContent.Height; Width = 420; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowActivated = false; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var texts = Ui.Stack(Ui.Words(Title, 16, bold: true), Ui.Words($"{d.Os}, signed in with your account", 14, Theme.Muted)).At(16); texts.VerticalAlignment = VerticalAlignment.Center;
        var yes = Ui.Button("It was me", "Strong", Close, "It was me", 44); var no = Ui.Button("Sign it out", "Outline", () => { Close(); signOut(); }, "Sign it out", 44); var buttons = new Grid(); buttons.ColumnDefinitions.Add(new ColumnDefinition()); buttons.ColumnDefinitions.Add(new ColumnDefinition()); buttons.Children.Add(yes.At(0, 0, 6).Cell(0)); buttons.Children.Add(no.At(6).Cell(1));
        Content = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(20), BorderThickness = new Thickness(1), Child = Ui.Stack(Ui.Columns("auto *", MainWindow.DeviceArt(d), texts), buttons.At(0, 24)) }.Colour(Border.BackgroundProperty, Theme.Card).Colour(Border.BorderBrushProperty, Theme.Line);
#if TEST
        Hooks.Hide(this); Hooks.Play(this);
#else
        SizeChanged += (_, _) => { var area = SystemParameters.WorkArea; Left = area.Right - ActualWidth - 16; Top = area.Bottom - ActualHeight - 16; };
#endif
    }
}
