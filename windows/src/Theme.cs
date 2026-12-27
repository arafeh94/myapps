using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MyApps;

/// <summary>Every colour in the app comes from here. Values are those of Designs/my-apps/My Apps.figcraft.</summary>
static class Theme
{
    public const string Background = "Background", Header = "Header", Card = "Card", Text = "Text", Muted = "Muted", Line = "Line",
        Accent = "Accent", OnAccent = "OnAccent", Tonal = "Tonal", OnTonal = "OnTonal", Bar = "Bar", Selected = "Selected", Alert = "Alert", Danger = "Danger", RelayBack = "RelayBack";
    static readonly string[] names = [Background, Header, Card, Text, Muted, Line, Accent, OnAccent, Tonal, OnTonal, Bar, Selected, Alert, Danger, RelayBack];
    static readonly string[] light = ["#D9E6DF", "#BCD6C9", "#EEF5F1", "#17211C", "#47534D", "#C3D3CA", "#00654A", "#FFFFFF", "#BFDDCF", "#00452F", "#C9DBD1", "#D9E6DF", "#C5221F", "#B3261E", "#D9D3E8"];
    static readonly string[] dark = ["#131415", "#131415", "#232627", "#E8EAED", "#A5AAB0", "#303336", "#5BD0A5", "#00301F", "#204438", "#B5EED8", "#1B1E1E", "#232627", "#C5221F", "#F2B8B5", "#38334A"];
    static Application app = null!;
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static void Start(Application a)
    {
        app = a; Keys.Watch(); a.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Styles.Xaml)); Use(Wanted());
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.General) a.Dispatcher.BeginInvoke(new Action(() => { var d = Wanted(); if (d != IsDark) Use(d); })); };
    }

    static bool Wanted()
    {
#if TEST
        if (Environment.GetEnvironmentVariable("MYAPPS_TEST_DARK") is { } v) return v == "1";
#endif
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is 0;
    }

    public static void Use(bool isDark) { IsDark = isDark; Fill(app.Resources, isDark ? dark : light); Changed?.Invoke(); }
    static void Fill(ResourceDictionary r, IReadOnlyList<string> values) { for (var i = 0; i < names.Length; i++) r[names[i]] = Solid((Color)ColorConverter.ConvertFromString(values[i])); }
    static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static Color ColorOf(StoreApp a)
    {
        try { return (Color)ColorConverter.ConvertFromString(a.Color); } catch (FormatException) { return Color.FromRgb(0x2B, 0x2F, 0x47); }
    }

    /// <summary>The top of an app's page: the app's own dark colour, with light text on it in both themes.</summary>
    public static void Own(ResourceDictionary r, Color c)
    {
        Color Lighter(double t) => Color.FromRgb((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
        Fill(r, dark); r[Background] = r[Header] = Solid(c); r[Card] = Solid(Lighter(.1)); r[Text] = Solid(Colors.White); r[Muted] = Solid(Color.FromRgb(0xCD, 0xD1, 0xDE)); r[Line] = Solid(Lighter(.2));
    }
}

static class Styles
{
    const string Focus = "<MultiTrigger><MultiTrigger.Conditions><Condition Property='IsKeyboardFocused' Value='True'/><Condition Property='l:Keys.Moving' Value='True'/></MultiTrigger.Conditions><Setter TargetName='f' Property='Opacity' Value='1'/></MultiTrigger>";
    const string Ring = "<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='23' BorderBrush='{DynamicResource Text}' IsHitTestVisible='False'/>";
    const string Press = "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='.88'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.72'/></Trigger>";

    static string Pill(string key, string fill, string text, string line) => $@"
<Style x:Key='{key}' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource {text}}}'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='FontSize' Value='14'/>
<Setter Property='MinHeight' Value='40'/><Setter Property='MinWidth' Value='88'/><Setter Property='Padding' Value='22,0'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid>{Ring}
<Border x:Name='b' CornerRadius='{{Binding ActualHeight, RelativeSource={{RelativeSource Self}}, Converter={{x:Static l:Half.Radius}}}}' Background='{fill}' BorderBrush='{{DynamicResource Muted}}' BorderThickness='{line}'>
<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Border></Grid>
<ControlTemplate.Triggers>{Press}{Focus}<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='.5'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

    public static readonly string Xaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:l='clr-namespace:MyApps;assembly=MyApps'>"
      + Pill("Strong", "{DynamicResource Accent}", "OnAccent", "0") + Pill("Soft", "{DynamicResource Tonal}", "OnTonal", "0") + Pill("Outline", "Transparent", "Accent", "1") + $@"
<Style x:Key='Plain' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Accent}}'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-4' CornerRadius='8' BorderBrush='{{DynamicResource Text}}'/>
<ContentPresenter x:Name='b' HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Pick' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='Height' Value='40'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='23' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/>
<Border x:Name='b' CornerRadius='20' BorderBrush='{{DynamicResource Muted}}' BorderThickness='1'/><ContentPresenter VerticalAlignment='Center' Margin='18,0'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Background}}'/></Trigger><Trigger Property='Tag' Value='open'><Setter TargetName='b' Property='BorderBrush' Value='{{DynamicResource Accent}}'/><Setter TargetName='b' Property='BorderThickness' Value='2'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Option' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource OnTonal}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border x:Name='b' CornerRadius='11' Background='Transparent'/><ContentPresenter VerticalAlignment='Center' Margin='14,0'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='11' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Background}}'/></Trigger><Trigger Property='Tag' Value='chosen'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Row' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-10,4' CornerRadius='10' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Tab' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='FontSize' Value='15'/><Setter Property='FontWeight' Value='SemiBold'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent' Height='40'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-6,2,-6,6' CornerRadius='8' BorderBrush='{{DynamicResource Text}}'/>
<ContentPresenter VerticalAlignment='Center'/><Border x:Name='u' Height='3' CornerRadius='1.5' VerticalAlignment='Bottom' Margin='-2,0' Background='Transparent'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter Property='Foreground' Value='{{DynamicResource Accent}}'/><Setter TargetName='u' Property='Background' Value='{{DynamicResource Accent}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Nav' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='Width' Value='88'/><Setter Property='Height' Value='66'/><Setter Property='FontSize' Value='12'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent'><Border x:Name='s' Width='76' Margin='0,2,0,0' CornerRadius='12'/><Border x:Name='m' Width='3' Height='20' CornerRadius='1.5' HorizontalAlignment='Left' VerticalAlignment='Top' Margin='6,24,0,0'/>
<Border x:Name='f' Opacity='0' Width='76' Margin='0,2,0,0' BorderThickness='2' CornerRadius='12' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter HorizontalAlignment='Center'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/><Setter TargetName='m' Property='Background' Value='{{DynamicResource Accent}}'/>
<Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Caption' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Width' Value='46'/><Setter Property='Height' Value='40'/><Setter Property='IsTabStop' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='Transparent' CornerRadius='8'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Line}}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Switch' TargetType='ToggleButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'><Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
<Border x:Name='f' Grid.ColumnSpan='2' Opacity='0' BorderThickness='2' Margin='-10,4' CornerRadius='10' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center'/>
<Border x:Name='t' Grid.Column='1' Width='52' Height='28' CornerRadius='14' Background='{{DynamicResource Line}}'><Ellipse x:Name='k' Width='20' Height='20' Margin='4' HorizontalAlignment='Left' Fill='{{DynamicResource Muted}}'/></Border></Grid>
<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='t' Property='Background' Value='{{DynamicResource Accent}}'/><Setter TargetName='k' Property='Fill' Value='{{DynamicResource OnAccent}}'/><Setter TargetName='k' Property='HorizontalAlignment' Value='Right'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Ring' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'>
<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='23' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/><ContentPresenter x:Name='b' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Progress' TargetType='ProgressBar'><Setter Property='Height' Value='6'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ProgressBar'><Grid><Border x:Name='PART_Track' CornerRadius='3' Background='{{DynamicResource Line}}'/>
<Border x:Name='PART_Indicator' CornerRadius='3' HorizontalAlignment='Left' Background='{{DynamicResource Accent}}'/></Grid></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Endless' TargetType='ProgressBar'><Setter Property='Height' Value='5'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ProgressBar'><Grid ClipToBounds='True'><Border CornerRadius='2.5' Background='{{DynamicResource Line}}'/>
<Border x:Name='m' Width='64' CornerRadius='2.5' HorizontalAlignment='Left' Background='{{DynamicResource Accent}}'><Border.RenderTransform><TranslateTransform/></Border.RenderTransform></Border></Grid>
<ControlTemplate.Triggers><EventTrigger RoutedEvent='FrameworkElement.Loaded'><BeginStoryboard><Storyboard RepeatBehavior='Forever'><DoubleAnimation Storyboard.TargetName='m' Storyboard.TargetProperty='(UIElement.RenderTransform).(TranslateTransform.X)' From='-64' To='160' Duration='0:0:1.4'/></Storyboard></BeginStoryboard></EventTrigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Google' TargetType='Button'><Setter Property='Foreground' Value='#1F1F1F'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-4' CornerRadius='30' BorderBrush='{{DynamicResource Text}}'/>
<Border x:Name='b' CornerRadius='26' Background='White' BorderBrush='#747775' BorderThickness='1'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Thumb' TargetType='Thumb'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Border CornerRadius='3' Margin='3' Opacity='.45' Background='{{DynamicResource Muted}}'/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Page' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Over' TargetType='ScrollViewer'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollViewer'><Grid><ScrollContentPresenter CanContentScroll='{{TemplateBinding CanContentScroll}}'/>
<ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Maximum='{{TemplateBinding ScrollableHeight}}' ViewportSize='{{TemplateBinding ViewportHeight}}' Value='{{Binding VerticalOffset, Mode=OneWay, RelativeSource={{RelativeSource TemplatedParent}}}}' Visibility='{{TemplateBinding ComputedVerticalScrollBarVisibility}}'/></Grid></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='ScrollBar'><Setter Property='Width' Value='12'/><Setter Property='MinWidth' Value='12'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track' IsDirectionReversed='True'>
<Track.DecreaseRepeatButton><RepeatButton Style='{{StaticResource Page}}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton><Track.IncreaseRepeatButton><RepeatButton Style='{{StaticResource Page}}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
<Track.Thumb><Thumb Style='{{StaticResource Thumb}}'/></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter>
<Style.Triggers><Trigger Property='Orientation' Value='Horizontal'><Setter Property='Width' Value='Auto'/><Setter Property='Height' Value='12'/><Setter Property='MinHeight' Value='12'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track'>
<Track.DecreaseRepeatButton><RepeatButton Style='{{StaticResource Page}}' Command='ScrollBar.PageLeftCommand'/></Track.DecreaseRepeatButton><Track.IncreaseRepeatButton><RepeatButton Style='{{StaticResource Page}}' Command='ScrollBar.PageRightCommand'/></Track.IncreaseRepeatButton>
<Track.Thumb><Thumb Style='{{StaticResource Thumb}}'/></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers></Style>
</ResourceDictionary>";
}

/// <summary>Round ends for a button of any height.</summary>
/// <summary>The outline around the chosen button is only for people who move with the keyboard, never after a click.</summary>
public static class Keys
{
    public static readonly DependencyProperty MovingProperty = DependencyProperty.RegisterAttached("Moving", typeof(bool), typeof(Keys), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetMoving(DependencyObject o) => (bool)o.GetValue(MovingProperty);
    public static void SetMoving(DependencyObject o, bool v) => o.SetValue(MovingProperty, v);
    internal static void Watch()
    {
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler((w, e) => { if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down) SetMoving((Window)w, true); }), true);
        EventManager.RegisterClassHandler(typeof(Window), Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((w, _) => SetMoving((Window)w, false)), true);
    }
}

public sealed class Half : System.Windows.Data.IValueConverter
{
    public static readonly Half Radius = new();
    public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => new CornerRadius((double)v / 2);
    public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}
