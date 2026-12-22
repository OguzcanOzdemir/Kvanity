using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Kvanity
{
    internal enum Icon24
    {
        None, Text, File, Play, Pause, Stop, Expand, Copy, Save, Folder, Camera, Theme, Report, Check, Warning,
        Chevron, Refresh, Mirror, Close, Tune, Trash,
    }

    /// <summary>Scaling, fonts, shapes and icons. All sizes are given in 96-dpi pixels and scaled by S().</summary>
    internal static class Ui
    {
        public static float Scale { get; private set; } = 1f;
        private static string _regular, _semibold;
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);
            if (float.TryParse(Environment.GetEnvironmentVariable("KVANITY_SCALE"), out float s) && s >= 1 && s <= 4) Scale = s;
            _regular = FirstInstalled("Segoe UI", "Inter", "Arial");
            _semibold = FirstInstalled("Segoe UI Semibold", "Inter SemiBold", null);
        }

        private static string FirstInstalled(params string[] names)
        {
            foreach (var n in names)
            {
                if (n == null) continue;
                using (var f = new Font(n, 12f)) if (f.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return n;
            }
            return null;
        }

        public static int S(double v) => (int)Math.Round(v * Scale);

        /// <summary>Cached font; never dispose it.</summary>
        public static Font F(double px, bool strong = false)
        {
            string key = px + (strong ? "s" : "");
            if (!Fonts.TryGetValue(key, out var f))
            {
                float size = (float)(px * Scale);
                f = !strong ? new Font(_regular ?? "Arial", size, GraphicsUnit.Pixel)
                  : _semibold != null ? new Font(_semibold, size, GraphicsUnit.Pixel)
                  : new Font(_regular ?? "Arial", size, FontStyle.Bold, GraphicsUnit.Pixel);
                Fonts[key] = f;
            }
            return f;
        }

        public static Font Mono(double px) => new Font("Consolas", (float)(px * Scale), GraphicsUnit.Pixel);

        public const TextFormatFlags Base = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c,
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis)
            => TextRenderer.DrawText(g, s, f, r, c, flags | Base);

        public static Size Measure(string s, Font f, int width = int.MaxValue)
        {
            if (string.IsNullOrEmpty(s)) return new Size(0, f.Height);
            return TextRenderer.MeasureText(s, f, new Size(width, int.MaxValue),
                Base | (width == int.MaxValue ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak));
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var b = new SolidBrush(c)) using (var p = Round(r, radius)) g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float width = 1f, bool dashed = false)
        {
            float w = Math.Max(1f, width * Scale);
            r.Inflate(-w / 2, -w / 2);
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var pen = new Pen(c, w)) using (var p = Round(r, radius))
            {
                if (dashed) pen.DashPattern = new[] { 5f, 4f };
                g.DrawPath(pen, p);
            }
        }

        /// <summary>The logo, same geometry as tools/make_logo.py.</summary>
        public static void Logo(Graphics g, RectangleF r)
        {
            float u = r.Width / 16f;
            Action<float, float, float, float, float, Color> box = (x, y, w, h, rad, c) =>
                Fill(g, new RectangleF(r.X + x * u, r.Y + y * u, w * u, h * u), rad * u, c);
            box(0, 0, 16, 16, 3.6f, Brand.Tile);
            box(3, 3, 2, 10, 0.45f, Color.White);
            int[] col = { 3, 2, 1, 2, 3 };
            for (int i = 0; i < 5; i++) box(3 + col[i] * 2, 3 + i * 2, 2, 2, 0.45f, Color.White);
            box(11, Brand.IsSender ? 3 : 11, 2, 2, 0.45f, Brand.Spare);
        }

        /// <summary>Line icons on a 24-unit grid, drawn rather than taken from a font so they look the same everywhere.</summary>
        public static void Icon(Graphics g, Icon24 icon, RectangleF r, Color c)
        {
            if (icon == Icon24.None) return;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width / 24f, r.Height / 24f);
            using (var pen = new Pen(c, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(c))
            {
                Action<float[]> line = a =>
                {
                    var pts = new PointF[a.Length / 2];
                    for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(a[i * 2], a[i * 2 + 1]);
                    g.DrawLines(pen, pts);
                };
                Action<float, float, float, float, float> box = (x, y, w, h, rad) => { using (var p = Round(new RectangleF(x, y, w, h), rad)) g.DrawPath(pen, p); };
                switch (icon)
                {
                    case Icon24.Text: line(new float[] { 4, 6, 20, 6 }); line(new float[] { 4, 12, 20, 12 }); line(new float[] { 4, 18, 13, 18 }); break;
                    case Icon24.File:
                        line(new float[] { 13, 3, 6, 3, 6, 21, 18, 21, 18, 8, 13, 3, 13, 8, 18, 8 }); break;
                    case Icon24.Play: g.FillPolygon(b, new[] { new PointF(7, 4), new PointF(20, 12), new PointF(7, 20) }); break;
                    case Icon24.Pause: g.FillRectangle(b, 6, 5, 4, 14); g.FillRectangle(b, 14, 5, 4, 14); break;
                    case Icon24.Stop: using (var p = Round(new RectangleF(6, 6, 12, 12), 1.5f)) g.FillPath(b, p); break;
                    case Icon24.Expand:
                        line(new float[] { 4, 9, 4, 4, 9, 4 }); line(new float[] { 15, 4, 20, 4, 20, 9 });
                        line(new float[] { 20, 15, 20, 20, 15, 20 }); line(new float[] { 9, 20, 4, 20, 4, 15 }); break;
                    case Icon24.Copy: box(8, 8, 12, 12, 2); line(new float[] { 5, 16, 4, 16, 4, 4, 16, 4, 16, 5 }); break;
                    case Icon24.Save: line(new float[] { 12, 4, 12, 15 }); line(new float[] { 7, 10.5f, 12, 15.5f, 17, 10.5f }); line(new float[] { 4, 17, 4, 20, 20, 20, 20, 17 }); break;
                    case Icon24.Folder: line(new float[] { 3, 19, 3, 5, 9, 5, 11, 8, 21, 8, 21, 19, 3, 19 }); break;
                    case Icon24.Camera: box(3, 7, 18, 13, 2.5f); g.DrawEllipse(pen, 8.5f, 10f, 7, 7); line(new float[] { 8, 7, 9.5f, 4, 14.5f, 4, 16, 7 }); break;
                    case Icon24.Theme:
                        g.DrawEllipse(pen, 4, 4, 16, 16); g.FillPie(b, 4, 4, 16, 16, 270, 180); break;
                    case Icon24.Report: box(5, 4, 14, 17, 2); line(new float[] { 9, 9, 15, 9 }); line(new float[] { 9, 13, 15, 13 }); line(new float[] { 9, 17, 12, 17 }); break;
                    case Icon24.Check: line(new float[] { 5, 12.5f, 10, 17.5f, 19.5f, 7 }); break;
                    case Icon24.Warning: line(new float[] { 12, 4, 21.5f, 20, 2.5f, 20, 12, 4 }); line(new float[] { 12, 10, 12, 14 }); g.FillEllipse(b, 11, 16, 2, 2); break;
                    case Icon24.Chevron: line(new float[] { 6, 9.5f, 12, 15.5f, 18, 9.5f }); break;
                    case Icon24.Refresh: g.DrawArc(pen, 4, 4, 16, 16, -20, -290); line(new float[] { 20, 4, 19.8f, 9.4f, 14.6f, 8.6f }); break;
                    case Icon24.Mirror: line(new float[] { 12, 3, 12, 21 }); line(new float[] { 9, 7, 3, 17, 9, 17, 9, 7 }); line(new float[] { 15, 7, 21, 17, 15, 17, 15, 7 }); break;
                    case Icon24.Close: line(new float[] { 6, 6, 18, 18 }); line(new float[] { 18, 6, 6, 18 }); break;
                    case Icon24.Tune:
                        line(new float[] { 4, 8, 13, 8 }); line(new float[] { 19, 8, 20, 8 }); g.DrawEllipse(pen, 13, 5, 6, 6);
                        line(new float[] { 4, 16, 5, 16 }); line(new float[] { 11, 16, 20, 16 }); g.DrawEllipse(pen, 5, 13, 6, 6); break;
                    case Icon24.Trash: line(new float[] { 4, 7, 20, 7 }); line(new float[] { 9, 7, 9, 4, 15, 4, 15, 7 }); line(new float[] { 6, 7, 7, 20, 17, 20, 18, 7 }); break;
                }
            }
            g.Restore(state);
        }
    }
}
