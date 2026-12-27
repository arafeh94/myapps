using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyApps;

/// <summary>The small message that an update is ready. It never takes the keyboard, and leaves by itself.</summary>
sealed class Toast : Window
{
    public Toast(StoreApp a, Action update)
    {
        Title = $"{a.Name} {a.Latest.Name} is ready"; SizeToContent = SizeToContent.Height; Width = 420; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowActivated = false; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var texts = Ui.Stack(Ui.Words(Title, 16, bold: true), Ui.Words(a.Latest.Notes, 14, Theme.Muted, wrap: true).At(0, 2)).At(16); texts.VerticalAlignment = VerticalAlignment.Center; ((TextBlock)texts.Children[1]).MaxHeight = 60;
        var yes = Ui.Button("Update", "Strong", () => { Close(); update(); }, "Update", 44); var later = Ui.Button("Later", "Outline", Close, "Later", 44);
        var buttons = new Grid(); buttons.ColumnDefinitions.Add(new ColumnDefinition()); buttons.ColumnDefinitions.Add(new ColumnDefinition()); buttons.Children.Add(yes.At(0, 0, 6).Cell(0)); buttons.Children.Add(later.At(6).Cell(1));
        Content = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(20), BorderThickness = new Thickness(1), Child = Ui.Stack(Ui.Columns("auto *", Ui.Icon(a, 56), texts), buttons.At(0, 26)) }.Colour(Border.BackgroundProperty, Theme.Card).Colour(Border.BorderBrushProperty, Theme.Line);
        var time = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) }; time.Tick += (_, _) => { if (!IsMouseOver) Close(); }; time.Start(); Closed += (_, _) => time.Stop();
#if TEST
        Hooks.Hide(this);
#else
        SizeChanged += (_, _) => { var area = SystemParameters.WorkArea; Left = area.Right - ActualWidth - 16; Top = area.Bottom - ActualHeight - 16; };
#endif
    }
}
