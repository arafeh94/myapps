using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyApps;

/// <summary>One of the things a person can pick. Note is a second line, or empty.</summary>
sealed class Option(string key, string name, string note = "") { public readonly string Key = key, Name = name, Note = note; }

/// <summary>The one drop-down of the app: a button with what is chosen, and a list under it (or above, when there is no room).</summary>
sealed class Pick : Button
{
    readonly TextBlock text = Ui.Words("", 14, bold: true); readonly ContentControl arrow = new() { IsTabStop = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center }; readonly string name;
    /// <summary>What can be picked, asked for when the list opens.</summary>
    public Func<List<Option>> Options = () => []; public Action<Option> Picked = _ => { }; public string Chosen = "";
    public Pick(string name)
    {
        this.name = name; SetResourceReference(StyleProperty, "Pick"); VerticalAlignment = VerticalAlignment.Center; text.MaxWidth = 200; Content = Ui.Row(text, arrow.At(10)); arrow.Content = Ui.Line("down", 2);
    }
    public void Show(string key, string shown) { Chosen = key; if (text.Text != shown) { text.Text = shown; this.Named($"{name}, {shown}"); } }
    public bool IsOpen { set { Tag = value ? "open" : null; arrow.Content = Ui.Line(value ? "up" : "down", 2); } }
}

sealed partial class MainWindow
{
    AiView? aiPage;
    internal bool InAi => aiPage != null;
    void OpenAi() { aiPage = new AiView(this); Draw(true); }
    /// <summary>Back to Settings itself, from any page inside it.</summary>
    void CloseAi() { aiPage?.Dispose(); aiPage = null; choosing = false; }

    FrameworkElement AiRow()
    {
        var texts = Ui.Stack(Ui.Words("AI for apps", 15), Ui.Words("Your apps can ask your AI questions", 13, Theme.Muted).At(0, 2)); var state = Ui.Words(ai.On ? "On" : "Off", 14).At(0, 0, 18); state.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button { Content = Ui.Columns("* auto auto", texts, state, Ui.Line("more", 2)), Height = 70 }.Named("AI for apps").At(22, 0, 22); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; AutomationProperties.SetItemStatus(b, state.Text); b.SetResourceReference(StyleProperty, "Row"); b.Click += (_, _) => OpenAi(); return b;
    }

    /// <summary>Opens the list of a <see cref="Pick"/> inside the window, on top of the page.</summary>
    void OpenList(Pick p)
    {
        var list = new StackPanel(); KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Cycle); Button? first = null;
        foreach (var o in p.Options())
        {
            var on = o.Key == p.Chosen; var colour = on ? Theme.OnTonal : Theme.Text; var words = Ui.Stack(Ui.Words(o.Name, 14.5, colour, on), o.Note == "" ? null : Ui.Words(o.Note, 13, on ? Theme.OnTonal : Theme.Muted).At(0, 1)); words.VerticalAlignment = VerticalAlignment.Center;
            var b = new Button { Content = Ui.Columns("* auto", words, on ? Ui.Line("chosen", 2).Colour(System.Windows.Shapes.Shape.StrokeProperty, Theme.Accent).At(12) : null), Height = o.Note == "" ? 44 : 56, Tag = on ? "chosen" : null }.Named(o.Note == "" ? o.Name : $"{o.Name}, {o.Note}"); AutomationProperties.SetItemStatus(b, on ? "Chosen" : "");
            b.SetResourceReference(StyleProperty, "Option"); b.Click += (_, _) => { Dismiss(); if (!on) p.Picked(o); }; list.Children.Add(b); if (on || first == null) first = b;
        }
        if (first == null) return;
        var notes = list.Children.Cast<Button>().Any(b => b.Height > 44); var at = p.TransformToAncestor(top).TransformBounds(new Rect(p.RenderSize)); var full = list.Children.Cast<Button>().Sum(b => b.Height) + 14; double under = top.ActualHeight - at.Bottom - 19, over = at.Top - 19; var down = full <= under || under >= Math.Min(200, over);
        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list, Focusable = false }; scroller.SetResourceReference(StyleProperty, "Over");
        var width = notes ? 280d : p.Options().Any(o => o.Name.Length > 8) ? 240 : Math.Max(160, at.Width); var height = Math.Min(full, Math.Min(340, down ? under : over)); if (height >= full) scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        var card = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(6), Child = scroller, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Math.Max(8, at.Right - width), down ? at.Bottom + 7 : at.Top - 7 - height, 0, 0) }.Colour(Border.BackgroundProperty, Theme.Popup).Colour(Border.BorderBrushProperty, Theme.Edge);
        Over(card, Brushes.Transparent, first, false); p.IsOpen = true; SizeChangedEventHandler moved = (_, _) => Dismiss(); top.SizeChanged += moved; dismissed = () => { top.SizeChanged -= moved; p.IsOpen = false; };
    }

    /// <summary>
    /// The page "AI for apps". It is made once when it opens; what changes afterwards changes in place, so nothing jumps while a person looks at it.
    /// </summary>
    sealed class AiView : StackPanel, IDisposable
    {
        readonly MainWindow window; readonly AiForApps ai; readonly DispatcherTimer look = new() { Interval = TimeSpan.FromSeconds(5) }; int looks;
        readonly ToggleButton on; readonly Border need, none, list; readonly TextBlock needTitle, needText, code, modelText = Ui.Words("", 14, Theme.Muted); readonly Button needButton; readonly FrameworkElement codeRow, signRow; readonly StackPanel ask, missing, pcRow; readonly Tiles ready; readonly Pick model, limit, pc; readonly StackPanel rows = new();
        readonly Dictionary<AiApp, (ToggleButton Row, TextBlock Name, TextBlock Text, bool Known)> shown = []; Action needed = () => { };

        public AiView(MainWindow window)
        {
            this.window = window; ai = window.ai; Margin = new Thickness(0, 0, 28, 28);
            var back = Ui.Plain(Ui.Row(Ui.Line("back", 2.4), Ui.Words("Settings", 15, Theme.Accent, true).At(10)), "Back to Settings", () => window.Go(Place.Settings)).At(2, 4); back.HorizontalAlignment = HorizontalAlignment.Left; Children.Add(back.At(2, 4, 0, 16));
            on = Switch("Let apps ask your AI", Ui.Stack(Ui.Words("Let apps ask your AI", 16, bold: true), Ui.Words("It only answers. It can't open your files or change anything.", 14, Theme.Muted, wrap: true)), 76, 22); Turned(on, yes => { ai.Turn(yes); if (yes) _ = ai.LoadPcs(); }); Children.Add(Ui.Box(on, 0));

            // Something is missing: one card says what, and has the button for it.
            needTitle = Ui.Words("", 17, bold: true); needText = Ui.Words("", 14, Theme.Muted, wrap: true).At(0, 1); needButton = Ui.Button("", "Strong", () => needed(), null, 40); needButton.MinWidth = 96; needButton.VerticalAlignment = VerticalAlignment.Center;
            var texts = Ui.Stack(needTitle, needText).At(20, 0, 20); texts.VerticalAlignment = VerticalAlignment.Center; need = Ui.Box(Ui.Columns("auto * auto", Ui.Relay(64), texts, needButton), 16); need.Padding = new Thickness(18, 16, 16, 16);

            model = new Pick("Model") { Options = Models, Picked = o => ai.SetModel(o.Key) }; limit = new Pick("Daily limit") { Options = Limits, Picked = o => ai.SetLimit(int.Parse(o.Key)) }; pc = new Pick("Answering PC") { Options = Pcs, Picked = o => { if (ai.Pcs.Find(d => d.Id == o.Key) is { } d) window.Run(() => ai.Pick(d)); } };
            foreach (var p in new[] { model, limit, pc }) p.Click += (_, _) => window.OpenList(p);
            var isReady = Ui.Row(Ui.Tick(), Ui.Words("Ready", 15, bold: true).At(6)); isReady.VerticalAlignment = VerticalAlignment.Center;
            pcRow = Ui.Stack(Ui.Rule().At(22, 0, 22), Line("Answering PC", "For questions from your phone", pc));
            var left = Ui.Stack(Line("Relay", "Connects your apps to the AI", isReady), Ui.Rule().At(22, 0, 22), Line("Model", modelText, model), Ui.Rule().At(22, 0, 22), Line("Daily limit", "Questions for each app", limit), pcRow);
            none = Ui.Box(Ui.Stack(Ui.Words("No app has asked yet.", 16, bold: true, wrap: true), Ui.Words("An app shows here after it asks the first time.", 14, Theme.Muted, wrap: true).At(0, 2)), 22); list = Ui.Box(rows, 0);
            ready = new Tiles(400, 16); ready.Children.Add(Ui.Stack(Ui.Heading("AI").At(0, 0, 0, 10), Ui.Box(left, 0))); ready.Children.Add(Ui.Stack(Ui.Heading("Apps").At(0, 0, 0, 10), none, list));
            missing = Ui.Stack(Ui.Heading("AI").At(0, 0, 0, 10), need); ask = Ui.Stack(missing, ready).At(0, 26); Children.Add(ask);
            code = Ui.Words("", 14, bold: true); code.VerticalAlignment = VerticalAlignment.Center; var about = Ui.Words("", 14, Theme.Muted, wrap: true); var title = new Run("This PC's code") { FontWeight = FontWeights.SemiBold }; title.SetResourceReference(TextElement.ForegroundProperty, Theme.Text); about.Inlines.Add(title); about.Inlines.Add(new Run("\u2002 Your phone shows the same one when this PC answers.")); codeRow = Ui.Columns("* auto", about, code.At(16)).At(0, 26); Children.Add(codeRow);
            var signIn = Ui.Button("Sign in", "Outline", () => window.AskSignIn?.Invoke(), "Sign in to My Apps", 36); signIn.VerticalAlignment = VerticalAlignment.Center; var why = Ui.Words("Questions from your phone need you to sign in.", 14, Theme.Muted, wrap: true); why.VerticalAlignment = VerticalAlignment.Center; signRow = Ui.Columns("* auto", why, signIn.At(16)).At(0, 22); Children.Add(signRow);

            ai.Changed += Update; look.Tick += Look; look.Start(); Update(); if (ai.On) _ = ai.Look(); _ = ai.LoadPcs();
        }
        public void Dispose() { ai.Changed -= Update; look.Stop(); }

        /// <summary>While the page is open: what is missing may be there any moment, and another PC may come or go.</summary>
        void Look(object sender, EventArgs e) { looks++; if (ai.On && !ai.Able) _ = ai.Look(); if (looks % 3 == 0) _ = ai.LoadPcs(); }

        static ToggleButton Switch(string name, UIElement content, double height, double left) { var b = new ToggleButton { Height = height, Content = content }.Named(name).At(left, 0, 22); b.SetResourceReference(StyleProperty, "Switch"); return b; }
        /// <summary>Also when a screen reader does it, which is no click.</summary>
        static void Turned(ToggleButton b, Action<bool> to) { b.Checked += (_, _) => to(true); b.Unchecked += (_, _) => to(false); }
        static UIElement Line(string title, string text, FrameworkElement end) => Line(title, Ui.Words(text, 14, Theme.Muted), end);
        static UIElement Line(string title, TextBlock text, FrameworkElement end) { var t = Ui.Stack(Ui.Words(title, 16, bold: true), text); t.VerticalAlignment = VerticalAlignment.Center; var g = Ui.Columns("* auto", t, end).At(22, 0, 22); g.Height = 78; return g; }
        static void See(UIElement e, bool yes) { var v = yes ? Visibility.Visible : Visibility.Collapsed; if (e.Visibility != v) e.Visibility = v; }
        static void Put(TextBlock t, string s) { if (t.Text != s) t.Text = s; }

        List<Option> Models() { var many = ai.Relay.Models.Select(m => m.Provider).Distinct().Count() > 1; return ai.Relay.Models.Select(m => new Option(m.Key, m.Name, many ? m.From : "")).ToList(); }
        List<Option> Limits() => new[] { 50, 100, 200, 500 }.Concat([ai.Settings.AiLimit]).Distinct().OrderBy(n => n).Select(n => new Option(n.ToString(), n.ToString())).ToList();
        List<Option> Pcs() => ai.Pcs.Select(d => new Option(d.Id, d.Name, d.ThisOne ? ai.IsOpen(d) ? "This PC, ready" : "This PC" : ai.IsOpen(d) ? "Ready" : "Off now")).ToList();

        void Need(string title, string text, string button, Action act) { Put(needTitle, title); Put(needText, text); if (needButton.Content as string != button) { needButton.Content = button; needButton.Named(button == "Sign in" ? "Sign in to Claude" : button); } needed = act; }

        public void Update()
        {
            if (on.IsChecked != ai.On) on.IsChecked = ai.On; var state = ai.Relay.State; var fine = state == RelayState.Ready; See(ask, ai.On && state != RelayState.Unknown); See(missing, !fine); See(ready, fine); See(codeRow, fine && ai.On && ai.Key != null && window.account.SignedIn); See(signRow, ai.On && !window.account.SignedIn); if (!ai.On) return;
            switch (state)
            {
                case RelayState.Missing: Need("Relay", "Connects your apps to the AI. Apps can ask when it is installed.", "Install", ai.GetRelay); break;
                case RelayState.Old: Need("Relay needs an update", "Update it, then your apps can ask your AI.", "Update", ai.GetRelay); break;
                case RelayState.Silent: Need("Relay", "Relay does not answer now. Apps can ask when it runs again.", "Try again", () => _ = ai.Look()); break;
                case RelayState.NoAi: Need("No AI is signed in", "Relay is ready. Sign in to Claude to start.", "Sign in", () => { try { ai.SignIn(); } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); window.Say("The window to sign in did not open."); } }); break;
            }
            if (!fine) return;
            var answers = ai.Model ?? ai.Chosen; model.Show(answers?.Key ?? "", answers?.Name ?? "Choose"); Put(modelText, ai.Model != null ? ai.Unfit ? "Not available now" : "Answers all apps" : ai.Chosen is { } gone ? gone.From != gone.Maker ? $"{gone.From} is not available" : "Not available. Choose another." : "Choose one to start."); limit.Show(ai.Settings.AiLimit.ToString(), ai.Settings.AiLimit.ToString()); var pcs = ai.Pcs; See(pcRow, pcs.Count > 1); if (pcs.Count > 1) { var one = ai.AnsweringPc; pc.Show(one?.Id ?? "", one?.Name ?? "Choose"); }
            Rows(); if (ai.Key is { } key) Put(code, key.Code);
        }

        /// <summary>Adds and takes away single rows; the others only get new words.</summary>
        void Rows()
        {
            var apps = ai.Apps.ToList(); See(none, apps.Count == 0); See(list, apps.Count > 0); foreach (var gone in shown.Keys.Where(e => !apps.Contains(e)).ToList()) Take(gone);
            foreach (var e in apps)
            {
                var app = ai.Find(e.Id, e.Phone); if (shown.TryGetValue(e, out var had) && !had.Known && app != null) Take(e); // its icon came with the list
                if (!shown.TryGetValue(e, out var r))
                {
                    FrameworkElement icon = app != null ? Ui.Icon(app, 48) : new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(10) }.Colour(Border.BackgroundProperty, Theme.Tonal); TextBlock name = Ui.Words(e.Name, 16, bold: true), text = Ui.Words("", 14, Theme.Muted); var words = Ui.Stack(name, text).At(14, 0, 14); words.VerticalAlignment = VerticalAlignment.Center;
                    var row = Switch(e.Name, Ui.Columns("auto *", icon, words), 78, 18); row.IsChecked = ai.Allowed(e); Turned(row, yes => ai.Allow(e, yes)); r = (row, name, text, app != null); shown[e] = r;
                    var at = apps.IndexOf(e); var both = Ui.Stack(Ui.Rule().At(80, 0, 22), row); rows.Children.Insert(Math.Min(at, rows.Children.Count), both);
                }
                var twice = apps.Any(o => o != e && o.Id == e.Id); var where = !twice ? "" : e.Phone ? "Phone, " : "This PC, "; var may = ai.Allowed(e); var said = !may ? "Not allowed" : $"{AiForApps.CountOf(e)} of {ai.Settings.AiLimit} questions today"; if (twice) said = where + char.ToLowerInvariant(said[0]) + said.Substring(1);
                Put(r.Name, app?.Name ?? e.Name); Put(r.Text, said); if (r.Row.IsChecked != may) r.Row.IsChecked = may; AutomationProperties.SetHelpText(r.Row, said);
            }
            for (var i = 0; i < rows.Children.Count; i++) See(((StackPanel)rows.Children[i]).Children[0], i > 0);
        }
        void Take(AiApp e) { rows.Children.Remove((UIElement)shown[e].Row.Parent); shown.Remove(e); }
    }
}
