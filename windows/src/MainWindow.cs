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

/// <summary>The frame: title bar, where you are and the search, the groups on the left, the page, its details on the right, and what can lie on top.</summary>
sealed partial class MainWindow : Window
{
    readonly Store store; readonly Account account; readonly AiForApps ai; readonly Launcher apps;
    readonly TextBox search; readonly Button maximise; readonly ContentControl page = new() { IsTabStop = false }, commands = new() { IsTabStop = false, VerticalAlignment = VerticalAlignment.Center }; readonly Grid frame = new(), top = new(), work = new();
    readonly StackPanel groups = new(); readonly RadioButton[] places; readonly Border badge, pane; readonly TextBlock badgeText, crumb, aside; readonly Pick sort = new("Sort"); readonly Dictionary<string, (RadioButton Button, TextBlock Count)> shownGroups = [];
    readonly Border message; readonly TextBlock messageText; readonly Button undo; Action? undone; readonly DispatcherTimer messageTime = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly Dictionary<string, List<Action>> live = [];
    internal Launcher Apps => apps;
    Place place; string group = Launcher.Everything, category = "All"; string? openApp; ScrollViewer? scroll; IInputElement? before; string? wanted; bool clearing; const double Side = 228, Details = 360;

    public MainWindow(Store store, Account account, AiForApps ai, Launcher? apps = null)
    {
        this.store = store; this.account = account; this.ai = ai; this.apps = apps ?? new Launcher(store, new LocalApps());
        Title = "My Apps"; Width = Math.Min(1420, SystemParameters.WorkArea.Width * .92); Height = Math.Min(860, SystemParameters.WorkArea.Height * .92); MinWidth = 740; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/art/icon.ico")); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        this.Colour(BackgroundProperty, Theme.Background);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = default, UseAeroCaptionButtons = false });

        Button Caption(string shape, string name, Action click) { var b = new Button { Content = Ui.Line(shape, 1.2) }.Named(name); b.SetResourceReference(StyleProperty, "Caption"); b.Click += (_, _) => click(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b; }
        maximise = Caption("max", "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        var captions = Ui.Row(who.At(0, 0, 12), Caption("min", "Minimise", () => WindowState = WindowState.Minimized), maximise, Caption("close", "Close", Close)); captions.HorizontalAlignment = HorizontalAlignment.Right;
        var title = Ui.Words("My Apps", 13.5); title.VerticalAlignment = VerticalAlignment.Center;
        var tab = new Border { Width = 220, Height = 36, CornerRadius = new CornerRadius(8, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 0), Child = Ui.Row(Ui.Art("icon", 20).At(12, 0, 10), title) }.Colour(Border.BackgroundProperty, Theme.Background);
        var titleBar = new Border { Child = new Grid { Children = { tab, captions } } }.Colour(Border.BackgroundProperty, Theme.Header);

        crumb = Ui.Words("", 14); var where = Ui.Row(Ui.Words("My Apps", 14, Theme.Muted), Ui.Words("/", 14, Theme.Muted).At(8, 0, 8), crumb); where.VerticalAlignment = VerticalAlignment.Center;
        var path = new Border { Height = 34, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(15, 0, 15, 1), Child = where }.Colour(Border.BackgroundProperty, Theme.Card).Colour(Border.BorderBrushProperty, Theme.Line);
        search = Field("Search apps and the store", out var box); search.TextChanged += (_, _) => { if (clearing || !search.IsKeyboardFocusWithin && search.Text == "") return; if (place != Place.Home) { place = Place.Home; CloseAi(); } openApp = wanted = null; Draw(true); };
        search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && search.Text.Trim() != "") { OpenFirst(); e.Handled = true; } else if (e.Key == Key.Down) { (Find(page, _ => true))?.Focus(); e.Handled = true; } };
        var line = new Grid { Margin = new Thickness(16, 12, 16, 0) }; line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.42, GridUnitType.Star), MinWidth = 250, MaxWidth = 356 }); line.Children.Add(path); line.Children.Add(box.At(12).Cell(1));
        aside = Ui.Words("", 14, Theme.Muted); aside.VerticalAlignment = VerticalAlignment.Center; sort.Options = () => Launcher.Orders.ToList(); sort.Picked = o => { this.apps.SortBy(o.Key); home.ScrollToTop(); }; sort.Click += (_, _) => OpenList(sort); var head = Ui.Columns("* auto auto", commands, aside.At(16), sort.At(16)).At(16, 0, 16); head.Height = 56; commands.HorizontalAlignment = HorizontalAlignment.Left;

        badgeText = Ui.Words("", 11, Theme.OnAccent, true); badgeText.HorizontalAlignment = HorizontalAlignment.Center; badgeText.VerticalAlignment = VerticalAlignment.Center;
        badge = new Border { MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(4, 0, 4, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = badgeText }.Colour(Border.BackgroundProperty, Theme.Alert);
        places = [Nav("Store", Ui.Line("bag", 1.8), Place.Store), Nav("Updates", Ui.Line("updates", 2), Place.Updates), Nav("Settings", SettingsArt(), Place.Settings)];
        ((Grid)places[1].Content).Children.Add(badge.Cell(2));
        var upper = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = groups.At(0, 11, 0, 6) }; upper.SetResourceReference(StyleProperty, "Over"); var ways = Ui.Stack(Ui.Rule().At(16, 6, 16, 10), places[0], places[1]); // in a low window only the groups scroll
        var side = new DockPanel(); DockPanel.SetDock(places[2], Dock.Bottom); side.Children.Add(places[2].At(8, 6, 8, 14)); var both = new StackPanel { Children = { upper, ways } }; side.Children.Add(both); void Low() => upper.MaxHeight = Math.Max(60, side.ActualHeight - 54 - 93); side.SizeChanged += (_, _) => Low();
        var rail = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = side }.Colour(Border.BorderBrushProperty, Theme.Line);
        pane = new Border { BorderThickness = new Thickness(1, 0, 0, 0), Visibility = Visibility.Collapsed }.Colour(Border.BorderBrushProperty, Theme.Line);
        work.ColumnDefinitions.Add(new ColumnDefinition()); work.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); work.Children.Add(page); work.Children.Add(pane.Cell(1)); work.SizeChanged += (_, _) => Fit();

        messageText = Ui.Words("", 15, Theme.Background, wrap: true); AutomationProperties.SetLiveSetting(messageText, AutomationLiveSetting.Assertive);
        undo = Ui.Button("Undo", "Plain", () => { var u = undone; HideMessage(); u?.Invoke(); }, "Undo").At(24); undo.FontSize = 15; undo.FontWeight = FontWeights.Bold; undo.VerticalAlignment = VerticalAlignment.Center; undo.Colour(ForegroundProperty, Theme.Background);
        message = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(20, 12, 20, 13), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24), Visibility = Visibility.Collapsed, Child = Ui.Columns("* auto", messageText, undo) }.Colour(Border.BackgroundProperty, Theme.Text);
        messageTime.Tick += (_, _) => HideMessage();

        foreach (var h in new[] { new GridLength(44), GridLength.Auto, GridLength.Auto, new GridLength(1), new GridLength(1, GridUnitType.Star) }) frame.RowDefinitions.Add(new RowDefinition { Height = h }); frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Side) }); frame.ColumnDefinitions.Add(new ColumnDefinition());
        frame.Children.Add(titleBar.Cell(0, 0, 2)); frame.Children.Add(line.Cell(0, 1, 2)); frame.Children.Add(head.Cell(0, 2, 2)); frame.Children.Add(Ui.Rule().Cell(0, 3, 2)); frame.Children.Add(rail.Cell(0, 4)); frame.Children.Add(work.Cell(1, 4)); frame.Children.Add(message.Cell(1, 4));
        top.Children.Add(frame); Content = top;

        StateChanged += (_, _) =>
        {
            var big = WindowState == WindowState.Maximized; top.Margin = big ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : default; // Windows pushes a maximised window past the edges
            maximise.Content = Ui.Line(big ? "restore" : "max", 1.2); maximise.Named(big ? "Restore" : "Maximise");
        };
        PreviewKeyDown += Keys; Activated += (_, _) => { if (store.Apps != null && !store.Loading) store.ReadInstalled(); this.apps.Look(); };
        store.Changed += Arrive; this.apps.Changed += Draw; account.Changed += Draw; store.Progress += Tick; store.Said += Say; this.apps.Said += Say; Theme.Changed += Draw; // the store's own changes come through the launcher
        Closed += (_, _) => { store.Changed -= Arrive; this.apps.Changed -= Draw; account.Changed -= Draw; store.Progress -= Tick; store.Said -= Say; this.apps.Said -= Say; Theme.Changed -= Draw; messageTime.Stop(); aiPage?.Dispose(); Ui.Forget(); };
        this.apps.Look(); Draw();
#if TEST
        Hooks.Hide(this);
#endif
    }

    /// <summary>A search field with its words, a magnifier and the blue line under it.</summary>
    internal static TextBox Field(string hint, out Border box, double round = 5, double high = 34)
    {
        var t = new TextBox { BorderThickness = default, Background = Brushes.Transparent, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null, MaxLength = 80 }.Named(hint); t.Colour(ForegroundProperty, Theme.Text).Colour(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, Theme.Text);
        var words = Ui.Words(hint, 14, Theme.Muted).At(3); words.VerticalAlignment = VerticalAlignment.Center; words.IsHitTestVisible = false; t.TextChanged += (_, _) => words.Visibility = t.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        var find = Ui.Line("find", 1.8); find.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Theme.Muted); var field = new Grid(); field.Children.Add(t); field.Children.Add(words);
        var flat = round < high / 2 - 1; var under = new Border { Height = 1.6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2, 0, 2, 0), IsHitTestVisible = false, Visibility = flat ? Visibility.Visible : Visibility.Collapsed }.Colour(Border.BackgroundProperty, Theme.Accent);
        var row = flat ? Ui.Columns("* auto", field, find.At(10, 0, 2)) : Ui.Columns("auto *", find.At(4, 0, 12), field); row.Margin = new Thickness(10, 0, 10, 1); var all = new Grid(); all.Children.Add(row); all.Children.Add(under);
        box = new Border { Height = high, CornerRadius = new CornerRadius(round), BorderThickness = new Thickness(1), Child = all }.Colour(Border.BackgroundProperty, Theme.Card).Colour(Border.BorderBrushProperty, Theme.Edge); return t;
    }

    static RadioButton SideButton(string name, UIElement? art, FrameworkElement? end, Action go)
    {
        var g = Ui.Columns("auto * auto", art == null ? null : new Grid { Width = 18, Height = 18, Margin = new Thickness(-1, 0, 13, 0), Children = { art } }, new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }, end);
        var b = new RadioButton { Content = g, GroupName = "places", HorizontalContentAlignment = HorizontalAlignment.Stretch }.Named(name); b.SetResourceReference(StyleProperty, "Nav"); b.Click += (_, _) => go(); return b;
    }
    RadioButton Nav(string name, UIElement art, Place to) => SideButton(name, art, null, () => Go(to));
    static UIElement SettingsArt()
    {
        var c = new Canvas { Width = 18, Height = 17 };
        foreach (var (y, x) in new[] { (4, 9), (13, 3) })
        {
            var l = Ui.Line("settings", 2); if (y == 4) c.Children.Add(l);
            var k = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7 }; k.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = System.Windows.Data.RelativeSource.Self }); Canvas.SetLeft(k, x); Canvas.SetTop(k, y - 3.5); c.Children.Add(k);
        }
        return c;
    }
    /// <summary>The groups with how many apps each has. A button stays where it is while its number changes.</summary>
    void DrawSide()
    {
        var want = apps.Ready ? apps.Groups : [Launcher.Often, Launcher.Everything]; if (!want.Contains(group)) group = Launcher.Everything;
        if (!want.SequenceEqual(shownGroups.Keys))
        {
            groups.Children.Clear(); shownGroups.Clear();
            foreach (var g in want) { var n = Ui.Words("", 13, Theme.Muted); n.FontWeight = FontWeights.Normal; var b = SideButton(g, null, n, () => GoGroup(g)); shownGroups[g] = (b, n); groups.Children.Add(b); }
        }
        foreach (var g in shownGroups) { var n = apps.In(g.Key).Count; g.Value.Count.Text = apps.Ready ? n.ToString() : ""; g.Value.Button.Named(apps.Ready ? $"{g.Key}, {n}" : g.Key); g.Value.Button.IsChecked = place == Place.Home && !Searching && g.Key == group; }
        for (var i = 0; i < places.Length; i++) places[i].IsChecked = place == Place.Store + i;
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var alt = Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.System && e.SystemKey == Key.Left;
        if (e.Key == Key.Escape && top.Children.Count > 1) { Dismiss(); e.Handled = true; }
        else if (top.Children.Count > 1) { }
        else if (e.Key == Key.Escape && search.Text != "") { search.Text = ""; e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && openApp != null) { CloseDetails(); e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && (aiPage != null || choosing)) { Go(Place.Settings); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F5) { _ = store.Refresh(); apps.Look(0); e.Handled = true; }
    }

    bool Searching => place == Place.Home && search.Text.Trim() != "";
    internal void Go(Place to) { place = to; openApp = wanted = null; CloseAi(); ClearSearch(); Draw(true); }
    /// <summary>Not as if the person had emptied it, which shows Home.</summary>
    void ClearSearch() { clearing = true; search.Text = ""; clearing = false; }
    internal void GoGroup(string to) { group = to; Go(Place.Home); }
    /// <summary>Shows an app of the store with its details, wherever the window is now.</summary>
    internal void OpenApp(StoreApp a) { wanted = null; if (place is Place.Settings or Place.Account) { place = Place.Store; CloseAi(); } openApp = (a.IsPhone ? "phone " : "store ") + a.Id; Draw(); FocusDetails(); }
    /// <summary>For another program: the page of this app. When the list is not here yet, or older than the app, the page opens as soon as the list comes. An app that the store doesn't have shows the store.</summary>
    internal void GoApp(string id) { Dismiss(); Go(Place.Store); wanted = id; _ = store.Refresh(); Arrive(); }
    void Arrive()
    {
        if (wanted == null) return; var a = store.Apps?.Find(x => x.Id == wanted) ?? store.PhoneApps.Find(x => x.Id == wanted);
        if (a != null) OpenApp(a); else if (!store.Loading && !store.Offline) wanted = null;
    }
    void OpenDetails(Entry e) { openApp = e.Key; Draw(); FocusDetails(); }
    void CloseDetails() { var name = Current() is { } a ? a.Name : Here()?.Name; openApp = null; Draw(); if (name != null) (Find(page, c => AutomationProperties.GetName(c) == name))?.Focus(); }
    void FocusDetails() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (openApp != null && pane.Child is DependencyObject o) Find(o, _ => true)?.Focus(); }));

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
    void Draw(bool fresh)
    {
        // The same page again keeps its place and the keyboard's; another page starts at the top.
        var offset = fresh ? 0 : scroll?.VerticalOffset ?? 0; var focused = work.IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject f ? AutomationProperties.GetName(f) : null; var inPane = pane.IsKeyboardFocusWithin;
        live.Clear(); Notice(); if (place == Place.Account && !account.SignedIn) place = Place.Home; if (place != Place.Settings) CloseAi(); if (place is Place.Settings or Place.Account) openApp = null;
        var n = store.Updates.Count; badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; badgeText.Text = n > 99 ? "99" : n.ToString(); places[1].Named(n > 0 ? $"Updates, {n} ready" : "Updates");
        DrawSide(); DrawWho(); DrawHead(); DrawDetails();
#if TEST
        Hooks.Page = openApp ?? (store.Apps == null ? "no list" : place.ToString());
#endif
        if (aiPage != null && !fresh && page.Content == scroll && scroll?.Content == aiPage) { aiPage.Update(); return; } // changed where it is, never drawn again
        if (place == Place.Home) { DrawHome(fresh); scroll = home; if (page.Content != home) page.Content = home; }
        else
        {
            UIElement body = aiPage != null ? aiPage : place == Place.Account ? AccountPage() : place == Place.Settings ? choosing ? ShowsPage() : SettingsPage() : store.Offline && !store.Loading && (store.Apps == null || place == Place.Store) ? OfflinePage() : store.Apps == null ? WaitingPage() : place == Place.Updates ? UpdatesPage() : StorePage();
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body, Focusable = false }; scroll.SetResourceReference(StyleProperty, "Over"); page.Content = scroll;
            if (offset > 0) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset); }
        }
        if (!string.IsNullOrEmpty(focused) && !work.IsKeyboardFocusWithin) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (!search.IsKeyboardFocusWithin) Find(inPane ? pane : page, c => AutomationProperties.GetName(c) == focused)?.Focus(); }));
    }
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
        var box = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(28), Child = card, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Colour(Border.BackgroundProperty, Theme.Card).Colour(Border.BorderBrushProperty, Theme.Edge);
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
