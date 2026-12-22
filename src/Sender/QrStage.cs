using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ZXing.Common;

namespace Kvanity
{
    /// <summary>Shows one or more codes, each as large as whole-pixel scaling allows, always black on white.</summary>
    internal sealed class QrView : Control
    {
        private IList<BitMatrix> _codes = new BitMatrix[0];
        private readonly List<Bitmap> _bmps = new List<Bitmap>();
        private int _cols = 1, _rows = 1;
        public bool Rounded;

        public QrView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; AccessibleRole = AccessibleRole.Graphic; AccessibleName = "QR code";
        }

        public void Show(IList<BitMatrix> codes) { _codes = codes; Redraw(); }

        private void Clear()
        {
            foreach (var b in _bmps) b.Dispose();
            _bmps.Clear();
        }

        private void Redraw()
        {
            Clear();
            // The arrangement that leaves the most room for each code
            int size = 0;
            for (int c = 1; c <= _codes.Count; c++)
            {
                int r = (_codes.Count + c - 1) / c, s = Math.Min(Width / c, Height / r);
                if (s > size) { size = s; _cols = c; _rows = r; }
            }
            if (size > 20) foreach (var m in _codes) _bmps.Add(QrRenderer.Render(m, size));
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e) { Redraw(); base.OnSizeChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Rounded)
            {
                g.Clear(Surface.Of(this));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Ui.Fill(g, new RectangleF(0, 0, Width, Height), Ui.S(10), Color.White);
                g.SmoothingMode = SmoothingMode.None;
            }
            else g.Clear(Color.White);
            for (int i = 0; i < _bmps.Count; i++)
            {
                int x = Width * (i % _cols) / _cols, y = Height * (i / _cols) / _rows;
                g.DrawImageUnscaled(_bmps[i], x + (Width / _cols - _bmps[i].Width) / 2, y + (Height / _rows - _bmps[i].Height) / 2);
            }
        }

        protected override void Dispose(bool d) { if (d) Clear(); base.Dispose(d); }
    }

    /// <summary>What to do, shown where the code will appear.</summary>
    internal sealed class Steps : Control
    {
        private static readonly (string Title, string Text)[] Items =
        {
            ("Open Kvanity Receiver on the other PC", "Its camera starts by itself."),
            ("Point that camera at this screen", "Fit the whole screen in the picture, without glare."),
            ("Start sending", "Codes repeat in a loop, so anything missed is picked up next time round."),
        };

        public Steps()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = string.Join(" ", Array.ConvertAll(Items, i => i.Title + ". " + i.Text));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(Surface.Of(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Font head = Ui.F(24, true), title = Ui.F(16, true), text = Ui.F(14);
            int w = Math.Min(Width - Ui.S(48), Ui.S(440)), x = (Width - w) / 2, num = Ui.S(34), tx = x + num + Ui.S(16), tw = w - num - Ui.S(16);

            int total = Ui.S(72) + Ui.S(22) + head.Height + Ui.S(26);
            foreach (var i in Items) total += title.Height + Ui.S(3) + Ui.Measure(i.Text, text, tw).Height + Ui.S(22);
            int y = Math.Max(Ui.S(8), (Height - total) / 2);

            Ui.Logo(g, new RectangleF(x, y, Ui.S(72), Ui.S(72))); y += Ui.S(72) + Ui.S(22);
            Ui.Text(g, "Send without a network", head, new Rectangle(x, y, w, head.Height), p.Text); y += head.Height + Ui.S(26);
            for (int k = 0; k < Items.Length; k++)
            {
                Ui.Fill(g, new RectangleF(x, y, num, num), Ui.S(8), p.AccentSoft);
                Ui.Text(g, (k + 1).ToString(), title, new Rectangle(x, y, num, num), p.AccentText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                Ui.Text(g, Items[k].Title, title, new Rectangle(tx, y, tw, title.Height), p.Text);
                int th = Ui.Measure(Items[k].Text, text, tw).Height;
                Ui.Text(g, Items[k].Text, text, new Rectangle(tx, y + title.Height + Ui.S(3), tw, th), p.Muted, TextFormatFlags.WordBreak);
                y += title.Height + Ui.S(3) + th + Ui.S(22);
            }
        }
    }

    /// <summary>Click to browse; also shows the chosen file.</summary>
    internal sealed class DropZone : Btn
    {
        public string FileName, Detail;
        public bool Dragging;

        public DropZone() : base("Choose a file") { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(Surface.Of(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width, Height);
            Ui.Fill(g, r, Ui.S(8), Dragging ? p.AccentSoft : Hover ? p.Hover : p.Field);
            bool strong = Dragging || Focused && ShowFocusCues;
            Ui.Stroke(g, r, Ui.S(8), strong ? p.AccentText : p.Border, strong ? 2 : 1.4f, FileName == null || Dragging);

            string title = Dragging ? "Drop it here" : FileName ?? "Drop a file here";
            string sub = Dragging ? "" : FileName == null ? "or click to browse. Up to 20 MB, best under 100 KB." : Detail + "\nClick to choose another file.";
            Font ft = Ui.F(16, true), fs = Ui.F(13);
            int ic = Ui.S(40), w = Width - Ui.S(32), sh = Ui.Measure(sub, fs, w).Height;
            int y = (Height - ic - Ui.S(14) - ft.Height - Ui.S(6) - sh) / 2;
            Ui.Icon(g, Icon24.File, new RectangleF((Width - ic) / 2f, y, ic, ic), FileName != null || Dragging ? p.AccentText : p.Muted);
            y += ic + Ui.S(14);
            Ui.Text(g, title, ft, new Rectangle(Ui.S(16), y, w, ft.Height), p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
            Ui.Text(g, sub, fs, new Rectangle(Ui.S(16), y + ft.Height + Ui.S(6), w, sh), p.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
    }

    /// <summary>The codes on the whole screen.</summary>
    internal sealed class FullscreenForm : Form
    {
        private readonly QrView _view = new QrView { Dock = DockStyle.Fill };
        private readonly Label _caption = new Label { Dock = DockStyle.Bottom, TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.White, ForeColor = Color.FromArgb(70, 80, 90), UseMnemonic = false };
        public event Action TogglePause;
        public event Action<int> Faster, CodesPicked;

        public FullscreenForm(Rectangle bounds)
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            BackColor = Color.White;
            TopMost = true;
            ShowInTaskbar = false;
            Text = "Kvanity Sender";
            _caption.Height = Ui.S(44);
            _caption.Font = Ui.F(15);
            Controls.Add(_view);
            Controls.Add(_caption);
            _view.Click += (s, e) => Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            switch (k)
            {
                case Keys.Escape: case Keys.F11: Close(); return true;
                case Keys.Space: TogglePause?.Invoke(); return true;
                case Keys.Add: case Keys.Oemplus: case Keys.Oemplus | Keys.Shift: case Keys.Right: Faster?.Invoke(1); return true;
                case Keys.Subtract: case Keys.OemMinus: case Keys.Left: Faster?.Invoke(-1); return true;
            }
            foreach (int n in new[] { 1, 2, 4, 8 })
                if (k == Keys.D0 + n || k == Keys.NumPad0 + n) { CodesPicked?.Invoke(n); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        public void Show(IList<BitMatrix> codes, string caption)
        {
            _view.Show(codes);
            _caption.Text = caption + "      Esc  close      Space  pause      Left / Right  speed      1 2 4 8  codes at once";
        }
    }
}
