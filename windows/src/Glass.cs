using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MyApps;

/// <summary>Sums with colours. Contrast is counted as WCAG does.</summary>
static class Hue
{
    public static double Light(Color c) { static double P(byte b) { var v = b / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); } return .2126 * P(c.R) + .7152 * P(c.G) + .0722 * P(c.B); }
    public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
    /// <summary>So much of <paramref name="over"/> on top of <paramref name="under"/>.</summary>
    public static Color Mix(Color under, Color over, double much) { byte M(byte a, byte b) => (byte)Math.Round(a + (b - a) * much); return Color.FromRgb(M(under.R, over.R), M(under.G, over.G), M(under.B, over.B)); }
    public static (double H, double S, double L) Of(Color c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2; if (d < 1e-6) return (0, 0, l);
        var h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4; return ((h * 60 + 360) % 360, d / (1 - Math.Abs(2 * l - 1)), l);
    }
    public static Color From(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2; var (r, g, b) = (int)(h / 60) switch { 0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x), 3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x) };
        byte B(double v) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, v + m))); return Color.FromRgb(B(r), B(g), B(b));
    }
    /// <summary>The colour, moved towards <paramref name="to"/> until the text on it can be read.</summary>
    public static Color Until(Color c, Color text, Color to, double least = 4.6) { for (var i = 0; i < 40 && Contrast(c, text) < least; i++) c = Mix(c, to, .08); return Contrast(c, text) < least ? to : c; }
}

/// <summary>What the wallpaper gives: a dark tint for the glass, a bright accent, and how bright the brightest place behind the glass can be.</summary>
sealed class Look(double hue, double strength, double accentHue, Color bright)
{
    public readonly double Hue = hue, Strength = strength, AccentHue = accentHue; public readonly Color Bright = bright;
    /// <summary>While nothing is known of the wallpaper.</summary>
    public static readonly Look Calm = new(254, .46, 28, Color.FromRgb(0x8A, 0x78, 0xA8));

    /// <summary>From a small copy of the wallpaper, four bytes for each pixel.</summary>
    public static Look From(byte[] pixels, int wide, int high)
    {
        var hues = new double[24]; var glow = new double[24]; double colour = 0; var n = wide * high;
        for (var i = 0; i < n; i++)
        {
            var (h, s, l) = MyApps.Hue.Of(Color.FromRgb(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4])); var chroma = s * (1 - Math.Abs(2 * l - 1)); var bin = (int)(h / 15) % 24; hues[bin] += chroma; colour += chroma; if (l > .6 && chroma > .06) glow[bin] += chroma * l;
        }
        static double Peak(double[] w) { var at = Enumerable.Range(0, 24).OrderByDescending(i => w[i] + (w[(i + 1) % 24] + w[(i + 23) % 24]) / 2).First(); double a = w[(at + 23) % 24], b = w[at], c = w[(at + 1) % 24]; return (at * 15 + 7.5 + (a + b + c > 0 ? 15 * (c - a) / (a + b + c) : 0) + 360) % 360; }
        Color Brightest(int patch)
        {
            var best = Colors.Black; for (var y = 0; y + patch <= high; y++) for (var x = 0; x + patch <= wide; x++)
            {
                int r = 0, g = 0, b = 0, all = patch * patch; for (var v = y; v < y + patch; v++) for (var u = x; u < x + patch; u++) { var i = (v * wide + u) * 4; b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; }
                var c = Color.FromRgb((byte)(r / all), (byte)(g / all), (byte)(b / all)); if (MyApps.Hue.Light(c) > MyApps.Hue.Light(best)) best = c;
            }
            return best;
        }
        // A blur mixes neighbours: the brightest place is a small patch, not one star. What shines in the picture, a moon or a lamp, gives the accent.
        var bright = Brightest(3); var shine = MyApps.Hue.Of(Brightest(2)); var warm = shine.L > .7 && shine.S * (1 - Math.Abs(2 * shine.L - 1)) > .05;
        var much = colour / n; if (much < .025) return new Look(225, .16, 210, bright); // a grey wallpaper has no colour to give
        var hue = Peak(hues); return new Look(hue, Math.Max(.24, Math.Min(.5, much * 2.2)), warm ? shine.H : glow.Sum() > n * .002 ? Peak(glow) : hue, bright);
    }
    public static Look From(BitmapSource s)
    {
        const int wide = 64, high = 36; var c = new FormatConvertedBitmap(new TransformedBitmap(s, new ScaleTransform((double)wide / s.PixelWidth, (double)high / s.PixelHeight)), PixelFormats.Bgr32, null, 0);
        int w = Math.Min(wide, c.PixelWidth), h = Math.Min(high, c.PixelHeight); var p = new byte[w * h * 4]; c.CopyPixels(new Int32Rect(0, 0, w, h), p, w * 4, 0); return From(p, w, h);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint what, uint size, System.Text.StringBuilder to, uint how);
    /// <summary>The wallpaper is read when My Apps starts and when Windows says that it changed, never in between.</summary>
    public static Look Read()
    {
        try
        {
#if TEST
            if (Environment.GetEnvironmentVariable("MYAPPS_TEST_WALL") is not { } file) return Calm; // a test must not depend on this PC
#else
            var name = new System.Text.StringBuilder(520); SystemParametersInfo(0x73, 520, name, 0); var file = name.ToString(); if (file == "" || !File.Exists(file)) file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (name.Length == 0 || !File.Exists(file))
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors"); if (k?.GetValue("Background") is not string t || t.Split(' ') is not { Length: 3 } v) return Calm; // one colour instead of a picture
                return From(Enumerable.Range(0, 64 * 36).SelectMany(_ => new byte[] { byte.Parse(v[2]), byte.Parse(v[1]), byte.Parse(v[0]), 0 }).ToArray(), 64, 36);
            }
#endif
            using var s = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; i.DecodePixelWidth = 160; i.StreamSource = s; i.EndInit(); return From(i);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or OverflowException or ArgumentException or COMException or System.Security.SecurityException) { Log.Write(e); return Calm; }
    }
}

/// <summary>
/// The glass behind the window. Windows blurs what is there; the app only lays its tint on it. When Windows can't, or the person
/// does not want it (transparency effects off, battery saver, high contrast), the same tint is solid.
/// </summary>
static class Glass
{
    [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags; public uint Colour; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] struct Composition { public int What; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct Power { public byte Line, Battery, Percent, Saver; public int Left, Full; }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr w, ref Composition c);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr w, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr w, int which, IntPtr to);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power p);

    /// <summary>Windows 11 22H2 has it built in and darkens what is behind; before that only the blur itself can be had.</summary>
    static bool BuiltIn => Store.WindowsBuild >= 22621;
    public static bool Possible(int build, bool contrast, bool transparency, bool saver) => build >= 17134 && IntPtr.Size == 8 && !contrast && transparency && !saver;
    /// <summary>Whether one can see through the windows now.</summary>
    public static bool Wanted()
    {
#if TEST
        return Environment.GetEnvironmentVariable("MYAPPS_TEST_GLASS") != "0";
#else
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return Possible(Store.WindowsBuild, SystemParameters.HighContrast, k?.GetValue("EnableTransparency") is not 0, GetSystemPowerStatus(out var p) && p.Saver == 1);
#endif
    }
    /// <summary>How bright it can get behind the tint. Without Windows' own darkening a white window may be there.</summary>
    public static Color Behind(Look l) => BuiltIn ? l.Bright : Colors.White;

    /// <summary>How much of the tint is needed so that the text can be read on the brightest place, also on the lighter parts of the glass.</summary>
    public static double Much(Color tint, Color behind, Color text, double least)
    {
        for (var a = least; a < 1; a += .02) if (Hue.Contrast(text, Hue.Mix(Hue.Mix(behind, tint, a), Colors.White, Lightest)) >= 4.5) return a; return 1;
    }
    /// <summary>The most white that lies between the glass and a text: a search field on the lower bar of the menu.</summary>
    public const double Lightest = .18;

    /// <summary>Puts the glass behind a window, before it shows, and keeps it right while it is open.</summary>
    public static void Under(Window w, string brush, bool moves)
    {
        w.Colour(System.Windows.Controls.Control.BackgroundProperty, brush);
        void Put()
        {
            if (new WindowInteropHelper(w).Handle is var h && h == IntPtr.Zero) return; int dark = SystemParameters.HighContrast ? 0 : 1, round = 2, kind = Theme.Clear ? 3 : 1, edge = moves ? Theme.EdgeOfFrame : Theme.EdgeOfWindow;
            DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 33, ref round, 4); DwmSetWindowAttribute(h, 34, ref edge, 4);
            if (BuiltIn) { DwmSetWindowAttribute(h, 38, ref kind, 4); return; }
            // Older ones: the strong blur drags behind a window that is moved, so only the menu has it.
            var a = new Accent { State = !Theme.Clear ? 0 : moves ? 3 : 4, Flags = 0, Colour = 0x01000000 }; var p = Marshal.AllocHGlobal(Marshal.SizeOf(a)); try { Marshal.StructureToPtr(a, p, false); var c = new Composition { What = 19, Data = p, Size = Marshal.SizeOf(a) }; SetWindowCompositionAttribute(h, ref c); } finally { Marshal.FreeHGlobal(p); }
        }
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle; if (HwndSource.FromHwnd(h)?.CompositionTarget is { } t) t.BackgroundColor = Colors.Transparent; // or the first picture is black
            SetLong(h, -16, (IntPtr)((long)GetLong(h, -16) & ~0x80000L)); Put(); // Windows would draw its own buttons behind ours
        };
        Theme.Changed += Put; w.Closed += (_, _) => Theme.Changed -= Put;
    }
}
