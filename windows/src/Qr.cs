using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace MyApps;

/// <summary>Makes scan codes: bytes, error correction M, up to version 10 (213 bytes).</summary>
static class Qr
{
    static readonly int[] total = [26, 44, 70, 100, 134, 172, 196, 242, 292, 346], correction = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26], blocks = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5];

    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        int Room(int v) => total[v - 1] - correction[v - 1] * blocks[v - 1];
        var version = Enumerable.Range(1, 10).FirstOrDefault(v => 4 + (v < 10 ? 8 : 16) + data.Length * 8 <= Room(v) * 8);
        if (version == 0) throw new ArgumentException("Too long for a scan code");
        int room = Room(version), used = 0; var words = new byte[room];
        void Bits(int value, int count) { for (var i = count - 1; i >= 0; i--, used++) if ((value >> i & 1) != 0) words[used / 8] |= (byte)(128 >> used % 8); }
        Bits(4, 4); Bits(data.Length, version < 10 ? 8 : 16); foreach (var b in data) Bits(b, 8);
        used += Math.Min(4, room * 8 - used); used = (used + 7) / 8 * 8;
        for (var pad = 0xEC; used < room * 8; pad ^= 0xEC ^ 0x11) Bits(pad, 8);
        return Draw(version, Interleave(words, blocks[version - 1], correction[version - 1]));
    }

    static byte Times(byte a, byte b) { var r = 0; for (var i = 7; i >= 0; i--) { r = r << 1 ^ (r >> 7) * 0x11D; r ^= (b >> i & 1) * a; } return (byte)r; }

    static byte[] Interleave(byte[] words, int count, int ec)
    {
        var divisor = new byte[ec]; divisor[ec - 1] = 1; byte root = 1;
        for (var i = 0; i < ec; i++) { for (var j = 0; j < ec; j++) { divisor[j] = Times(divisor[j], root); if (j + 1 < ec) divisor[j] ^= divisor[j + 1]; } root = Times(root, 2); }
        int size = words.Length / count, longer = words.Length % count, at = 0; var parts = new byte[count][]; var checks = new byte[count][];
        for (var b = 0; b < count; b++)
        {
            parts[b] = words.Skip(at).Take(size + (b >= count - longer ? 1 : 0)).ToArray(); at += parts[b].Length;
            var rest = new byte[ec];
            foreach (var w in parts[b]) { var f = (byte)(w ^ rest[0]); Array.Copy(rest, 1, rest, 0, ec - 1); rest[ec - 1] = 0; for (var j = 0; j < ec; j++) rest[j] ^= Times(divisor[j], f); }
            checks[b] = rest;
        }
        return Enumerable.Range(0, size + 1).SelectMany(i => parts.Where(p => i < p.Length).Select(p => p[i])).Concat(Enumerable.Range(0, ec).SelectMany(i => checks.Select(c => c[i]))).ToArray();
    }

    static bool[,] Draw(int version, byte[] words)
    {
        var n = version * 4 + 17; var on = new bool[n, n]; var taken = new bool[n, n]; // [y, x]
        void Put(int x, int y, bool v) { if (x < 0 || y < 0 || x >= n || y >= n) return; on[y, x] = v; taken[y, x] = true; }
        for (var i = 0; i < n; i++) { Put(6, i, i % 2 == 0); Put(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
            for (var dy = -4; dy <= 4; dy++) for (var dx = -4; dx <= 4; dx++) { var d = Math.Max(Math.Abs(dx), Math.Abs(dy)); Put(cx + dx, cy + dy, d != 2 && d != 4); }
        if (version > 1)
        {
            int[] spots = version < 7 ? [6, n - 7] : [6, (n - 1) / 2, n - 7];
            for (var i = 0; i < spots.Length; i++) for (var j = 0; j < spots.Length; j++)
            {
                if (i == 0 && j == 0 || i == 0 && j == spots.Length - 1 || i == spots.Length - 1 && j == 0) continue;
                for (var dy = -2; dy <= 2; dy++) for (var dx = -2; dx <= 2; dx++) Put(spots[i] + dx, spots[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        }
        if (version >= 7)
        {
            var rest = version; for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
            var bits = version << 12 | rest; for (var i = 0; i < 18; i++) { var v = (bits >> i & 1) != 0; Put(n - 11 + i % 3, i / 3, v); Put(i / 3, n - 11 + i % 3, v); }
        }
        void Format(int mask)
        {
            var rest = mask; for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537; // correction M is 00
            var bits = (mask << 10 | rest) ^ 0x5412; bool B(int i) => (bits >> i & 1) != 0;
            for (var i = 0; i <= 5; i++) Put(8, i, B(i)); Put(8, 7, B(6)); Put(8, 8, B(7)); Put(7, 8, B(8)); for (var i = 9; i < 15; i++) Put(14 - i, 8, B(i));
            for (var i = 0; i < 8; i++) Put(n - 1 - i, 8, B(i)); for (var i = 8; i < 15; i++) Put(8, n - 15 + i, B(i)); Put(8, n - 8, true);
        }
        Format(0); var bit = 0;
        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var v = 0; v < n; v++) for (var j = 0; j < 2; j++)
            {
                int x = right - j, y = (right + 1 & 2) == 0 ? n - 1 - v : v;
                if (!taken[y, x] && bit < words.Length * 8) { on[y, x] = (words[bit >> 3] >> 7 - (bit & 7) & 1) != 0; bit++; }
            }
        }
        void Mask(int m)
        {
            for (var y = 0; y < n; y++) for (var x = 0; x < n; x++)
                if (!taken[y, x] && m switch { 0 => (x + y) % 2, 1 => y % 2, 2 => x % 3, 3 => (x + y) % 3, 4 => (x / 3 + y / 2) % 2, 5 => x * y % 2 + x * y % 3, 6 => (x * y % 2 + x * y % 3) % 2, _ => ((x + y) % 2 + x * y % 3) % 2 } == 0) on[y, x] ^= true;
        }
        var best = 0; var least = int.MaxValue;
        for (var m = 0; m < 8; m++) { Mask(m); Format(m); var p = Penalty(on, n); if (p < least) { least = p; best = m; } Mask(m); }
        Mask(best); Format(best); return on;
    }

    static int Penalty(bool[,] on, int n)
    {
        int sum = 0, dark = 0;
        for (var turn = 0; turn < 2; turn++) for (var a = 0; a < n; a++)
        {
            bool At(int i) => turn == 0 ? on[a, i] : on[i, a]; var run = 1; var last = 0;
            for (var i = 0; i < n; i++)
            {
                if (i > 0) { if (At(i) == At(i - 1)) { if (++run == 5) sum += 3; else if (run > 5) sum++; } else run = 1; }
                last = (last << 1 | (At(i) ? 1 : 0)) & 0x7FF; if (i >= 10 && last is 0x5D0 or 0x05D) sum += 40; // looks like a corner
            }
        }
        for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) { if (on[y, x]) dark++; if (x > 0 && y > 0 && on[y, x] == on[y - 1, x] && on[y, x] == on[y, x - 1] && on[y, x] == on[y - 1, x - 1]) sum += 3; }
        return sum + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
    }

    public static ImageSource Picture(string text)
    {
        var on = Encode(text); var n = on.GetLength(0); var g = new StreamGeometry();
        using (var c = g.Open()) for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) if (on[y, x]) { c.BeginFigure(new Point(x, y), true, true); c.PolyLineTo([new(x + 1.02, y), new(x + 1.02, y + 1.02), new(x, y + 1.02)], false, false); }
        g.FillRule = FillRule.Nonzero; g.Freeze();
        var d = new DrawingGroup(); d.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(-2, -2, n + 4, n + 4)))); d.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x17, 0x21, 0x1C)), null, g));
        var i = new DrawingImage(d); i.Freeze(); return i;
    }
}
