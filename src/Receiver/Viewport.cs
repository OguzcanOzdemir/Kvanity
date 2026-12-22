using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Kvanity
{
    internal enum ViewState { Off, Opening, Looking, Reading, Problem }

    /// <summary>Camera picture (a plain PictureBox) with the reading state drawn on top.</summary>
    internal sealed class Viewport : PictureBox
    {
        private ViewState _state;
        private string _title = "", _detail = "";

        public Viewport()
        {
            SizeMode = PictureBoxSizeMode.Zoom;
            BackColor = Color.FromArgb(11, 14, 17);
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Camera picture";
        }

        public void SetState(ViewState state, string title, string detail = "")
        {
            if (state == _state && title == _title && detail == _detail) return;
            _state = state; _title = title; _detail = detail;
            AccessibleDescription = title + ". " + detail;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var white = Color.FromArgb(238, 242, 246);
            var soft = Color.FromArgb(165, 177, 189);
            var good = Color.FromArgb(67, 211, 158);
            var warn = Color.FromArgb(255, 197, 61);
            var ink = _state == ViewState.Reading ? good : _state == ViewState.Problem ? warn : white;

            if (Image == null)
            {
                Font ft = Ui.F(18, true), fd = Ui.F(14);
                int ic = Ui.S(48), w = Math.Min(Width - Ui.S(40), Ui.S(420)), dh = _detail.Length == 0 ? 0 : Ui.Measure(_detail, fd, w).Height;
                int y = (Height - ic - Ui.S(16) - ft.Height - Ui.S(8) - dh) / 2;
                Ui.Icon(g, _state == ViewState.Problem ? Icon24.Warning : Icon24.Camera, new RectangleF((Width - ic) / 2f, y, ic, ic), _state == ViewState.Problem ? warn : soft);
                y += ic + Ui.S(16);
                Ui.Text(g, _title, ft, new Rectangle((Width - w) / 2, y, w, ft.Height), white, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                Ui.Text(g, _detail, fd, new Rectangle((Width - w) / 2, y + ft.Height + Ui.S(8), w, dh), soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
            }
            else
            {
                // Aiming brackets
                float zoom = Math.Min(Width / (float)Image.Width, Height / (float)Image.Height) * 0.92f;
                float bw = Image.Width * zoom, bh = Image.Height * zoom, len = bh * 0.12f;
                float x0 = (Width - bw) / 2, y0 = (Height - bh) / 2, x1 = x0 + bw, y1 = y0 + bh;
                using (var under = new Pen(Color.FromArgb(120, 0, 0, 0), Ui.S(6)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var pen = new Pen(ink, Ui.S(3)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    foreach (var p in new[] { under, pen })
                    {
                        g.DrawLines(p, new[] { new PointF(x0, y0 + len), new PointF(x0, y0), new PointF(x0 + len, y0) });
                        g.DrawLines(p, new[] { new PointF(x1 - len, y0), new PointF(x1, y0), new PointF(x1, y0 + len) });
                        g.DrawLines(p, new[] { new PointF(x1, y1 - len), new PointF(x1, y1), new PointF(x1 - len, y1) });
                        g.DrawLines(p, new[] { new PointF(x0 + len, y1), new PointF(x0, y1), new PointF(x0, y1 - len) });
                    }

                // Status, always legible whatever the camera shows
                var f = Ui.F(14, true);
                int dot = Ui.S(9), tw = Math.Min(Ui.Measure(_title, f).Width, Width - Ui.S(80)), pw = tw + dot + Ui.S(38), ph = Ui.S(34);
                int px = (Width - pw) / 2, py = Height - ph - Ui.S(14);
                Ui.Fill(g, new RectangleF(px, py, pw, ph), Ui.S(8), Color.FromArgb(17, 22, 27));
                Ui.Fill(g, new RectangleF(px + Ui.S(14), py + (ph - dot) / 2f, dot, dot), dot, ink);
                Ui.Text(g, _title, f, new Rectangle(px + Ui.S(14) + dot + Ui.S(9), py, tw + Ui.S(6), ph), white);
            }

            // Round the corners by painting the surface over them.
            using (var path = Ui.Round(new RectangleF(0, 0, Width, Height), Ui.S(8)))
            using (var b = new SolidBrush(Surface.Of(this)))
            {
                path.AddRectangle(new RectangleF(-1, -1, Width + 2, Height + 2));
                g.FillPath(b, path);
            }
        }
    }
}
