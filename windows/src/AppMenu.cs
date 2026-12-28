using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyApps;

/// <summary>One line of the menu of an app. Name is what assistive tools say, with the app in it.</summary>
sealed class Choice(string text, string name, Action act, bool red = false, bool apart = false) { public readonly string Text = text, Name = name; public readonly Action Act = act; public readonly bool Red = red, Apart = apart; }

/// <summary>The menu of an app: a right click, the Menu key or Shift+F10. Windows' own menu in the colours of the app, so it opens, closes and stays on the screen as people know it.</summary>
static class AppMenu
{
    /// <summary>What can be done is asked for when it opens, because it changes.</summary>
    public static void On(Button b, string app, Func<List<Choice>> choices)
    {
        var m = new ContextMenu().Named(app); m.SetResourceReference(FrameworkElement.StyleProperty, "Menu"); b.ContextMenu = m; m.PreviewKeyDown += (_, e) => { if (e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.Tab) Keys.SetMoving(m, true); }; m.PreviewMouseDown += (_, _) => Keys.SetMoving(m, false); // other keys, such as those for a picture of the screen, choose nothing
        b.ContextMenuOpening += (_, e) =>
        {
            m.Items.Clear(); foreach (var c in choices())
            {
                if (c.Apart) { var line = new Separator(); line.SetResourceReference(FrameworkElement.StyleProperty, "MenuRule"); m.Items.Add(line); }
                var i = new MenuItem { Header = c.Text }.Named(c.Name); i.SetResourceReference(FrameworkElement.StyleProperty, "MenuItem"); if (c.Red) i.Colour(Control.ForegroundProperty, Theme.Danger); i.Click += (_, _) => c.Act(); m.Items.Add(i);
            }
            var keys = e.CursorLeft < 0; m.Placement = keys ? PlacementMode.Bottom : PlacementMode.MousePoint; Keys.SetMoving(m, keys);
#if TEST
            if (!Hooks.OnScreen) m.Opacity = 0; // Windows keeps a menu on the screen, also the one of a window that is far away
#endif
            if (keys) { e.Handled = true; m.PlacementTarget = b; m.IsOpen = true; } // Windows would put it over the app
        };
    }

    /// <summary>The name becomes a field in its place, as in File Explorer: Enter or a click elsewhere keeps it, Esc does not. Left empty, the app has its own name again.</summary>
    public static void Rename(Button b, Launcher apps, Entry e) => b.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => // when the menu gave the keyboard back
    {
        static TextBlock? Find(DependencyObject o, string text) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is TextBlock t && t.Text == text) return t; if (Find(c, text) is { } f) return f; } return null; }
        if (Find(b, e.Name) is not { Parent: Panel p } name) return; var at = p.Children.IndexOf(name); var done = false;
        var field = new TextBox { Text = e.Name, MaxLength = 60, FontSize = name.FontSize, FontFamily = name.FontFamily, FontWeight = name.FontWeight, Margin = name.Margin, VerticalAlignment = name.VerticalAlignment, TextAlignment = name.HorizontalAlignment == HorizontalAlignment.Center ? TextAlignment.Center : TextAlignment.Left, BorderThickness = default, Padding = default, FocusVisualStyle = null }.Named($"New name for {e.Name}");
        field.Colour(Control.BackgroundProperty, Theme.Popup).Colour(Control.ForegroundProperty, Theme.Text).Colour(TextBoxBase.CaretBrushProperty, Theme.Text); Grid.SetColumn(field, Grid.GetColumn(name));
        void End(bool keep) { if (done) return; done = true; var had = field.IsKeyboardFocused; p.Children.Remove(field); p.Children.Insert(at, name); if (had) b.Focus(); if (keep) apps.Rename(e, field.Text); }
        field.PreviewKeyDown += (_, k) => { if (k.Key is not (Key.Enter or Key.Escape)) return; k.Handled = true; End(k.Key == Key.Enter); }; field.LostKeyboardFocus += (_, _) => End(true);
        p.Children.Remove(name); p.Children.Insert(at, field); field.UpdateLayout(); field.Focus(); field.SelectAll();
    }));

    /// <summary>The same choices for the window and for the menu on the taskbar; what only one of them has is null in the other.</summary>
    public static List<Choice> Of(Store store, Launcher apps, Entry e, Action open, Action<StoreApp> update, Action<StoreApp> ask, Action remove, Action hide, Action rename, Action? forget = null, Action? details = null, string list = "Often used")
    {
        var l = new List<Choice> { new("Open", $"Open {e.Name}", open) }; var a = e.Own; var free = a == null || store.WorkOf(a) == null;
        if (a != null && free && store.StatusOf(a) == Status.UpdateReady) l.Add(new("Update", $"Update {e.Name}", () => update(a)));
        if (a == null || !store.Settings.MenuMine) { var on = apps.IsPinned(e); l.Add(new(on ? "Remove from Pinned" : "Add to Pinned", on ? $"Remove {e.Name} from Pinned" : $"Add {e.Name} to Pinned", () => apps.Pin(e, !on))); } // the menu has their own apps anyway
        if (forget != null) l.Add(new("Remove from " + list, $"Remove {e.Name} from {list}", forget));
        l.Add(new("Rename", $"Rename {e.Name}", rename));
        l.Add(new("Hide", $"Hide {e.Name}", hide));
        if (a is { IsPackage: false }) { if (free && store.InstalledOf(a) != null) l.Add(new("Uninstall", $"Uninstall {e.Name}", () => ask(a), red: true)); }
        else if (free && e.Here is { Listed: true }) l.Add(new("Uninstall", $"Uninstall {e.Name}", remove, red: true));
        if (details != null) l.Add(new("Details", $"Details of {e.Name}", details, apart: true)); return l;
    }
}
