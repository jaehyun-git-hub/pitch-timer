using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace PitchTimer
{
    enum Look { Key, Main, Outline, Icon }

    sealed class Button
    {
        public string Id, Text, Tip; public Look Look; public bool Pressed, Disabled;
        public float Flex, Width; public RectangleF Rect;
    }

    // 한 번 그릴 때 필요한 값
    sealed class View
    {
        public string Clock; public Phase Phase; public bool Red, Dim, Full, Compact, Tools, Muted;
        public float Unit, Progress; public string Hover, Down; public List<Button> Buttons;
    }

    // 크기는 맥용(../mac/Painter.swift)과 같은 값을 쓴다. Unit은 화면 배율과 창 크기를 곱한 값.
    static class Painter
    {
        static readonly Color Light = Hex(0xf4f4f1), Dark = Hex(0x111214);
        static readonly FontFamily ClockFont = Family(FontStyle.Bold, "Pretendard", "Segoe UI", "Malgun Gothic"), TextFont = Family(FontStyle.Bold, "Pretendard", "Malgun Gothic", "맑은 고딕");
        static readonly StringFormat Tight = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces };
        static readonly StringFormat Center = new StringFormat(Tight) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        static Color Hex(int rgb, int alpha = 255) => Color.FromArgb(alpha, Color.FromArgb(rgb));
        static FontFamily Family(FontStyle style, params string[] names)
        {
            foreach (string name in names)
                try { var f = new FontFamily(name); if (f.IsStyleAvailable(style)) return f; } catch (ArgumentException) { /* 없는 글꼴은 건너뛴다 */ }
            return SystemFonts.MessageBoxFont.FontFamily;
        }
        static Font TextOf(float px) => new Font(TextFont, px, FontStyle.Bold, GraphicsUnit.Pixel);

        public static Size SizeOf(bool compact, float unit) => compact ? Scaled(176, 84, unit) : Scaled(304, 208, unit);
        static Size Scaled(float w, float h, float u) => new Size((int)Math.Round(w * u), (int)Math.Round(h * u));

        // 단추 자리를 정한다. 두 줄: 시간 고르기, 조작.
        public static void Place(View v, List<Button> presets, List<Button> actions, Size size)
        {
            float u = v.Unit, w = v.Full ? 416 * u : size.Width - 2 * u, x = v.Full ? (size.Width - w) / 2 : u, high = (v.Full ? 44.8f : 36) * u, first, second;
            if (v.Full) { second = size.Height * .96f - 8 * u - high; first = second - 9.6f * u - high; }
            else
            {
                // 시계와 막대 아래 남은 자리에 두 줄을 같은 간격으로 놓는다.
                float top = (1 + 78.4f + 3.2f + 6.4f) * u, room = size.Height - u - 8 * u - top, gap = (room - 2 * high) / 3;
                first = top + gap; second = first + high + gap;
            }
            Row(presets, x + 12 * u, first, w - 24 * u, high, 5.6f * u);
            Row(actions, x + 12 * u, second, w - 24 * u, high, 5.6f * u);
            v.Buttons = new List<Button>(presets); v.Buttons.AddRange(actions);
        }
        static void Row(List<Button> row, float x, float y, float w, float h, float gap)
        {
            float room = w - gap * (row.Count - 1), flex = 0;
            foreach (var b in row) { room -= b.Width; flex += b.Flex; }
            foreach (var b in row) { float bw = b.Width + (flex > 0 ? room * b.Flex / flex : 0); b.Rect = new RectangleF(x, y, bw, h); x += bw + gap; }
        }
        public static float TextWidth(string text, float px)
        {
            using (var bmp = new Bitmap(1, 1)) using (var g = Graphics.FromImage(bmp)) using (var font = TextOf(px)) return g.MeasureString(text, font, PointF.Empty, Tight).Width;
        }

        public static void Draw(Surface s, View v)
        {
            float u = v.Unit, w = s.Size.Width, h = s.Size.Height;
            bool red = v.Red || v.Phase == Phase.Over, warn = !red && v.Phase == Phase.Warn;
            Color bg = red ? Hex(0xc4261d) : Dark, line = Hex(red ? 0xe0675f : 0x34363b), key = Hex(red ? 0xa51d15 : 0x24262a), mark = red ? Color.White : warn ? Hex(0xffc247) : Light;
            using (var g = Graphics.FromImage(s.Image))
            {
                g.Clear(Color.Transparent); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (v.Full) g.Clear(bg);
                else Box(g, new RectangleF(0, 0, w, h), 16 * u, bg, line, u);

                RectangleF clock, bar; float em; bool longText = v.Clock.Length > 5;
                if (v.Full)
                {
                    em = Math.Min(w * (longText ? .26f : .32f), h * .6f);
                    float top = (h - em - h * .032f) / 2;
                    clock = new RectangleF(0, top, w, em); bar = new RectangleF(w * .15f, top + em + h * .02f, w * .7f, h * .012f);
                }
                else
                {
                    float ch = (v.Compact ? 70.4f : 78.4f) * u;
                    em = (longText ? 43.2f : 56) * u;
                    clock = new RectangleF(u, u, w - 2 * u, ch); bar = new RectangleF(15.4f * u, u + ch, w - 30.8f * u, 3.2f * u);
                }
                Clock(g, v.Clock, clock, em, Color.FromArgb(v.Dim ? 38 : 255, mark));
                Fill(g, bar, bar.Height / 2, line);
                if (v.Progress > 0) { var state = g.Save(); g.SetClip(new RectangleF(bar.X, bar.Y - 1, bar.Width * v.Progress, bar.Height + 2)); Fill(g, bar, bar.Height / 2, mark); g.Restore(state); }
                if (!v.Tools) return;
                using (var font = TextOf((v.Full ? 16 : 13.1f) * u))
                    foreach (var b in v.Buttons) Draw(g, b, v, font, key, line);
            }
        }

        static void Draw(Graphics g, Button b, View v, Font font, Color key, Color line)
        {
            float u = v.Unit; int alpha = b.Disabled ? 102 : 255; bool light = b.Look == Look.Main || b.Pressed;
            var r = b.Rect; if (v.Down == b.Id && !b.Disabled) r.Offset(0, u);
            Color fill = light ? Light : b.Look == Look.Key ? key : Color.Transparent, edge = v.Hover == b.Id && !b.Disabled ? Hex(0xf4f4f1, 170) : b.Look == Look.Outline ? line : Color.Transparent;
            Box(g, r, 8.8f * u, Color.FromArgb(fill.A * alpha / 255, fill), Color.FromArgb(edge.A * alpha / 255, edge), u);
            var ink = Color.FromArgb(alpha, light ? Dark : Light);
            if (b.Look != Look.Icon) { using (var brush = new SolidBrush(ink)) g.DrawString(b.Text, font, brush, r.X + r.Width / 2, r.Y + r.Height / 2 + .5f * u, Center); return; }
            var state = g.Save();
            float k = 19.2f * u / 24; g.TranslateTransform(r.X + r.Width / 2 - 12 * k, r.Y + r.Height / 2 - 12 * k); g.ScaleTransform(k, k);
            using (var pen = new Pen(ink, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) Icon(g, pen, b.Id, v.Muted);
            g.Restore(state);
        }

        // 24×24 칸에 그린 그림. ../mac/Painter.swift의 그림과 같다.
        static void Icon(Graphics g, Pen pen, string id, bool muted)
        {
            void Lines(params float[] p) { var pts = new PointF[p.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(p[i * 2], p[i * 2 + 1]); g.DrawLines(pen, pts); }
            if (id == "sound")
            {
                g.DrawPolygon(pen, new[] { new PointF(4, 9.5f), new PointF(4, 14.5f), new PointF(7.5f, 14.5f), new PointF(12, 18.5f), new PointF(12, 5.5f), new PointF(7.5f, 9.5f) });
                if (muted) { Lines(16, 9.5f, 21, 14.5f); Lines(21, 9.5f, 16, 14.5f); }
                else { g.DrawArc(pen, 8.361f, 7.8f, 8.4f, 8.4f, -45.6f, 91.2f); g.DrawArc(pen, 4.669f, 4.2f, 15.6f, 15.6f, -44.8f, 89.6f); }
            }
            else if (id == "size") { Lines(4, 17, 8.5f, 7, 13, 17); Lines(5.6f, 13.5f, 11.4f, 13.5f); Lines(18, 8, 18, 16); Lines(14.5f, 12, 21.5f, 12); }
            else if (id == "full") { Lines(9, 4, 4, 4, 4, 9); Lines(15, 4, 20, 4, 20, 9); Lines(9, 20, 4, 20, 4, 15); Lines(15, 20, 20, 20, 20, 15); }
            else { Lines(6, 6, 18, 18); Lines(18, 6, 6, 18); }
        }

        // 숫자마다 같은 폭을 주어 초가 바뀔 때 글자가 흔들리지 않게 한다.
        static void Clock(Graphics g, string text, RectangleF area, float em, Color color)
        {
            using (var font = new Font(ClockFont, em, FontStyle.Bold, GraphicsUnit.Pixel)) using (var path = new GraphicsPath()) using (var zero = new GraphicsPath()) using (var brush = new SolidBrush(color))
            {
                float WidthOf(string c) => g.MeasureString(c, font, PointF.Empty, Tight).Width;
                float digit = WidthOf("0"), total = 0; var widths = new float[text.Length];
                for (int i = 0; i < text.Length; i++) total += widths[i] = (char.IsDigit(text[i]) ? digit : WidthOf(text.Substring(i, 1))) - .03f * em;
                float x = area.X + (area.Width - total - .03f * em) / 2;
                for (int i = 0; i < text.Length; i++) { path.AddString(text.Substring(i, 1), ClockFont, (int)FontStyle.Bold, em, new PointF(x, 0), Tight); x += widths[i]; }
                zero.AddString("0", ClockFont, (int)FontStyle.Bold, em, PointF.Empty, Tight);
                var tall = zero.GetBounds();
                g.TranslateTransform(0, area.Y + area.Height / 2 - tall.Y - tall.Height / 2);
                g.FillPath(brush, path); g.ResetTransform();
            }
        }

        static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height))); var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
            return p;
        }
        static void Fill(Graphics g, RectangleF r, float radius, Color color) { using (var p = Round(r, radius)) using (var b = new SolidBrush(color)) g.FillPath(b, p); }
        static void Box(Graphics g, RectangleF r, float radius, Color fill, Color edge, float width)
        {
            if (fill.A > 0) Fill(g, r, radius, fill);
            if (edge.A == 0) return;
            r.Inflate(-width / 2, -width / 2);
            using (var p = Round(r, radius - width / 2)) using (var pen = new Pen(edge, width)) g.DrawPath(pen, p);
        }

        public static Surface Tip(string text, float u)
        {
            float w = TextWidth(text, 12 * u);
            var s = new Surface(new Size((int)Math.Ceiling(w + 18 * u), (int)Math.Round(26 * u)));
            using (var g = Graphics.FromImage(s.Image)) using (var font = TextOf(12 * u)) using (var brush = new SolidBrush(Dark))
            {
                g.Clear(Color.Transparent); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                Fill(g, new RectangleF(0, 0, s.Size.Width, s.Size.Height), 6 * u, Light);
                g.DrawString(text, font, brush, new RectangleF(0, .5f * u, s.Size.Width, s.Size.Height), Center);
            }
            return s;
        }

        // 마지막 10초에 모니터 가장자리를 두르는 빨간 테두리. 안쪽으로 갈수록 옅어진다.
        public static Surface Cover(Size size, float dpi)
        {
            var s = new Surface(size);
            int edge = (int)Math.Round(Math.Max(14 * dpi, size.Width * .01f)), solid = Tint(1);
            double sigma = size.Width * .025;
            double[] fx = Fade(size.Width, edge, sigma), fy = Fade(size.Height, edge, sigma);
            var tint = new int[256]; for (int i = 0; i < 256; i++) tint[i] = Tint(i / 255.0);
            var row = new int[size.Width];
            for (int y = 0; y < size.Height; y++)
            {
                for (int x = 0; x < size.Width; x++) row[x] = fx[x] < 0 || fy[y] < 0 ? solid : tint[(int)(.8 * (1 - fx[x] * fy[y]) * 255)];
                Marshal.Copy(row, 0, IntPtr.Add(s.Bits, y * size.Width * 4), size.Width);
            }
            return s;
        }
        // 가장자리에서 멀어질수록 1에 가까워지는 값. 테두리 안은 -1.
        static double[] Fade(int length, int edge, double sigma)
        {
            double Phi(double d) => 1 / (1 + Math.Exp(-1.702 * d / sigma));
            var f = new double[length];
            for (int i = 0; i < length; i++) f[i] = i < edge || i >= length - edge ? -1 : Phi(i + .5 - edge) * Phi(length - edge - i - .5);
            return f;
        }
        static int Tint(double a) => (int)Math.Round(255 * a) << 24 | (int)Math.Round(240 * a) << 16 | (int)Math.Round(40 * a) << 8 | (int)Math.Round(28 * a);
    }

    // 종소리. 맥용과 같은 음을 직접 계산해 만든다.
    static class Bell
    {
        const int Rate = 44100;
        // 높이(Hz)와 크기
        static readonly double[] Tones = { 1046.5, .35, 2093, .12, 3140, .05 };
        static readonly IntPtr One = Make(1), Three = Make(3);

        static IntPtr Make(int times)
        {
            int count = (int)(Rate * (1.6 + (times - 1) * .55)); var wave = new double[count];
            for (int n = 0; n < times; n++)
                for (int k = 0; k < Tones.Length; k += 2)
                    for (int i = 0; i < Rate * 1.5; i++)
                    {
                        double freq = Tones[k], level = Tones[k + 1];
                        double t = i / (double)Rate, gain = t < .008 ? level * t / .008 : level * Math.Pow(.0001 / level, Math.Min(1, (t - .008) / 1.392));
                        int at = i + (int)(Rate * (.03 + n * .55)); if (at < count) wave[at] += gain * Math.Sin(2 * Math.PI * freq * t);
                    }
            using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms))
            {
                void Tag(string s) { foreach (char c in s) w.Write((byte)c); }
                Tag("RIFF"); w.Write(36 + count * 2); Tag("WAVEfmt "); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); Tag("data"); w.Write(count * 2);
                foreach (double v in wave) w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32767));
                // 소리가 나는 동안 자리가 바뀌면 안 되므로 고정된 메모리에 둔다.
                var bytes = ms.ToArray(); var ptr = Marshal.AllocHGlobal(bytes.Length); Marshal.Copy(bytes, 0, ptr, bytes.Length); return ptr;
            }
        }
        public static void Ring(int times) { Native.PlaySound(times == 1 ? One : Three, IntPtr.Zero, 0x7 /* 메모리에 있는 소리를 기다리지 않고 재생 */); }
    }
}
