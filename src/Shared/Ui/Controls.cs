using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Kvanity
{
    internal enum BtnKind { Primary, Secondary, Ghost }
    internal enum Ink { Text, Muted, Accent, Good, Warn, Bad }

    internal static class Surface
    {
        public static Color Of(Control c)
        {
            for (var p = c.Parent; p != null; p = p.Parent) if (p is Card) return Theme.P.Card;
            return Theme.P.Window;
        }

        public static Color Color(this Ink i)
        {
            var p = Theme.P;
            switch (i)
            {
                case Ink.Muted: return p.Muted;
                case Ink.Accent: return p.AccentText;
                case Ink.Good: return p.Good;
                case Ink.Warn: return p.Warn;
                case Ink.Bad: return p.Bad;
                default: return p.Text;
            }
        }
    }

    internal sealed class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Surface.Of(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width, Height);
            Ui.Fill(g, r, Ui.S(12), Theme.P.Card);
            Ui.Stroke(g, r, Ui.S(12), Theme.P.Border);
        }
    }

    /// <summary>Wrapping text in a theme colour.</summary>
    internal sealed class Lbl : Control
    {
        private Ink _ink;
        private readonly double _px;
        private readonly bool _strong;
        public bool Single;

        public Lbl(string text, double px = 13, Ink ink = Ink.Text, bool strong = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            _px = px; _ink = ink; _strong = strong;
            Text = text;
        }

        public Font TextFont => Ui.F(_px, _strong);
        public Ink Ink { get => _ink; set { if (_ink != value) { _ink = value; Invalidate(); } } }
        public int HeightFor(int width) => string.IsNullOrEmpty(Text) ? 0 : Single ? TextFont.Height : Ui.Measure(Text, TextFont, width).Height;

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface.Of(this));
            var f = TextFormatFlags.Left;
            f |= Single ? TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis : TextFormatFlags.WordBreak;
            Ui.Text(e.Graphics, Text, TextFont, ClientRectangle, _ink.Color(), f);
        }
    }

    /// <summary>A real Button (keyboard, screen readers) with its own look.</summary>
    internal class Btn : Button
    {
        protected bool Hover, Down;
        private Icon24 _icon;
        public BtnKind Kind;
        public double Px = 13.5;

        public Btn(string text, Icon24 icon = Icon24.None, BtnKind kind = BtnKind.Secondary)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Kind = kind; _icon = icon; Text = text;
        }

        public Icon24 Glyph { get => _icon; set { if (_icon != value) { _icon = value; Invalidate(); } } }

        public virtual int PreferredWidth =>
            Ui.Measure(Text, Ui.F(Px, true)).Width + Ui.S(28) + (_icon == Icon24.None ? 0 : Ui.S(string.IsNullOrEmpty(Text) ? 0 : 24));

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = Down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected Color PaintShell(Graphics g)
        {
            var p = Theme.P;
            var surface = Surface.Of(this);
            g.Clear(surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width, Height);
            float rad = Ui.S(8);
            Color ink;
            if (!Enabled)
            {
                if (Kind != BtnKind.Ghost) Ui.Fill(g, r, rad, p.Hover);
                ink = Theme.Mix(p.Muted, surface, 0.35);
            }
            else if (Kind == BtnKind.Primary)
            {
                Ui.Fill(g, r, rad, Hover ? p.AccentHover : p.Accent);
                ink = p.OnAccent;
            }
            else
            {
                Color fill = Down ? p.Border : Hover ? p.Hover : Kind == BtnKind.Ghost ? surface : p.Field;
                Ui.Fill(g, r, rad, fill);
                if (Kind == BtnKind.Secondary) Ui.Stroke(g, r, rad, p.Border);
                ink = p.Text;
            }
            if (Focused && ShowFocusCues)
            {
                Ui.Stroke(g, r, rad, p.Text, 2);
                Ui.Stroke(g, new RectangleF(Ui.S(2), Ui.S(2), Width - Ui.S(4), Height - Ui.S(4)), rad - Ui.S(2), surface, 1);
            }
            return ink;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var ink = PaintShell(g);
            var f = Ui.F(Px, true);
            int ic = _icon == Icon24.None ? 0 : Ui.S(17), gap = ic > 0 && Text.Length > 0 ? Ui.S(8) : 0;
            int tw = Math.Min(Ui.Measure(Text, f).Width, Width - ic - gap - Ui.S(12));
            int x = (Width - ic - gap - tw) / 2;
            if (ic > 0) Ui.Icon(g, _icon, new RectangleF(x, (Height - ic) / 2f, ic, ic), ink);
            Ui.Text(g, Text, f, new Rectangle(x + ic + gap, 0, tw + Ui.S(4), Height), ink);
        }
    }

    internal sealed class MenuEntry
    {
        public string Text;
        public bool Checked;
        public Action Run;
        public static readonly MenuEntry Separator = new MenuEntry();
    }

    internal static class Menus
    {
        private sealed class Renderer : ToolStripProfessionalRenderer
        {
            public Renderer() : base(new ProfessionalColorTable { UseSystemColors = false }) { RoundedEdges = false; }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.P.Card);
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var pen = new Pen(Theme.P.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Ui.Fill(e.Graphics, new RectangleF(Ui.S(4), 1, e.Item.Width - Ui.S(8), e.Item.Height - 2), Ui.S(6), Theme.P.Hover);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                int s = Ui.S(15);
                Ui.Icon(e.Graphics, Icon24.Check, new RectangleF(Ui.S(9), (e.Item.Height - s) / 2f, s, s), Theme.P.AccentText);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                Ui.Text(e.Graphics, e.Text, e.TextFont, new Rectangle(Ui.S(32), 0, e.Item.Width - Ui.S(36), e.Item.Height), Theme.P.Text);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (var pen = new Pen(Theme.P.Border)) e.Graphics.DrawLine(pen, Ui.S(8), e.Item.Height / 2, e.Item.Width - Ui.S(8), e.Item.Height / 2);
            }
        }

        public static void Show(Control owner, IEnumerable<MenuEntry> entries, bool alignRight)
        {
            var m = new ContextMenuStrip { Renderer = new Renderer(), Font = Ui.F(13.5), ShowImageMargin = true, Padding = new Padding(0, Ui.S(4), 0, Ui.S(4)) };
            int widest = 0;
            foreach (var e in entries)
            {
                if (e == MenuEntry.Separator) { m.Items.Add(new ToolStripSeparator()); continue; }
                var run = e.Run;
                m.Items.Add(new ToolStripMenuItem(e.Text.Replace("&", "&&"), null, (s, a) => run()) { Checked = e.Checked });
                widest = Math.Max(widest, Ui.Measure(e.Text, m.Font).Width);
            }
            int width = Math.Max(owner.Width, widest + Ui.S(52));
            foreach (ToolStripItem i in m.Items) { i.AutoSize = false; i.Size = new Size(width - 2, i is ToolStripSeparator ? Ui.S(9) : Ui.S(32)); }
            m.Closed += (s, e) => owner.BeginInvoke((Action)m.Dispose);
            m.Show(owner, new Point(alignRight ? owner.Width : 0, owner.Height + Ui.S(3)),
                alignRight ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.BelowRight);
        }
    }

    internal sealed class Dropdown : Btn
    {
        private readonly List<object> _items = new List<object>();
        private int _index = -1;
        private readonly string _label;
        /// <summary>Raised only when the person picks something.</summary>
        public event Action Picked;

        public Dropdown(string label) : base("") { _label = label; AccessibleName = label; AccessibleRole = AccessibleRole.ComboBox; }

        public IReadOnlyList<object> Items => _items;
        public object SelectedItem => _index >= 0 && _index < _items.Count ? _items[_index] : null;

        public void SetItems(IEnumerable<object> items, int index = -1)
        {
            _items.Clear();
            _items.AddRange(items);
            SelectedIndex = index;
        }

        public int SelectedIndex
        {
            get => _index;
            set
            {
                _index = value >= 0 && value < _items.Count ? value : -1;
                Text = SelectedItem?.ToString() ?? "";
                AccessibleName = _label + ": " + Text;
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_items.Count == 0) return;
            Menus.Show(this, _items.Select((o, i) => new MenuEntry
            {
                Text = o.ToString(), Checked = i == _index, Run = () => { SelectedIndex = i; Picked?.Invoke(); },
            }).ToList(), false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var ink = PaintShell(e.Graphics);
            int s = Ui.S(15);
            Ui.Text(e.Graphics, Text.Length == 0 ? "None" : Text, Ui.F(Px), new Rectangle(Ui.S(12), 0, Width - Ui.S(40), Height), ink);
            Ui.Icon(e.Graphics, Icon24.Chevron, new RectangleF(Width - Ui.S(26), (Height - s) / 2f, s, s), Enabled ? Theme.P.Muted : ink);
        }
    }

    /// <summary>A row of radio buttons drawn as one control.</summary>
    internal sealed class Segmented : Panel
    {
        private sealed class Seg : RadioButton
        {
            private bool _hover;
            public Icon24 Glyph;

            public Seg()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Appearance = Appearance.Button; UseMnemonic = false; Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; var p = Theme.P;
                g.Clear(p.Hover);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(0, 0, Width, Height);
                if (Checked)
                {
                    Ui.Fill(g, r, Ui.S(6), p.Dark ? Theme.Mix(p.Hover, p.Text, 0.16) : p.Card);
                    if (!p.Dark) Ui.Stroke(g, r, Ui.S(6), p.Border);
                }
                if (Focused && ShowFocusCues) Ui.Stroke(g, r, Ui.S(6), p.Text, 2);
                var ink = Checked || _hover ? p.Text : p.Muted;
                var f = Ui.F(13.5, true);
                int ic = Glyph == Icon24.None ? 0 : Ui.S(16), gap = ic > 0 ? Ui.S(7) : 0;
                int tw = Math.Min(Ui.Measure(Text, f).Width, Width - ic - gap - Ui.S(6));
                int x = (Width - ic - gap - tw) / 2;
                if (ic > 0) Ui.Icon(g, Glyph, new RectangleF(x, (Height - ic) / 2f, ic, ic), Checked ? p.AccentText : ink);
                Ui.Text(g, Text, f, new Rectangle(x + ic + gap, 0, tw + Ui.S(4), Height), ink);
            }
        }

        private readonly Seg[] _segs;
        private bool _quiet;
        public event Action Picked;

        public Segmented(string label, string[] items, Icon24[] icons = null)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleName = label; AccessibleRole = AccessibleRole.Grouping;
            _segs = items.Select((t, i) => new Seg { Text = t, Glyph = icons?[i] ?? Icon24.None, TabStop = i == 0 }).ToArray();
            foreach (var s in _segs)
            {
                s.CheckedChanged += (o, e) => { s.Invalidate(); if (s.Checked && !_quiet) Picked?.Invoke(); };
                Controls.Add(s);
            }
        }

        public int SelectedIndex
        {
            get => Array.FindIndex(_segs, s => s.Checked);
            set
            {
                _quiet = true;
                for (int i = 0; i < _segs.Length; i++) _segs[i].Checked = i == value;
                if (value < 0) _segs[0].TabStop = true;
                _quiet = false;
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int pad = Ui.S(3), w = Width - pad * 2;
            for (int i = 0; _segs != null && i < _segs.Length; i++)
            {
                int a = pad + w * i / _segs.Length, b = pad + w * (i + 1) / _segs.Length;
                _segs[i].SetBounds(a, pad, b - a, Height - pad * 2);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface.Of(this));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.Fill(e.Graphics, new RectangleF(0, 0, Width, Height), Ui.S(8), Theme.P.Hover);
        }
    }

    internal sealed class Slider : Control
    {
        private int _value;
        private readonly int _min, _max;
        public event Action Changed;

        public Slider(string label, int min, int max)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            _min = min; _max = max; _value = min;
            TabStop = true; AccessibleName = label; AccessibleRole = AccessibleRole.Slider; Cursor = Cursors.Hand;
        }

        public int Value
        {
            get => _value;
            set
            {
                int v = Math.Max(_min, Math.Min(_max, value));
                if (v == _value) return;
                _value = v;
                AccessibleDescription = v.ToString();
                Invalidate();
                Changed?.Invoke();
            }
        }

        private int Knob => Ui.S(18);
        private void FromMouse(int x) => Value = _min + (int)Math.Round((x - Knob / 2.0) / Math.Max(1, Width - Knob) * (_max - _min));

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) FromMouse(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) FromMouse(e.X); base.OnMouseMove(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value--;
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value++;
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(Surface.Of(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Ui.S(4), y = (Height - h) / 2f, x = (Width - Knob) * (_value - _min) / (float)(_max - _min);
            Ui.Fill(g, new RectangleF(Knob / 2f, y, Width - Knob, h), h / 2, p.Border);
            Ui.Fill(g, new RectangleF(Knob / 2f, y, x, h), h / 2, p.Accent);
            var k = new RectangleF(x, (Height - Knob) / 2f, Knob, Knob);
            Ui.Fill(g, k, Knob, p.Accent);
            k.Inflate(-Ui.S(5), -Ui.S(5));
            Ui.Fill(g, k, Knob, p.OnAccent);
            if (Focused && ShowFocusCues) Ui.Stroke(g, new RectangleF(x, (Height - Knob) / 2f, Knob, Knob), Knob, p.Text, 2);
        }
    }

    /// <summary>Rounded frame around a normal TextBox.</summary>
    internal sealed class Field : Panel
    {
        public readonly TextBox Box;

        public Field(string label, bool multiline, bool readOnly = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box = new TextBox
            {
                BorderStyle = BorderStyle.None, Multiline = multiline, ReadOnly = readOnly, MaxLength = 0, Font = Ui.F(14), AccessibleName = label,
                ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, WordWrap = true,
            };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            // Multi-line text boxes do not select everything on Ctrl+A by themselves.
            Box.KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.A) { Box.SelectAll(); e.SuppressKeyPress = true; } };
            Box.HandleCreated += (s, e) => Native.DarkScrollBars(Box, Theme.P.Dark);
            Controls.Add(Box);
            Click += (s, e) => Box.Focus();
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            Box.BackColor = Theme.P.Field;
            Box.ForeColor = Theme.P.Text;
            Native.DarkScrollBars(Box, Theme.P.Dark);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Box == null) return;
            int px = Ui.S(12), py = Ui.S(10);
            if (Box.Multiline) Box.SetBounds(px, py, Width - px - Ui.S(4), Height - py * 2);
            else Box.SetBounds(px, (Height - Box.PreferredHeight) / 2, Width - px * 2, Box.PreferredHeight);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(Surface.Of(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width, Height);
            Ui.Fill(g, r, Ui.S(8), p.Field);
            bool focus = Box.Focused && !Box.ReadOnly;
            Ui.Stroke(g, r, Ui.S(8), focus ? p.AccentText : p.Border, focus ? 2 : 1);
        }
    }

    /// <summary>One square per code, lit when it has arrived. Codes share squares when there are too many to draw.</summary>
    internal sealed class ModuleGrid : Control
    {
        private bool[] _on = new bool[0];

        public ModuleGrid()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = "Progress";
        }

        public void SetState(bool[] on)
        {
            on = on ?? new bool[0];
            if (on.SequenceEqual(_on)) return;
            _on = on;
            AccessibleDescription = on.Count(b => b) + " of " + on.Length;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(Surface.Of(this));
            int n = _on.Length;
            if (n == 0 || Width < 8 || Height < 8) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cell = Ui.S(30), min = Ui.S(5);
            while (cell > min && (long)(Width / cell) * (Height / cell) < n) cell--;
            int cols = Math.Max(1, Width / cell), room = cols * Math.Max(1, Height / cell), shown = Math.Min(n, room);
            float gap = Math.Max(1f, cell * 0.14f);
            for (int i = 0; i < shown; i++)
            {
                int a = (int)((long)n * i / shown), b = Math.Max(a + 1, (int)((long)n * (i + 1) / shown)), have = 0;
                for (int k = a; k < b; k++) if (_on[k]) have++;
                Ui.Fill(g, new RectangleF(i % cols * cell, i / cols * cell, cell - gap, cell - gap), cell * 0.2f,
                    Theme.Mix(p.Border, p.AccentText, have / (double)(b - a)));
            }
        }
    }

    internal sealed class Bar : Control
    {
        private double _value;
        public Bar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = "Loop progress";
        }

        public double Value { get => _value; set { _value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface.Of(this));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.Fill(e.Graphics, new RectangleF(0, 0, Width, Height), Height / 2f, Theme.P.Border);
            if (_value > 0) Ui.Fill(e.Graphics, new RectangleF(0, 0, Math.Max(Height, (float)(Width * _value)), Height), Height / 2f, Theme.P.AccentText);
        }
    }

    /// <summary>A message inside the window, with what to do about it.</summary>
    internal sealed class Banner : Panel
    {
        private readonly Lbl _title = new Lbl("", 14, Ink.Text, true) { Single = true }, _text = new Lbl("", 13, Ink.Muted);
        private readonly List<Btn> _buttons = new List<Btn>();

        public Banner()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Visible = false;
            Controls.Add(_title); Controls.Add(_text);
        }

        public void Open(string title, string text, params (string Text, Action Run)[] actions)
        {
            _title.Text = title; _text.Text = text;
            foreach (var b in _buttons) { Controls.Remove(b); b.Dispose(); }
            _buttons.Clear();
            foreach (var a in actions.Concat(new[] { (Text: "Dismiss", Run: (Action)null) }))
            {
                var b = new Btn(a.Text, Icon24.None, a.Run == null ? BtnKind.Ghost : BtnKind.Secondary) { Px = 13 };
                b.Click += (s, e) => { Visible = false; a.Run?.Invoke(); };
                _buttons.Add(b);
                Controls.Add(b);
            }
            Visible = true;
            Parent?.PerformLayout();
        }

        /// <summary>Lays itself out in the width given and returns the height it needs.</summary>
        public int Arrange(int width)
        {
            int left = Ui.S(48), y = Ui.S(12), w = width - left - Ui.S(16);
            _title.SetBounds(left, y, w, _title.TextFont.Height); y += _title.Height + Ui.S(3);
            _text.SetBounds(left, y, w, _text.HeightFor(w)); y += _text.Height + Ui.S(10);
            int x = left;
            foreach (var b in _buttons) { b.SetBounds(x, y, b.PreferredWidth, Ui.S(32)); x += b.Width + Ui.S(8); }
            return y + Ui.S(32) + Ui.S(12);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.P.Window);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.Stroke(g, new RectangleF(0, 0, Width, Height), Ui.S(10), Theme.P.Warn, 1.5f);
            Ui.Icon(g, Icon24.Warning, new RectangleF(Ui.S(16), Ui.S(12), Ui.S(21), Ui.S(21)), Theme.P.Warn);
        }
    }

    /// <summary>Short confirmation that goes away by itself.</summary>
    internal sealed class Toast : Control
    {
        private readonly Timer _timer = new Timer { Interval = 2600 };

        public Toast()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; Visible = false; AccessibleRole = AccessibleRole.Alert;
            _timer.Tick += (s, e) => { _timer.Stop(); Visible = false; };
        }

        public void Say(string text)
        {
            Text = text;
            var f = Ui.F(13.5, true);
            Size = new Size(Ui.Measure(text, f).Width + Ui.S(36), Ui.S(40));
            Location = new Point((Parent.ClientSize.Width - Width) / 2, Ui.S(14));
            using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), Ui.S(8))) { var old = Region; Region = new Region(p); old?.Dispose(); }
            Visible = true;
            BringToFront();
            Invalidate();
            _timer.Stop(); _timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.P.Text);
            Ui.Text(e.Graphics, Text, Ui.F(13.5, true), ClientRectangle, Theme.P.Card,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool d) { if (d) _timer.Dispose(); base.Dispose(d); }
    }
}
