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

enum Place { Apps, Updates, Settings, Account }

/// <summary>The frame: title bar with search, the places on the left, the page, and what can lie on top of it.</summary>
sealed partial class MainWindow : Window
{
    readonly Store store; readonly Account account; readonly AiForApps ai;
    readonly Border titleBar; readonly TextBox search; readonly Button maximise; readonly ContentControl page = new() { IsTabStop = false }; readonly Grid frame = new(), top = new();
    readonly RadioButton[] places; readonly Border badge; readonly TextBlock badgeText;
    readonly Border message; readonly TextBlock messageText; readonly DispatcherTimer messageTime = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly Dictionary<string, List<Action>> live = [];
    Place place; string? openApp; string category = "All"; double homeScroll; ScrollViewer? scroll; IInputElement? before; string? wanted;

    public MainWindow(Store store, Account account, AiForApps ai)
    {
        this.store = store; this.account = account; this.ai = ai;
        Title = "My Apps"; Width = 1120; Height = 760; MinWidth = 740; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/art/icon.ico")); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        this.Colour(BackgroundProperty, Theme.Background);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 72, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = default, UseAeroCaptionButtons = false });

        search = new TextBox { BorderThickness = default, Background = Brushes.Transparent, FontSize = 15, VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null, MaxLength = 80 }.Named("Search apps");
        search.Colour(ForegroundProperty, Theme.Text).Colour(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, Theme.Text);
        var hint = Ui.Words("Search apps", 15, Theme.Muted).At(3); hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false;
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; if (search.IsKeyboardFocusWithin || search.Text != "") { openApp = wanted = null; place = Place.Apps; places![0].IsChecked = true; homeScroll = 0; Draw(); } };
        var find = Ui.Line("find"); System.Windows.Documents.TextElement.SetForeground(find, null); find.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Theme.Muted);
        var field = new Grid(); field.Children.Add(search); field.Children.Add(hint);
        var box = new Border { Height = 42, CornerRadius = new CornerRadius(21), Padding = new Thickness(18, 0, 16, 0), MaxWidth = 500, BorderThickness = new Thickness(2), Child = Ui.Columns("auto *", find.At(0, 0, 10), field) }.Colour(Border.BackgroundProperty, Theme.Card);
        search.GotKeyboardFocus += (_, _) => box.Colour(Border.BorderBrushProperty, Theme.Accent); search.LostKeyboardFocus += (_, _) => box.BorderBrush = null;
        WindowChrome.SetIsHitTestVisibleInChrome(box, true);

        Button Caption(string shape, string name, Action click) { var b = new Button { Content = Ui.Line(shape, 1.2) }.Named(name); b.SetResourceReference(StyleProperty, "Caption"); b.Click += (_, _) => click(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b; }
        maximise = Caption("max", "Maximise", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        var captions = Ui.Row(Caption("min", "Minimise", () => WindowState = WindowState.Minimized), maximise, Caption("close", "Close", Close)).At(0, 0, 11); captions.VerticalAlignment = VerticalAlignment.Center;
        var logo = Ui.Art("icon", 36).At(30); logo.HorizontalAlignment = HorizontalAlignment.Left;
        var bar = new Grid(); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 96 }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.7, GridUnitType.Star), MaxWidth = 500 }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 246 });
        var right = Ui.Row(who.At(0, 0, 14), captions); right.HorizontalAlignment = HorizontalAlignment.Right; bar.Children.Add(logo); bar.Children.Add(box.Cell(1)); bar.Children.Add(right.Cell(2));
        titleBar = new Border { Child = bar }.Colour(Border.BackgroundProperty, Theme.Header);

        badgeText = Ui.Words("", 11, Theme.Text, true); badgeText.Foreground = Brushes.White; badgeText.HorizontalAlignment = HorizontalAlignment.Center; badgeText.VerticalAlignment = VerticalAlignment.Center;
        badge = new Border { MinWidth = 17, Height = 17, CornerRadius = new CornerRadius(8.5), Padding = new Thickness(4, 0, 4, 1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(30, 2, 0, 0), Child = badgeText }.Colour(Border.BackgroundProperty, Theme.Alert);
        places = [Nav("Apps", Squares(), Place.Apps), Nav("Updates", Ui.Line("updates", 2.4), Place.Updates), Nav("Settings", SettingsArt(), Place.Settings)];
        ((Grid)places[1].Content).Children.Add(badge);
        var side = new DockPanel { LastChildFill = false }; DockPanel.SetDock(places[2], Dock.Bottom); side.Children.Add(places[2].At(0, 0, 0, 20)); foreach (var p in new[] { places[0], places[1] }) { DockPanel.SetDock(p, Dock.Top); side.Children.Add(p.At(0, 20, 0, -10)); }
        var rail = new Border { Child = side }.Colour(Border.BackgroundProperty, Theme.Bar);

        messageText = Ui.Words("", 15, Theme.Background, wrap: true); AutomationProperties.SetLiveSetting(messageText, AutomationLiveSetting.Assertive);
        message = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 14, 20, 14), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24), Visibility = Visibility.Collapsed, Child = messageText }.Colour(Border.BackgroundProperty, Theme.Text);
        messageTime.Tick += (_, _) => { messageTime.Stop(); message.Visibility = Visibility.Collapsed; };

        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(72) }); frame.RowDefinitions.Add(new RowDefinition()); frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) }); frame.ColumnDefinitions.Add(new ColumnDefinition());
        frame.Children.Add(titleBar.Cell(0, 0, 2)); frame.Children.Add(rail.Cell(0, 1)); frame.Children.Add(page.Cell(1, 1)); frame.Children.Add(message.Cell(1, 1));
        top.Children.Add(frame); Content = top; places[0].IsChecked = true;

        StateChanged += (_, _) =>
        {
            var big = WindowState == WindowState.Maximized; top.Margin = big ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : default; // Windows pushes a maximised window past the edges
            maximise.Content = Ui.Line(big ? "restore" : "max", 1.2); maximise.Named(big ? "Restore" : "Maximise");
        };
        PreviewKeyDown += Keys; Activated += (_, _) => { if (store.Apps != null && !store.Loading) store.ReadInstalled(); };
        store.Changed += Arrive; store.Changed += Draw; account.Changed += Draw; store.Progress += Tick; store.Said += Say; Theme.Changed += Draw;
        Closed += (_, _) => { store.Changed -= Arrive; store.Changed -= Draw; account.Changed -= Draw; store.Progress -= Tick; store.Said -= Say; Theme.Changed -= Draw; messageTime.Stop(); aiPage?.Dispose(); Ui.Forget(); };
        Draw();
#if TEST
        Hooks.Hide(this);
#endif
    }

    RadioButton Nav(string name, UIElement art, Place to)
    {
        var g = new Grid { Width = 88 }; var picture = new Grid { Height = 32, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) }; picture.Children.Add(art);
        var label = new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) }; g.Children.Add(picture); g.Children.Add(label);
        var b = new RadioButton { Content = g, GroupName = "places" }.Named(name); b.SetResourceReference(StyleProperty, "Nav"); b.Click += (_, _) => Go(to); return b;
    }
    static UIElement Squares()
    {
        var g = new Tiles(8, 2) { Width = 18, Height = 18 };
        for (var i = 0; i < 4; i++) { var r = new System.Windows.Shapes.Rectangle { Height = 8, RadiusX = 2, RadiusY = 2 }; r.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = System.Windows.Data.RelativeSource.Self }); g.Children.Add(r); }
        return g;
    }
    static UIElement SettingsArt()
    {
        var c = new Canvas { Width = 18, Height = 17 };
        foreach (var (y, x) in new[] { (4, 8), (13, 2) })
        {
            var l = Ui.Line("settings", 2.4); if (y == 4) c.Children.Add(l);
            var k = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8 }; k.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding { Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty), RelativeSource = System.Windows.Data.RelativeSource.Self }); Canvas.SetLeft(k, x); Canvas.SetTop(k, y - 4); c.Children.Add(k);
        }
        return c;
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var alt = Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.System && e.SystemKey == Key.Left;
        if (e.Key == Key.Escape && top.Children.Count > 1) { Dismiss(); e.Handled = true; }
        else if (top.Children.Count > 1) { }
        else if (e.Key == Key.Escape && search.Text != "") { search.Text = ""; e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && openApp != null) { Back(); e.Handled = true; }
        else if ((e.Key == Key.Escape || alt) && aiPage != null) { Go(Place.Settings); e.Handled = true; }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.F5) { _ = store.Refresh(); e.Handled = true; }
    }

    internal void Go(Place to) { place = to; openApp = wanted = null; CloseAi(); homeScroll = 0; places[(int)to].IsChecked = true; if (search.Text != "") search.Text = ""; Draw(true); }
    internal void OpenApp(StoreApp a) { wanted = null; homeScroll = scroll?.VerticalOffset ?? 0; openApp = (a.IsPhone ? "phone " : "pc ") + a.Id; Draw(true); }
    /// <summary>For another program: the page of this app. When the list is not here yet, or older than the app, the page opens as soon as the list comes. An app that the store doesn't have shows the store.</summary>
    internal void GoApp(string id) { Dismiss(); Go(Place.Apps); wanted = id; _ = store.Refresh(); Arrive(); }
    void Arrive()
    {
        if (wanted == null) return; var a = store.Apps?.Find(x => x.Id == wanted) ?? store.PhoneApps.Find(x => x.Id == wanted);
        if (a != null) OpenApp(a); else if (!store.Loading && !store.Offline) wanted = null;
    }
    void Back() { openApp = null; Draw(true); scroll?.ScrollToVerticalOffset(homeScroll); }

    StoreApp? Current() => openApp == null ? null : (openApp[1] == 'h' ? store.PhoneApps : store.Apps ?? []).Find(a => openApp.EndsWith(" " + a.Id, StringComparison.Ordinal));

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
        var offset = fresh ? 0 : scroll?.VerticalOffset ?? 0; var focused = page.IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject f ? AutomationProperties.GetName(f) : null;
        live.Clear(); Notice(); var a = Current(); if (a == null) openApp = null;
        var n = store.Updates.Count; badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; badgeText.Text = n > 99 ? "99" : n.ToString(); places[1].Named(n > 0 ? $"Updates, {n} ready" : "Updates");
        titleBar.Resources.Clear(); if (a != null) Theme.Own(titleBar.Resources, Theme.ColorOf(a));
        DrawWho(); if (place == Place.Account && !account.SignedIn) { place = Place.Apps; places[0].IsChecked = true; }
        if (place != Place.Settings) CloseAi(); if (aiPage != null && !fresh) { aiPage.Update(); return; } // changed where it is, never drawn again
        UIElement body = aiPage != null ? aiPage : place == Place.Account ? AccountPage() : place == Place.Settings ? SettingsPage() : store.Offline && !store.Loading && store.Apps == null || store.Offline && !store.Loading && place == Place.Apps && openApp == null ? OfflinePage() : store.Apps == null ? WaitingPage() : a != null ? AppPage(a) : place == Place.Updates ? UpdatesPage() : AppsPage();
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body, Focusable = false }; scroll.SetResourceReference(StyleProperty, "Over"); page.Content = scroll;
        if (offset > 0) { scroll.UpdateLayout(); scroll.ScrollToVerticalOffset(offset); }
#if TEST
        Hooks.Page = openApp ?? (store.Apps == null ? "no list" : place.ToString());
#endif
        if (!string.IsNullOrEmpty(focused)) Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => Find(page, focused!)?.Focus()));
    }
    static Control? Find(DependencyObject o, string name)
    {
        if (o is Control { Focusable: true } c && AutomationProperties.GetName(c) == name) return c;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Find(VisualTreeHelper.GetChild(o, i), name) is { } found) return found;
        return null;
    }
    void Tick(string id) { if (live.TryGetValue(id, out var l)) foreach (var u in l) u(); }
    void Live(StoreApp a, Action update) { if (!live.TryGetValue(a.Id, out var l)) live[a.Id] = l = []; l.Add(update); update(); }

    internal void Say(string text)
    {
        messageText.Text = text; message.Visibility = Visibility.Visible; messageTime.Stop(); messageTime.Start();
        (UIElementAutomationPeer.FromElement(messageText) ?? UIElementAutomationPeer.CreatePeerForElement(messageText))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Lays a card over everything until it is answered. Escape closes it.</summary>
    void Ask(UIElement card, Button first)
    {
        var box = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(28), Child = card, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Colour(Border.BackgroundProperty, Theme.Card);
        Over(box, new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)), first);
    }
    /// <summary>Something on top of the window. A click beside it closes it.</summary>
    void Over(UIElement card, Brush behind, Button? first, bool rest = true)
    {
        Dismiss(); before = Keyboard.FocusedElement; var shade = new Border { Background = behind }; shade.MouseLeftButtonDown += (_, _) => Dismiss();
        var over = new Grid(); over.Children.Add(shade); over.Children.Add(card); KeyboardNavigation.SetTabNavigation(over, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetControlTabNavigation(over, KeyboardNavigationMode.Cycle);
        WindowChrome.SetIsHitTestVisibleInChrome(over, true); if (rest) frame.IsEnabled = false; top.Children.Add(over); Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => first?.Focus()));
    }
    Action? dismissed;
    internal void Dismiss() { if (top.Children.Count < 2) return; var d = dismissed; dismissed = null; d?.Invoke(); top.Children.RemoveAt(1); frame.IsEnabled = true; before?.Focus(); before = null; }
}
