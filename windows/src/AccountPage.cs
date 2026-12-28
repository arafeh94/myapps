using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MyApps;

sealed partial class MainWindow
{
    /// <summary>The person's letter in a circle.</summary>
    internal static Border Face(Account a, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromRgb(0x6A, 0x63, 0xC2)),
        Child = new TextBlock { Text = a.Initial, FontSize = size / 2, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };
    internal static Border DeviceArt(Device d) => new Border
    {
        Width = 48, Height = 48, CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Center,
        Child = new Path { Data = Geometry.Parse(d.Platform == "android" ? "M3.5,0 H10.5 Q14,0 14,3.5 V22.5 Q14,26 10.5,26 H3.5 Q0,26 0,22.5 V3.5 Q0,0 3.5,0 M6,21.5 H8" : "M3,0 H23 Q26,0 26,3 V14 Q26,17 23,17 H3 Q0,17 0,14 V3 Q0,0 3,0 M6,22 H20"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Colour(Shape.StrokeProperty, Theme.OnTonal),
    }.Colour(Border.BackgroundProperty, Theme.Tonal);

    readonly ContentControl who = new() { IsTabStop = false, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>In the title bar: the person, or "Sign in".</summary>
    void DrawWho()
    {
        var b = account.SignedIn ? Ui.Plain(Face(account, 34), "Account", () => GoAccount()) : Ui.Button("Sign in", "Outline", () => { if (AskSignIn != null) AskSignIn(); }, "Sign in", 36);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true); who.Content = b;
    }
    /// <summary>Set by the program: opens the sign-in window.</summary>
    internal Action? AskSignIn;
    internal void GoAccount() { place = Place.Account; openApp = wanted = null; homeScroll = 0; foreach (var p in places) p.IsChecked = false; if (search.Text != "") search.Text = ""; Draw(true); _ = account.Refresh(); }

    /// <summary>One thing at a time with the account; a problem is said at the bottom.</summary>
    async void Run(Func<Task> work)
    {
        try { await work(); } catch (OperationCanceledException) { } catch (Exception e) when (Account.Expected(e)) { Log.Write(e.Message); Say(Account.Say(e)); }
    }
    void Sure(string title, string text, string yes, Action act)
    {
        var keep = Ui.Button("Cancel", "Soft", Dismiss, "Cancel"); var t = Ui.Words(text, 15, Theme.Muted, wrap: true).At(0, 8, 0, 22); t.MaxWidth = 340; t.HorizontalAlignment = HorizontalAlignment.Left;
        Ask(Ui.Stack(Ui.Heading(title, 20), t, Ui.Row(Ui.Button(yes, "Strong", () => { Dismiss(); act(); }, yes), keep.At(12))), keep);
    }
    void AskDelete() => Sure("Delete your account?", "Everything your apps saved here is removed for good. Google asks who you are first.", "Delete", () =>
    {
        var stop = new CancellationTokenSource(); var cancel = Ui.Button("Cancel", "Soft", Dismiss, "Cancel"); Ask(Ui.Stack(Ui.Heading("Continue in your browser", 20), Ui.Words("Sign in there to delete the account.", 15, Theme.Muted).At(0, 8, 0, 22), cancel), cancel); var card = top.Children[1]; dismissed = stop.Cancel;
        Run(async () => { try { await account.Delete(stop.Token); Say("Your account was deleted."); } finally { if (top.Children.Count > 1 && top.Children[1] == card) { dismissed = null; Dismiss(); } } });
    });

    static string Seen(Device d)
    {
        if (d.ThisOne) return "This PC"; var days = (DateTime.Now.Date - d.Seen.ToLocalTime().Date).Days; return days <= 0 ? "Used today" : days == 1 ? "Used yesterday" : "Used " + Model.Day(d.Seen);
    }
    static UIElement AccountRow(FrameworkElement art, string title, string text, Button? act)
    {
        var texts = Ui.Stack(Ui.Words(title, 16, bold: true), Ui.Words(text, 14, Theme.Muted)).At(14, 0, 14); texts.VerticalAlignment = VerticalAlignment.Center; return Ui.Columns("auto * auto", art, texts, act).At(18, 15, 18, 15);
    }

    UIElement AccountPage()
    {
        var outButton = Ui.Button("Sign out", "Outline", () => Run(account.SignOut), "Sign out"); outButton.VerticalAlignment = VerticalAlignment.Center;
        var names = Ui.Stack(Ui.Words(account.Name != "" ? account.Name : account.Email, 22, bold: true), account.Name != "" ? Ui.Words(account.Email, 15, Theme.Muted) : null).At(18, 0, 18); names.VerticalAlignment = VerticalAlignment.Center;
        var s = Body(Ui.Box(Ui.Columns("auto * auto", Face(account, 68), names, outButton), 22));
        if (account.Devices == null)
        {
            if (account.Offline) { var again = Ui.Button("Try again", "Strong", () => _ = account.Refresh(), "Try again"); again.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(Ui.Words("Can't reach My Apps. Check your connection, then try again.", 15, Theme.Muted, wrap: true).At(0, 26, 0, 14)); s.Children.Add(again); return s; }
            var w = new Tiles(400, 16); w.Children.Add(Ui.Waiting(234)); w.Children.Add(Ui.Waiting(234)); s.Children.Add(w.At(0, 60)); s.Children.Add(Ui.Waiting(156).At(0, 60)); return s;
        }
        var devices = Ui.Box(Lines(account.Devices.Select(d => AccountRow(DeviceArt(d), d.Name, Seen(d), d.ThisOne ? null : Ui.Link("Sign out", () => Sure($"Sign out {d.Name}?", "Its apps stop syncing. What is on it stays there.", "Sign out", () => Run(() => account.SignOut(d)))).Named($"Sign out {d.Name}")))), 0);
        var rows = account.Apps.Select(a => { var known = (store.Apps ?? []).Concat(store.PhoneApps).FirstOrDefault(x => x.Id == a.Id); var name = known?.Name ?? a.Id; FrameworkElement art = known != null ? Ui.Icon(known, 48) : new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(10) }.Colour(Border.BackgroundProperty, Theme.Tonal); return AccountRow(art, name, a.Used <= 0 ? "Nothing saved yet" : "Encrypted, " + Model.Size(a.Used) + (a.Limit > 0 ? $" of {a.Limit / 1048576} MB" : ""), Ui.Link("Remove", () => Sure($"Remove {name}?", $"What {name} saved in your account is deleted, and it is signed out on all your devices. What is on the devices stays.", "Remove", () => Run(() => account.Remove(a)))).Named($"Remove {name}")); }).ToList();
        if (rows.Count == 0) rows.Add(Ui.Words("Apps you allow show here.", 15, Theme.Muted, wrap: true).At(18, 20, 18, 20));
        var room = new ProgressBar { Maximum = Math.Max(1, account.Limit), Value = account.Used, VerticalAlignment = VerticalAlignment.Center }.Named("Space used").At(24); room.SetResourceReference(StyleProperty, "Progress"); rows.Add(Ui.Columns("auto *", Ui.Words($"{Model.Size(account.Used)} of {account.Limit / 1048576} MB used", 14, Theme.Muted), room).At(18, 22, 18, 22));
        var two = new Tiles(400, 16); two.Children.Add(Ui.Stack(Ui.Heading("Devices").At(0, 0, 0, 10), devices)); two.Children.Add(Ui.Stack(Ui.Heading("Apps").At(0, 0, 0, 10), Ui.Box(Lines(rows), 0))); s.Children.Add(two.At(0, 26));
        UIElement Safe(string title, string text, Button b) { var t = Ui.Stack(Ui.Words(title, 16, bold: true), Ui.Words(text, 14, Theme.Muted, wrap: true)); return Ui.Columns("* auto", t, b.At(16)).At(22, 16, 18, 16); }
        var del = Ui.Link("Delete", AskDelete).Named("Delete account"); del.Colour(ForegroundProperty, Theme.Danger);
        s.Children.Add(Ui.Heading("Safety").At(0, 26, 0, 10)); s.Children.Add(Ui.Box(Lines([Safe("Sign out everywhere", "Signs out all your devices, this one too.", Ui.Link("Sign out all", () => Sure("Sign out everywhere?", "All your devices stop syncing until you sign in on them again.", "Sign out all", () => Run(account.SignOutAll))).Named("Sign out all")), Safe("Delete account", "Removes everything you saved here. The apps stay on your devices.", del)]), 0));
        if (account.Offline) s.Children.Add(Ui.Words("Can't reach My Apps now. This may be out of date.", 14, Theme.Muted, wrap: true).At(0, 20)); return s;
    }
}
