using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace MyApps;

enum Place { Home, Store, Updates, Settings, Account }

/// <summary>The frame: title bar, the four places on the left, the page with its head, and what can lie on top.</summary>
sealed partial class MainWindow : Window
{
    readonly Store store; readonly Account account; readonly AiForApps ai; readonly Launcher apps;
    readonly TextBox search; readonly Button maximise; readonly ContentControl page = new() { IsTabStop = false }, commands = new() { IsTabStop = false, VerticalAlignment = VerticalAlignment.Center }; readonly Grid frame = new(), top = new(), work = new(), head, line;
    readonly WrapPanel groups = new(); readonly RadioButton[] places; readonly Border badge, field; readonly TextBlock title, aside; readonly Pick sort = new("Sort"); readonly Dictionary<string, RadioButton> shownGroups = [];
    readonly Border message; readonly TextBlock messageText; readonly Button undo; Action? undone; readonly DispatcherTimer messageTime = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly Dictionary<string, List<Action>> live = [];
    internal Launcher Apps => apps;
    Place place; string group = Launcher.Everything; string? openApp; ScrollViewer? scroll; IInputElement? before; string? wanted; bool elseHome, clearing; string? shownPage; bool quiet; double left; (Rect At, StoreApp App)? from; const double Side = 116;

    public MainWindow(Store store, Account account, AiForApps ai, Launcher? apps = null)
    {
        this.store = store; this.account = account; this.ai = ai; this.apps = apps ?? new Launcher(store, new LocalApps());
        Title = "My Apps"; Width = Math.Min(1420, SystemParameters.WorkArea.Width * .92); Height = Math.Min(860, SystemParameters.WorkArea.Height * .92); MinWidth = 740; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/art/icon.ico")); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Glass.Under(this, Theme.Window, moves: true);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 56, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(-1), CornerRadius = default, UseAeroCaptionButtons = false });

        Button Caption(string shape, string name, Action click) { var b = new Button { Content = Ui.Line(shape, 1) }.Named(name); b.SetResourceReference(StyleProperty, shape == "close" ? "CaptionClose" : "Caption"); b.Click += (_, _) => click(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b; }
        maximise = Caption("max", "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        var captions = Ui.Row(who.At(0, 0, 8), Caption("min", "Minimise", () => WindowState = WindowState.Minimized), maximise, Caption("close", "Close", Close)); captions.HorizontalAlignment = HorizontalAlignment.Right; captions.VerticalAlignment = VerticalAlignment.Top; // flush with the edges, as in Windows: the corner of the screen closes a maximised window
        var name = Ui.Words("My Apps", 14); name.VerticalAlignment = VerticalAlignment.Center; var titleBar = new Grid { Children = { Ui.Row(Ui.Art("icon", 24).At(20, 0, 10), name), captions } };

        search = Field("Search apps and the store", out field, 21, 42); search.TextChanged += (_, _) => { if (clearing || !search.IsKeyboardFocusWithin && search.Text == "") return; if (place != Place.Home) { place = Place.Home; CloseAi(); } openApp = wanted = null; Draw(true); };
        search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && search.Text.Trim() != "") { OpenFirst(); e.Handled = true; } else if (e.Key == Key.Down) { (Find(page, _ => true))?.Focus(); e.Handled = true; } };
        title = Ui.Heading("", 26); aside = Ui.Words("", 14, Theme.Muted); title.VerticalAlignment = aside.VerticalAlignment = field.VerticalAlignment = VerticalAlignment.Center; head = Ui.Columns("* auto auto auto", title.At(4), aside.At(16), commands.At(16), field.At(16)); head.Margin = new Thickness(0, 6, 28, 12); head.Height = 48; void Room() => field.Width = Math.Max(230, Math.Min(360, ActualWidth * .28)); SizeChanged += (_, _) => Room(); Room();
        sort.Options = () => Launcher.Orders.ToList(); sort.Picked = o => { this.apps.SortBy(o.Key); home.ScrollToTop(); }; sort.Click += (_, _) => OpenList(sort); sort.VerticalAlignment = VerticalAlignment.Top; line = Ui.Columns("* auto", groups, sort.At(16)); line.Margin = new Thickness(0, 0, 28, 6);

        badge = Ui.Count(0); badge.HorizontalAlignment = HorizontalAlignment.Right; badge.VerticalAlignment = VerticalAlignment.Top; badge.Margin = new Thickness(0, 5, 13, 0);
        places = [Nav("Apps", Ui.AppsArt(18), Place.Home), Nav("Store", Ui.Line("bag", 1.8), Place.Store), Nav("Updates", Ui.Line("updates", 2), Place.Updates), Nav("Settings", Ui.SettingsArt(), Place.Settings)];
        ((Grid)places[2].Content).Children.Add(badge); var rail = Ui.Stack(places).At(14, 20); work.Children.Add(page);

        messageText = Ui.Words("", 14.5, Theme.OnNote, wrap: true); AutomationProperties.SetLiveSetting(messageText, AutomationLiveSetting.Assertive);
        undo = Ui.Button("Undo", "Plain", () => { var u = undone; HideMessage(); u?.Invoke(); }, "Undo").At(24); undo.FontSize = 14.5; undo.FontWeight = FontWeights.SemiBold; undo.VerticalAlignment = VerticalAlignment.Center; undo.Colour(ForegroundProperty, Theme.NoteLink);
        message = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(26, 13, 26, 14), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24), Visibility = Visibility.Collapsed, Child = Ui.Columns("* auto", messageText, undo) }.Colour(Border.BackgroundProperty, Theme.Note);
        messageTime.Tick += (_, _) => HideMessage();

        foreach (var h in new[] { new GridLength(56), GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) frame.RowDefinitions.Add(new RowDefinition { Height = h }); frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Side) }); frame.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetRowSpan(rail, 3); foreach (var e in new UIElement[] { titleBar.Cell(0, 0, 2), rail.Cell(0, 1), head.Cell(1, 1), line.Cell(1, 2), work.Cell(1, 3), message.Cell(1, 3) }) frame.Children.Add(e);
        top.Children.Add(frame); Content = top;

        SizeChanged += (_, _) => Fit(); StateChanged += (_, _) =>
        {
            var big = WindowState == WindowState.Maximized; Fit();
            maximise.Content = Ui.Line(big ? "restore" : "max", 1); maximise.Named(big ? "Restore" : "Maximise");
        };
        PreviewKeyDown += Keys; Activated += (_, _) => { if (store.Apps != null && !store.Loading) store.ReadInstalled(); this.apps.Look(); };
        store.Changed += Arrive; this.apps.Changed += Draw; account.Changed += Draw; store.Progress += Tick; store.Said += Say; this.apps.Said += Say; Theme.Changed += Draw; // the store's own changes come through the launcher
        Closed += (_, _) => { store.Changed -= Arrive; this.apps.Changed -= Draw; account.Changed -= Draw; store.Progress -= Tick; store.Said -= Say; this.apps.Said -= Say; Theme.Changed -= Draw; messageTime.Stop(); aiPage?.Dispose(); Ui.Forget(); };
        this.apps.Look(); Draw();
#if TEST
        Hooks.Hide(this);
#endif
    }

    /// <summary>A maximised window is larger than the screen: what is in it stays on the screen, to the pixel.</summary>
    void Fit()
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle; top.Margin = WindowState == WindowState.Maximized && Monitors.Window(h) is { } w && Monitors.Of(h) is { } m && PresentationSource.FromVisual(this)?.CompositionTarget is { } t ? Monitors.Past(w, m.Work, t.TransformToDevice.M11) : default;
    }

    /// <summary>A search field with its words, a magnifier, and a line around it while somebody types.</summary>
    internal static TextBox Field(string hint, out Border box, double round = 20, double high = 40)
    {
        var t = new TextBox { BorderThickness = default, Background = Brushes.Transparent, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null, MaxLength = 80 }.Named(hint); t.Colour(ForegroundProperty, Theme.Text).Colour(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, Theme.Text);
        var words = Ui.Words(hint, 14, Theme.Muted).At(3); words.VerticalAlignment = VerticalAlignment.Center; words.IsHitTestVisible = false; t.TextChanged += (_, _) => words.Visibility = t.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        var find = Ui.Line("find", 1.8); find.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Theme.Text); var field = new Grid(); field.Children.Add(t); field.Children.Add(words);
        var row = Ui.Columns("auto *", find.At(6, 0, 12), field); row.Margin = new Thickness(9, 0, 12, 1); var edge = new Border { CornerRadius = new CornerRadius(round), BorderThickness = new Thickness(1.5), Opacity = 0, IsHitTestVisible = false }.Colour(Border.BorderBrushProperty, Theme.Accent); t.IsKeyboardFocusedChanged += (_, _) => edge.Opacity = t.IsKeyboardFocused ? 1 : 0;
        box = new Border { Height = high, CornerRadius = new CornerRadius(round), Child = new Grid { Children = { row, edge } } }.Colour(Border.BackgroundProperty, Theme.Field); return t;
    }

    RadioButton Nav(string name, UIElement art, Place to)
    {
        var t = new TextBlock { Text = name, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center }.Colour(TextBlock.ForegroundProperty, Theme.Text).At(0, 7); var s = Ui.Stack(new Grid { Height = 20, Children = { art }, HorizontalAlignment = HorizontalAlignment.Center }, t); s.VerticalAlignment = VerticalAlignment.Center;
        var b = new RadioButton { Content = new Grid { Children = { s } }, GroupName = "places" }.Named(name); b.SetResourceReference(StyleProperty, "Nav"); b.Click += (_, _) => { if (to == Place.Home) GoGroup(Launcher.Everything); else Go(to); }; return b;
    }
    /// <summary>The groups in a row; it wraps when the window is narrow. A button stays where it is while its number changes.</summary>
    void DrawSide()
    {
        var want = apps.Ready ? apps.Groups.OrderBy(g => g != Launcher.Everything).ToList() : [Launcher.Everything, Launcher.Often]; if (!want.Contains(group)) group = Launcher.Everything;
        if (!want.SequenceEqual(shownGroups.Keys))
        {
            groups.Children.Clear(); shownGroups.Clear();
            foreach (var g in want) { var b = new RadioButton { Content = g == Launcher.Everything ? "All" : g, GroupName = "groups", FontSize = 13.5 }.At(0, 0, 8, 8); b.SetResourceReference(StyleProperty, "Tab"); b.Click += (_, _) => GoGroup(g); shownGroups[g] = b; groups.Children.Add(b); }
        }
        foreach (var g in shownGroups) { g.Value.Named(apps.Ready ? $"{g.Key}, {apps.In(g.Key).Count}" : g.Key); g.Value.IsChecked = place == Place.Home && !Searching && g.Key == group; }
        for (var i = 0; i < places.Length; i++) places[i].IsChecked = place == Place.Home + i;
    }

    void Keys(object sender, KeyEventArgs e)
    {
        if (Shuffle.Takes(this, e)) return; if (e.Key == Key.Escape && e.OriginalSource is TextBox { Parent: Panel } t && t != search && AutomationProperties.GetName(t).StartsWith("New name", StringComparison.Ordinal)) return;
        var alt = Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.System && e.SystemKey == Key.Left && !Shuffle.Has(e.OriginalSource);
        if (e.Key == Key.Escape && top.Children.Count > 1) { Dismiss(); e.Handled = true; }
        else if (top.Children.Count > 1) { }
        else if (e.Key == Key.Escape && search.Text != "") { search.Text = ""; e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && openApp != null) { CloseDetails(); e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && (aiPage != null || choosing)) { Go(Place.Settings); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { if (place != Place.Home || openApp != null) Go(Place.Home); search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F5) { _ = store.Refresh(); apps.Look(0); e.Handled = true; }
    }

    bool Searching => place == Place.Home && search.Text.Trim() != "";
    internal void Go(Place to) { place = to; openApp = wanted = null; CloseAi(); ClearSearch(); Draw(true); }
    /// <summary>Not as if the person had emptied it, which shows Home.</summary>
    void ClearSearch() { clearing = true; search.Text = ""; clearing = false; }
    internal void GoGroup(string to) { group = to; Go(Place.Home); }
    /// <summary>Shows an app of the store with its details, wherever the window is now.</summary>
    internal void OpenApp(StoreApp a) => OpenApp(a, null);
    void OpenApp(StoreApp a, FrameworkElement? picture) { wanted = null; if (place is Place.Settings or Place.Account) { place = Place.Store; CloseAi(); } from = picture is { IsVisible: true } p && work.IsAncestorOf(p) ? (p.TransformToAncestor(work).TransformBounds(new Rect(p.RenderSize)), a) : null; Show((a.IsPhone ? "phone " : "store ") + a.Id); }
    /// <summary>The page of an app, in place of the list. The list is where it was when the person comes back.</summary>
    void Show(string app) { wanted = null; if (openApp == null) left = scroll?.VerticalOffset ?? 0; openApp = app; Draw(); FocusDetails(); }
    /// <summary>For another program: the page of this app. When the list is not here yet, or older than the app, the page opens as soon as the list comes. An app that the store doesn't have shows the store, or Home with `home`, and then nothing waits for a connection either.</summary>
    internal void GoApp(string id, bool home = false) { Dismiss(); if (home) GoGroup(Launcher.Everything); else Go(Place.Store); wanted = id; elseHome = home; _ = store.Refresh(); Arrive(); }
    void Arrive()
    {
        if (wanted == null) return; var a = store.Apps?.Find(x => x.Id == wanted) ?? store.PhoneApps.Find(x => x.Id == wanted);
        if (a != null) OpenApp(a); else if (!store.Loading && (elseHome || !store.Offline)) wanted = null;
    }
    internal void GoShows() { Go(Place.Settings); choosing = true; Draw(true); }
    void OpenDetails(Entry e) => Show(e.Key);
    void CloseDetails() { var name = Current() is { } a ? a.Name : Here()?.Name; openApp = null; quiet = true; Draw(); quiet = false; if (left > 0 && scroll != null) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(left); } if (name != null) (Find(page, c => AutomationProperties.GetName(c) == name))?.Focus(); }
    void FocusDetails() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (openApp != null) Find(page, _ => true)?.Focus(); }));

    /// <summary>The app of the store whose details are open, or null.</summary>
    StoreApp? Current() => openApp == null ? null : openApp.StartsWith("phone ", StringComparison.Ordinal) ? store.PhoneApps.Find(a => openApp == "phone " + a.Id) : (store.Apps ?? []).Find(a => openApp == "store " + a.Id);
    /// <summary>The app of this PC whose details are open, or null.</summary>
    Entry? Here() => openApp == null ? null : apps.Find(openApp);

    /// <summary>When work on an app began or ended, so its button can change into the ring and back; and how wide that button was.</summary>
    readonly Dictionary<string, DateTime> changed = []; readonly Dictionary<string, double> wide = []; HashSet<string>? working;
    void Notice()
    {
        var now = new HashSet<string>((store.Apps ?? []).Where(a => store.WorkOf(a) != null).Select(a => a.Id));
        if (working != null) foreach (var id in now.Except(working).Concat(working.Except(now)).ToList()) changed[id] = DateTime.UtcNow;
        working = now;
    }

    void Draw() => Draw(false);
    /// <summary>Changed while an app is held, so it is drawn when the app is let go; and changed by the page itself, which shows it already.</summary>
    bool later, putting; void Held() { if (!later) return; later = false; Draw(); }
    void Draw(bool fresh)
    {
        if (putting) return; if (fresh) Shuffle.Stop(this); else if (Shuffle.In(this)) { later = true; return; }
        // The same page again keeps its place and the keyboard's; another page starts at the top.
        var key = openApp ?? $"{place} {group} {aiPage != null} {choosing} {store.Apps == null}"; if (openApp == null && Searching) key = "search"; var other = key != shownPage && !quiet; shownPage = key; var offset = fresh || quiet || other ? 0 : scroll?.VerticalOffset ?? 0; var focused = work.IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject f ? AutomationProperties.GetName(f) : null;
        live.Clear(); Notice(); if (place == Place.Account && !account.SignedIn) place = Place.Home; if (place != Place.Settings) CloseAi(); if (place is Place.Settings or Place.Account || Current() == null && Here() == null) openApp = null;
        var n = store.Updates.Count; badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; ((TextBlock)badge.Child).Text = n > 99 ? "99" : n.ToString(); places[2].Named(n > 0 ? $"Updates, {n} ready" : "Updates");
        DrawSide(); DrawWho(); DrawHead();
#if TEST
        Hooks.Page = openApp ?? (store.Apps == null ? "no list" : place.ToString());
#endif
        if (aiPage != null && !fresh && page.Content == scroll && scroll?.Content == aiPage) { aiPage.Update(); return; } // changed where it is, never drawn again
        if (openApp == null && place == Place.Home) { DrawHome(fresh); scroll = home; if (page.Content != home) page.Content = home; if (other) RiseHome(); }
        else
        {
            UIElement body = openApp != null ? AppPage() : aiPage != null ? aiPage : place == Place.Account ? AccountPage() : place == Place.Settings ? choosing ? ShowsPage() : SettingsPage() : store.Offline && !store.Loading && (store.Apps == null || place == Place.Store) ? OfflinePage() : store.Apps == null ? WaitingPage() : place == Place.Updates ? UpdatesPage() : StorePage();
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body, Focusable = false }; scroll.SetResourceReference(StyleProperty, "Over"); page.Content = scroll; if (other) Enter((FrameworkElement)body);
            if (offset > 0) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset); }
        }
        if (!string.IsNullOrEmpty(focused) && !work.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (!search.IsKeyboardFocusWithin) Find(page, c => AutomationProperties.GetName(c) == focused)?.Focus(); }));
    }
    /// <summary>A new page comes up; the picture of the card that was pressed grows into the page of its app.</summary>
    void Enter(FrameworkElement body)
    {
        var f = from; from = null; if (!Motion.On) return; scroll!.UpdateLayout();
        if (openApp != null && f is { } was && grow is { ActualWidth: > 0 } g && work.IsAncestorOf(g)) { Rect At(FrameworkElement e) => e.TransformToAncestor(work).TransformBounds(new Rect(e.RenderSize)); Motion.Grow(g, was.At, At(g)); if (growArt is { ActualWidth: > 0 } p) { var now = At(p); var small = Math.Min(was.At.Width / now.Width, was.At.Height / now.Height); double w = now.Width * small, h = now.Height * small; Motion.Grow(p, new Rect(was.At.X + (was.At.Width - w) / 2, was.At.Y + (was.At.Height - h) / 2, w, h), now); } if (body is StackPanel b) for (var i = 1; i < b.Children.Count; i++) Motion.Rise((FrameworkElement)b.Children[i], 24, Motion.Page, Math.Min(i * 30, 160)); }
        else if (cards is { } c && c.IsVisible && place == Place.Store && openApp == null) { Motion.Rise(c, 60); Motion.Rise((FrameworkElement)((StackPanel)body).Children[0], 24, Motion.Page); } else if (aiPage == null && body is StackPanel s) Motion.Rise(s);
    }
    FrameworkElement? grow; Panel? cards;
    static Control? Find(DependencyObject o, Func<Control, bool> which)
    {
        if (o is Control { Focusable: true, IsVisible: true, IsEnabled: true } c && which(c)) return c;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Find(VisualTreeHelper.GetChild(o, i), which) is { } found) return found;
        return null;
    }
    void Tick(string id) { if (live.TryGetValue(id, out var l)) foreach (var u in l) u(); }
    void Live(StoreApp a, Action update) { if (!live.TryGetValue(a.Id, out var l)) live[a.Id] = l = []; l.Add(update); update(); }

    void HideMessage() { messageTime.Stop(); message.Visibility = Visibility.Collapsed; undone = null; }
    internal void Say(string text) => Say(text, null);
    void Say(string text, Action? back)
    {
        undone = back; undo.Visibility = back == null ? Visibility.Collapsed : Visibility.Visible; messageText.Text = text; message.Visibility = Visibility.Visible; messageTime.Stop(); messageTime.Start();
        (UIElementAutomationPeer.FromElement(messageText) ?? UIElementAutomationPeer.CreatePeerForElement(messageText))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Lays a card over everything until it is answered. Escape closes it.</summary>
    void Ask(UIElement card, Control first)
    {
        var box = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(28), Child = card, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Colour(Border.BackgroundProperty, Theme.Popup).Colour(Border.BorderBrushProperty, Theme.Edge);
        Over(box, new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)), first);
    }
    /// <summary>Something on top of the window. A click beside it closes it.</summary>
    void Over(UIElement card, Brush behind, Control? first, bool rest = true)
    {
        Dismiss(); before = Keyboard.FocusedElement; var shade = new Border { Background = behind }; shade.MouseLeftButtonDown += (_, _) => Dismiss();
        var over = new Grid(); over.Children.Add(shade); over.Children.Add(card); KeyboardNavigation.SetTabNavigation(over, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetControlTabNavigation(over, KeyboardNavigationMode.Cycle);
        WindowChrome.SetIsHitTestVisibleInChrome(over, true); if (rest) frame.IsEnabled = false; top.Children.Add(over); Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => first?.Focus()));
    }
    Action? dismissed;
    internal void Dismiss() { if (top.Children.Count < 2) return; var d = dismissed; dismissed = null; d?.Invoke(); top.Children.RemoveAt(1); frame.IsEnabled = true; before?.Focus(); before = null; }
}
