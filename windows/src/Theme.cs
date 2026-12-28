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
        Accent = "Accent", OnAccent = "OnAccent", Tonal = "Tonal", OnTonal = "OnTonal", Bar = "Bar", Selected = "Selected", Alert = "Alert", Danger = "Danger", RelayBack = "RelayBack", Edge = "Edge", PickEdge = "PickEdge";
    static readonly string[] names = [Background, Header, Card, Text, Muted, Line, Accent, OnAccent, Tonal, OnTonal, Bar, Selected, Alert, Danger, RelayBack, Edge, PickEdge];
    static readonly string[] light = ["#F9FBFD", "#E9EEF5", "#FFFFFF", "#1B1B1B", "#5D5D5D", "#E1E5EA", "#0F6CBD", "#FFFFFF", "#D6E7F8", "#1B1B1B", "#F9FBFD", "#E3EAF3", "#0F6CBD", "#C42B1C", "#D9D3E8", "#D5DBE4", "#9CC5EC"];
    static readonly string[] dark = ["#232323", "#1A1A1A", "#2E2E2E", "#FFFFFF", "#ABABAB", "#3A3A3A", "#60CDFF", "#00293D", "#28404F", "#FFFFFF", "#232323", "#333333", "#60CDFF", "#FF99A4", "#38334A", "#444444", "#3F6C86"];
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
    const string Ring = "<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='8' BorderBrush='{DynamicResource Text}' IsHitTestVisible='False'/>";
    const string Press = "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='.88'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.72'/></Trigger>";

    static string Pill(string key, string fill, string text, string line, string weight = "SemiBold") => $@"
<Style x:Key='{key}' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource {text}}}'/><Setter Property='FontWeight' Value='{weight}'/><Setter Property='FontSize' Value='14'/>
<Setter Property='MinHeight' Value='34'/><Setter Property='MinWidth' Value='80'/><Setter Property='Padding' Value='22,0'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid>{Ring}
<Border x:Name='b' CornerRadius='5' Background='{fill}' BorderBrush='{{DynamicResource Edge}}' BorderThickness='{line}'>
<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Border></Grid>
<ControlTemplate.Triggers>{Press}{Focus}<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='.5'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

    public static readonly string Xaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:l='clr-namespace:MyApps;assembly=MyApps'>"
      + Pill("Strong", "{DynamicResource Accent}", "OnAccent", "0") + Pill("Soft", "{DynamicResource Card}", "Text", "1", "Normal") + Pill("Outline", "{DynamicResource Card}", "Text", "1", "Normal") + Pill("Bare", "Transparent", "Text", "0", "Normal") + Pill("Red", "{DynamicResource Card}", "Danger", "1", "Normal") + $@"
<Style x:Key='Plain' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Accent}}'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-4' CornerRadius='8' BorderBrush='{{DynamicResource Text}}'/>
<ContentPresenter x:Name='b' HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Pick' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='Height' Value='36'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='8' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/>
<Border x:Name='b' CornerRadius='5' BorderBrush='{{DynamicResource Edge}}' BorderThickness='1'/><ContentPresenter VerticalAlignment='Center' Margin='18,0'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Background}}'/></Trigger><Trigger Property='Tag' Value='open'><Setter TargetName='b' Property='BorderBrush' Value='{{DynamicResource Accent}}'/><Setter TargetName='b' Property='BorderThickness' Value='2'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Option' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource OnTonal}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border x:Name='b' CornerRadius='5' Background='Transparent'/><ContentPresenter VerticalAlignment='Center' Margin='14,0'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='5' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Background}}'/></Trigger><Trigger Property='Tag' Value='chosen'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Row' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-10,4' CornerRadius='10' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Tab' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='FontSize' Value='13.5'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Height='32'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='19' BorderBrush='{{DynamicResource Text}}'/>
<Border x:Name='u' CornerRadius='16' BorderThickness='1' BorderBrush='{{DynamicResource Edge}}' Background='{{DynamicResource Card}}'/><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center' Margin='16,0,16,1'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='u' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter Property='Foreground' Value='{{DynamicResource OnAccent}}'/><Setter TargetName='u' Property='Background' Value='{{DynamicResource Accent}}'/><Setter TargetName='u' Property='BorderBrush' Value='{{DynamicResource Accent}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Nav' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Height' Value='34'/><Setter Property='Margin' Value='8,2'/><Setter Property='FontSize' Value='14'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent'><Border x:Name='s' CornerRadius='5'/><Border x:Name='m' Width='3' Height='16' CornerRadius='1.5' HorizontalAlignment='Left' VerticalAlignment='Center'/>
<Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='5' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center' Margin='18,0,12,1'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/><Setter TargetName='m' Property='Background' Value='{{DynamicResource Accent}}'/>
<Setter Property='FontWeight' Value='SemiBold'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='App' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' CornerRadius='6' BorderThickness='1'/><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' Margin='{{TemplateBinding Padding}}'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='6' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.6'/></Trigger><Trigger Property='Tag' Value='on'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/><Setter TargetName='b' Property='BorderBrush' Value='{{DynamicResource PickEdge}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Dots' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='Width' Value='30'/><Setter Property='Height' Value='30'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' CornerRadius='5'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='5' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Line}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/></Trigger><Trigger Property='Tag' Value='on'><Setter TargetName='b' Property='Background' Value='{{DynamicResource PickEdge}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Menu' TargetType='ContextMenu'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='HasDropShadow' Value='False'/><Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI'/><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='Normal'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='HorizontalOffset' Value='-12'/><Setter Property='VerticalOffset' Value='-10'/><Setter Property='UseLayoutRounding' Value='True'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'><Grid><Grid Margin='12' MinWidth='196'><Border CornerRadius='8' Background='{{DynamicResource Card}}'><Border.Effect><DropShadowEffect BlurRadius='12' ShadowDepth='2' Direction='270' Opacity='.3'/></Border.Effect></Border>
<Border CornerRadius='8' Background='{{DynamicResource Card}}' BorderBrush='{{DynamicResource Edge}}' BorderThickness='1' Padding='5'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/></Border></Grid></Grid></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='MenuItem' TargetType='MenuItem'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'><Grid Height='34' Background='Transparent'><Border x:Name='b' CornerRadius='5'/><ContentPresenter ContentSource='Header' VerticalAlignment='Center' Margin='12,0,24,1'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='5' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='MenuRule' TargetType='Separator'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Margin='7,5' Background='{{DynamicResource Line}}'/></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Caption' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Width' Value='46'/><Setter Property='Height' Value='44'/><Setter Property='IsTabStop' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Line}}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Switch' TargetType='ToggleButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'><Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
<Border x:Name='f' Grid.ColumnSpan='3' Opacity='0' BorderThickness='2' Margin='-10,4' CornerRadius='6' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center'/><TextBlock x:Name='w' Grid.Column='1' Text='Off' FontSize='14' VerticalAlignment='Center' Margin='16,0,16,1' Foreground='{{DynamicResource Text}}'/>
<Border x:Name='t' Grid.Column='2' Width='44' Height='22' CornerRadius='11' BorderThickness='1' BorderBrush='{{DynamicResource Muted}}' Background='{{DynamicResource Card}}'><Ellipse x:Name='k' Width='13' Height='13' Margin='4,0' HorizontalAlignment='Left' Fill='{{DynamicResource Muted}}'/></Border></Grid>
<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='w' Property='Text' Value='On'/><Setter TargetName='t' Property='Background' Value='{{DynamicResource Accent}}'/><Setter TargetName='t' Property='BorderBrush' Value='{{DynamicResource Accent}}'/><Setter TargetName='k' Property='Fill' Value='{{DynamicResource OnAccent}}'/><Setter TargetName='k' Property='HorizontalAlignment' Value='Right'/></Trigger><Trigger Property='Tag' Value='bare'><Setter TargetName='w' Property='Visibility' Value='Collapsed'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Ring' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'>
<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='8' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/><ContentPresenter x:Name='b' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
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
