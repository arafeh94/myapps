using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// Every colour in the app comes from here. They are made from the wallpaper, as in Designs/my-apps/My Apps.figcraft, page "Glass, moving":
/// white text on dark glass in the colour of the wallpaper, and its brightest colour as the accent.
/// </summary>
static class Theme
{
    public const string Background = "Background", Window = "Window", Menu = "MenuGlass", Side = "Side", Foot = "Foot", Card = "Card", Popup = "Popup", Soft = "SoftFill", Field = "Field", Text = "Text", Muted = "Muted", Line = "Line",
        Accent = "Accent", OnAccent = "OnAccent", Tonal = "Tonal", OnTonal = "OnTonal", Selected = "Selected", Alert = "Alert", Danger = "Danger", RelayBack = "RelayBack", Edge = "Edge", PickEdge = "PickEdge", Raised = "Raised", Note = "Note", OnNote = "OnNote", NoteLink = "NoteLink", Off = "OffFill";
    static Application app = null!; static Look? look;
    /// <summary>One can see through the windows.</summary>
    public static bool Clear { get; private set; }
    /// <summary>The line around a window, as Windows wants it.</summary>
    public static int EdgeOfWindow { get; private set; }
    public static event Action? Changed;
    public static Color Of(string name) => ((SolidColorBrush)app.Resources[name]).Color;

    public static void Start(Application a)
    {
        app = a; Keys.Watch(); a.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Styles.Xaml)); Use(Look.Read(), Glass.Wanted());
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Desktop or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle) Again(e.Category == UserPreferenceCategory.Desktop); };
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.StatusChange) Again(false); };
    }
    /// <summary>Something of Windows changed. The wallpaper is read away from the window's thread.</summary>
    static async void Again(bool wall)
    {
        try { var l = wall || look == null ? await System.Threading.Tasks.Task.Run(Look.Read) : look; _ = app.Dispatcher.BeginInvoke(new Action(() => { var clear = Glass.Wanted(); if (l != look || clear != Clear || SystemParameters.HighContrast != plain) Use(l, clear); })); } catch (Exception e) { Log.Write(e); }
    }
    static bool plain;

    public static void Use(Look l, bool clear)
    {
        look = l; plain = SystemParameters.HighContrast; Clear = clear && !plain; var c = plain ? Plain() : Colours(l, Clear, Glass.Behind(l)); foreach (var x in c) app.Resources[x.Key] = Solid(x.Value); var e = c[PickEdge]; EdgeOfWindow = e.R | e.G << 8 | e.B << 16; Changed?.Invoke();
    }
    /// <summary>All colours for a wallpaper. <paramref name="behind"/> is the brightest thing that can be behind the glass.</summary>
    internal static Dictionary<string, Color> Colours(Look l, bool clear, Color behind)
    {
        Color white = Colors.White, black = Colors.Black; Color C(double s, double light) => Hue.From(l.Hue, Math.Min(1, l.Strength * s), light); static Color See(Color c, double much) => Color.FromArgb((byte)Math.Round(255 * much), c.R, c.G, c.B);
        var muted = Hue.Mix(C(1, .5), white, .84); Color Dark(Color c) => Hue.Until(c, muted, black); Color window = Dark(C(1, .15)), menu = Dark(C(1.05, .21)), card = Dark(C(.8, .27)), popup = Dark(C(.85, .22)), raised = Dark(C(.75, .34)), soft = Hue.Until(C(.62, .42), white, black);
        var accent = Hue.From(l.AccentHue, .88, .78); accent = Hue.Until(accent, raised, white); var danger = Hue.Until(Color.FromRgb(0xFF, 0xA9, 0xB4), raised, white);
        return new()
        {
            [Background] = window, [Window] = See(window, clear ? Glass.Much(window, behind, muted, .66) : 1), [Menu] = See(menu, clear ? Glass.Much(menu, behind, muted, .5) : 1), [Side] = See(white, .10), [Foot] = See(white, .06), [Card] = card, [Popup] = popup, [Raised] = raised, [Soft] = soft, [Field] = See(white, .12),
            [Text] = white, [Muted] = muted, [Line] = See(white, .16), [Edge] = See(white, .34), [PickEdge] = Hue.Mix(window, white, .4), [Accent] = accent, [OnAccent] = Hue.Until(Hue.From(l.AccentHue, .4, .12), accent, black), [Alert] = accent, [Tonal] = See(white, .16), [OnTonal] = white, [Selected] = See(white, .14), [Off] = See(white, .20),
            [Danger] = danger, [RelayBack] = raised, [Note] = white, [OnNote] = Color.FromRgb(0x1B, 0x22, 0x33), [NoteLink] = Hue.Until(C(1.3, .42), white, black),
        };
    }
    /// <summary>High contrast: the colours the person chose in Windows.</summary>
    static Dictionary<string, Color> Plain()
    {
        Color back = SystemColors.WindowColor, text = SystemColors.WindowTextColor; var d = new[] { Background, Window, Menu, Side, Foot, Card, Popup, Raised, Soft, Field, Tonal, Selected, RelayBack, Note, Off }.ToDictionary(n => n, _ => back); foreach (var n in new[] { Text, Muted, OnTonal, Danger, Edge, Line, PickEdge, OnNote, NoteLink }) d[n] = text;
        d[Accent] = d[Alert] = SystemColors.HighlightColor; d[OnAccent] = SystemColors.HighlightTextColor; return d;
    }
    static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static Color ColorOf(StoreApp a)
    {
        try { return (Color)ColorConverter.ConvertFromString(a.Color); } catch (FormatException) { return Color.FromRgb(0x2B, 0x2F, 0x47); }
    }

    /// <summary>On the colour of an app's picture: dark or light ink, whichever can be read, and buttons that go with it.</summary>
    public static void Own(ResourceDictionary r, Color c)
    {
        var (h, s, _) = Hue.Of(c); Color dark = Hue.From(h, Math.Min(.45, s), .13), white = Colors.White; var light = Hue.Contrast(Colors.Black, c) >= Hue.Contrast(white, c); var ink = light ? dark : white; void Put(string n, Color x) => r[n] = Solid(x);
        Put(Text, Hue.Until(ink, c, light ? Colors.Black : white)); Put(Muted, Hue.Until(Hue.Mix(ink, c, .22), c, light ? Colors.Black : white)); Put(Accent, light ? Hue.Until(Hue.From(h, Math.Min(.62, s * .9), .36), white, Colors.Black, 6) : white); Put(OnAccent, light ? white : Hue.Until(Hue.Mix(c, Colors.Black, .3), white, Colors.Black)); Put(Danger, light ? Color.FromRgb(0xA8, 0x1E, 0x14) : Color.FromRgb(0xFF, 0xC4, 0xCB));
        var button = light ? Hue.Mix(c, white, .72) : Hue.Until(Hue.Mix(c, white, .16), white, Colors.Black, 7); Put(Soft, button); Put(Raised, button); Put(Card, button); Put(Line, Hue.Mix(c, ink, .25)); Put(Edge, Hue.Mix(c, ink, .35)); Put(Selected, Hue.Mix(c, ink, .12));
    }
}

static class Styles
{
    const string Focus = "<MultiTrigger><MultiTrigger.Conditions><Condition Property='IsKeyboardFocused' Value='True'/><Condition Property='l:Keys.Moving' Value='True'/></MultiTrigger.Conditions><Setter TargetName='f' Property='Opacity' Value='1'/></MultiTrigger>";
    const string Ring = "<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='13' BorderBrush='{DynamicResource Text}' IsHitTestVisible='False'/>";
    const string Press = "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='.88'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.72'/></Trigger>";

    static string Pill(string key, string fill, string text, string line, string weight = "SemiBold") => $@"
<Style x:Key='{key}' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource {text}}}'/><Setter Property='FontWeight' Value='{weight}'/><Setter Property='FontSize' Value='14'/>
<Setter Property='MinHeight' Value='34'/><Setter Property='MinWidth' Value='80'/><Setter Property='Padding' Value='22,0'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid>{Ring}
<Border x:Name='b' CornerRadius='10' Background='{fill}' BorderBrush='{{DynamicResource Edge}}' BorderThickness='{line}'>
<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Border></Grid>
<ControlTemplate.Triggers>{Press}{Focus}<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='.5'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

    public static readonly string Xaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:l='clr-namespace:MyApps;assembly=MyApps'>"
      + Pill("Strong", "{DynamicResource Accent}", "OnAccent", "0") + Pill("Soft", "{DynamicResource SoftFill}", "Text", "0") + Pill("Outline", "{DynamicResource Field}", "Text", "0") + Pill("Bare", "Transparent", "Text", "0", "Normal") + Pill("Red", "{DynamicResource Raised}", "Danger", "0") + $@"
<Style x:Key='Plain' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Accent}}'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-4' CornerRadius='8' BorderBrush='{{DynamicResource Text}}'/>
<ContentPresenter x:Name='b' HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' VerticalAlignment='Center' Margin='{{TemplateBinding Padding}}'/></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Pick' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Height' Value='34'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='20' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/>
<Border x:Name='b' CornerRadius='17' Background='{{DynamicResource Field}}'/><ContentPresenter VerticalAlignment='Center' Margin='18,0'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='Tag' Value='open'><Setter TargetName='b' Property='BorderBrush' Value='{{DynamicResource Accent}}'/><Setter TargetName='b' Property='BorderThickness' Value='2'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Option' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource OnTonal}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border x:Name='b' CornerRadius='5' Background='Transparent'/><ContentPresenter VerticalAlignment='Center' Margin='14,0'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='5' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='Tag' Value='chosen'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Row' TargetType='Button'><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-10,4' CornerRadius='10' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Tab' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='FontSize' Value='13.5'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Height='34'><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='19' BorderBrush='{{DynamicResource Text}}'/>
<Border x:Name='u' CornerRadius='17' Background='{{DynamicResource Field}}'/><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center' Margin='19,0,19,1'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='u' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter Property='Foreground' Value='{{DynamicResource OnAccent}}'/><Setter TargetName='u' Property='Background' Value='{{DynamicResource Accent}}'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Nav' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Width' Value='76'/><Setter Property='Height' Value='66'/><Setter Property='Margin' Value='0,0,0,10'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent'><Border x:Name='s' CornerRadius='12'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='12' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Stretch' HorizontalAlignment='Stretch'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Tonal}}'/><Setter Property='Foreground' Value='{{DynamicResource Accent}}'/>
<Setter Property='FontWeight' Value='SemiBold'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='View' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Width' Value='40'/><Setter Property='Height' Value='40'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent'><Border x:Name='s' CornerRadius='8'/><Border x:Name='m' Width='16' Height='3' CornerRadius='1.5' VerticalAlignment='Bottom'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='8' BorderBrush='{{DynamicResource Text}}'/><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='s' Property='Background' Value='{{DynamicResource Tonal}}'/><Setter TargetName='m' Property='Background' Value='{{DynamicResource Accent}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Quiet' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' Margin='6,14,8,14' CornerRadius='8'/><ContentPresenter Margin='{{TemplateBinding Padding}}' HorizontalAlignment='Right' VerticalAlignment='Center'/><Border x:Name='f' Margin='6,14,8,14' Opacity='0' BorderThickness='2' CornerRadius='8' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Wide' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border CornerRadius='8' Background='{{DynamicResource Tonal}}'/><Border x:Name='o' CornerRadius='8' Opacity='0' Background='{{DynamicResource Selected}}'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='8' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='o' Property='Opacity' Value='.5'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='App' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' CornerRadius='12' /><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' Margin='{{TemplateBinding Padding}}'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='12' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.6'/></Trigger><Trigger Property='Tag' Value='on'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/><Setter TargetName='b' Property='BorderBrush' Value='{{DynamicResource PickEdge}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Dots' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Muted}}'/><Setter Property='Width' Value='30'/><Setter Property='Height' Value='30'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' CornerRadius='15'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='15' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Tonal}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/></Trigger><Trigger Property='Tag' Value='on'><Setter TargetName='b' Property='Background' Value='{{DynamicResource PickEdge}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Menu' TargetType='ContextMenu'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='HasDropShadow' Value='False'/><Setter Property='FontFamily' Value='Segoe UI Variable Text, Segoe UI'/><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='Normal'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='HorizontalOffset' Value='-12'/><Setter Property='VerticalOffset' Value='-10'/><Setter Property='UseLayoutRounding' Value='True'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'><Grid><Grid Margin='12' MinWidth='196'><Border CornerRadius='12' Background='{{DynamicResource Popup}}'><Border.Effect><DropShadowEffect BlurRadius='12' ShadowDepth='2' Direction='270' Opacity='.3'/></Border.Effect></Border>
<Border CornerRadius='12' Background='{{DynamicResource Popup}}' BorderBrush='{{DynamicResource Edge}}' BorderThickness='1' Padding='6'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/></Border></Grid></Grid></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='MenuItem' TargetType='MenuItem'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'><Grid Height='38' Background='Transparent'><Border x:Name='b' CornerRadius='8'/><ContentPresenter ContentSource='Header' VerticalAlignment='Center' Margin='12,0,24,1'/><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='8' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{{DynamicResource Selected}}'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='MenuRule' TargetType='Separator'><Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Margin='7,5' Background='{{DynamicResource Line}}'/></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Caption' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Background' Value='{{DynamicResource Line}}'/><Setter Property='Width' Value='46'/><Setter Property='Height' Value='32'/><Setter Property='IsTabStop' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border x:Name='b' Opacity='0' Background='{{TemplateBinding Background}}'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='b' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.08'/></Storyboard></BeginStoryboard></Trigger.EnterActions><Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='b' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.08'/></Storyboard></BeginStoryboard></Trigger.ExitActions></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
<Style.Triggers><Trigger Property='IsPressed' Value='True'><Setter Property='Background' Value='{{DynamicResource Selected}}'/></Trigger></Style.Triggers></Style>
<Style x:Key='CaptionClose' TargetType='Button' BasedOn='{{StaticResource Caption}}'><Setter Property='Background' Value='#C42B1C'/><Style.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='White'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter Property='Background' Value='#D0473A'/></Trigger></Style.Triggers></Style>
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
<Style x:Key='Cover' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='HorizontalAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Stretch'/><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='19' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid><ControlTemplate.Triggers>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Off' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='{{DynamicResource Text}}'/><Setter Property='Width' Value='36'/><Setter Property='Height' Value='36'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'><Border Width='24' Height='24' CornerRadius='12' Background='{{DynamicResource OffFill}}'/><Border x:Name='o' Width='24' Height='24' CornerRadius='12' Opacity='0' Background='{{DynamicResource Selected}}'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/><Border x:Name='f' Opacity='0' BorderThickness='2' Width='30' Height='30' CornerRadius='15' BorderBrush='{{DynamicResource Text}}' IsHitTestVisible='False'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='o' Property='Opacity' Value='1'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Dot' TargetType='RadioButton'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Height' Value='26'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'><Grid Background='Transparent' MinWidth='20'><Border x:Name='f' Opacity='0' BorderThickness='2' CornerRadius='6' BorderBrush='{{DynamicResource Text}}'/><Border x:Name='b' Width='8' Height='8' CornerRadius='4' Opacity='.5' Background='{{DynamicResource Text}}'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='.8'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Width' Value='20'/><Setter TargetName='b' Property='Opacity' Value='1'/><Setter TargetName='b' Property='Margin' Value='6,0'/></Trigger>{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Round' TargetType='Button'><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='#1B2233'/><Setter Property='Width' Value='40'/><Setter Property='Height' Value='40'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid Background='Transparent'>
<Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-3' CornerRadius='23' BorderBrush='{{DynamicResource Text}}'/><Border x:Name='b' CornerRadius='20' Background='#EBFFFFFF'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Google' TargetType='Button'><Setter Property='Foreground' Value='#1F1F1F'/><Setter Property='FocusVisualStyle' Value='{{x:Null}}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Grid><Border x:Name='f' Opacity='0' BorderThickness='2' Margin='-4' CornerRadius='30' BorderBrush='{{DynamicResource Text}}'/>
<Border x:Name='b' CornerRadius='26' Background='White' BorderBrush='#747775' BorderThickness='1'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></Grid><ControlTemplate.Triggers>{Press}{Focus}</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Thumb' TargetType='Thumb'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Border CornerRadius='3' Margin='3' Opacity='.45' Background='{{DynamicResource Muted}}'/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Page' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Over' TargetType='ScrollViewer'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollViewer'><Grid><ScrollContentPresenter CanContentScroll='{{TemplateBinding CanContentScroll}}'/>
<ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Margin='0,4,3,10' Maximum='{{TemplateBinding ScrollableHeight}}' ViewportSize='{{TemplateBinding ViewportHeight}}' Value='{{Binding VerticalOffset, Mode=OneWay, RelativeSource={{RelativeSource TemplatedParent}}}}' Visibility='{{TemplateBinding ComputedVerticalScrollBarVisibility}}'/></Grid></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Pane' TargetType='ScrollViewer'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollViewer'><Grid Background='Transparent'><ScrollContentPresenter CanContentScroll='{{TemplateBinding CanContentScroll}}'/>
<ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Margin='0,4,0,4' Opacity='0' Maximum='{{TemplateBinding ScrollableHeight}}' ViewportSize='{{TemplateBinding ViewportHeight}}' Value='{{Binding VerticalOffset, Mode=OneWay, RelativeSource={{RelativeSource TemplatedParent}}}}' Visibility='{{TemplateBinding ComputedVerticalScrollBarVisibility}}'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='PART_VerticalScrollBar' Property='Opacity' Value='1'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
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
