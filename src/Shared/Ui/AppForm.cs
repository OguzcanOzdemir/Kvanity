using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Kvanity
{
    /// <summary>Window frame shared by both apps: header with logo and theme menu, banner, toast, theming.</summary>
    internal abstract class AppForm : Form
    {
        protected readonly Banner Notice = new Banner();
        private readonly Toast _toast = new Toast();
        private readonly Btn _theme = new Btn("Theme", Icon24.Theme, BtnKind.Ghost);
        private bool _inLayout;

        protected AppForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = Brand.Name + " " + Brand.Version;
            Font = Ui.F(13.5);
            KeyPreview = true;
            using (var s = typeof(AppForm).Assembly.GetManifestResourceStream("app.ico")) if (s != null) Icon = new Icon(s);

            var area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(Ui.S(880), area.Width), Math.Min(Ui.S(620), area.Height));
            Size = new Size(Math.Min(Ui.S(1100), area.Width), Math.Min(Ui.S(760), area.Height));
            StartPosition = FormStartPosition.CenterScreen;

            _theme.Click += (s, e) => Menus.Show(_theme, new[]
            {
                (ThemeMode.Auto, "Match Windows"), (ThemeMode.Light, "Light"), (ThemeMode.Dark, "Dark"), (ThemeMode.Midnight, "Midnight"),
            }.Select(t => new MenuEntry { Text = t.Item2, Checked = Theme.Mode == t.Item1, Run = () => Theme.Set(t.Item1) }).ToList(), true);
            Theme.Changed += OnThemeChanged;
        }

        /// <summary>Call at the end of the constructor, so the header comes last in the tab order.</summary>
        protected void Finish(params Control[] body)
        {
            Controls.Add(Notice);
            Controls.AddRange(body);
            Controls.Add(_theme);
            Controls.Add(_toast);
            int i = 0;
            foreach (Control c in Controls) c.TabIndex = i++;
            ApplyTheme();
        }

        protected void Say(string text) => _toast.Say(text);

        protected abstract void LayoutBody(Rectangle r);

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (_inLayout || _theme.Parent == null || WindowState == FormWindowState.Minimized) return;
            _inLayout = true;
            try
            {
                int pad = Ui.S(20), y = Ui.S(68);
                _theme.SetBounds(ClientSize.Width - pad - _theme.PreferredWidth, Ui.S(16), _theme.PreferredWidth, Ui.S(36));
                if (Notice.Visible)
                {
                    int w = ClientSize.Width - pad * 2, h = Notice.Arrange(w);
                    Notice.SetBounds(pad, y, w, h);
                    y += h + Ui.S(14);
                }
                LayoutBody(new Rectangle(pad, y, ClientSize.Width - pad * 2, ClientSize.Height - y - pad));
            }
            finally { _inLayout = false; }
        }

        protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Theme.P.Window);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Ui.Logo(g, new RectangleF(Ui.S(20), Ui.S(16), Ui.S(36), Ui.S(36)));
            var f = Ui.F(19, true);
            Ui.Text(g, Brand.Name, f, new Rectangle(Ui.S(68), Ui.S(16), Ui.S(400), Ui.S(36)), Theme.P.Text);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitleBar(Handle, Theme.P.Dark);
        }

        private void OnThemeChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke((Action)ApplyTheme); } catch { } }
            else ApplyTheme();
        }

        protected virtual void ApplyTheme()
        {
            BackColor = Theme.P.Window;
            if (IsHandleCreated) Native.DarkTitleBar(Handle, Theme.P.Dark);
            foreach (Control c in Controls) Restyle(c);
            Invalidate(true);
        }

        private static void Restyle(Control c)
        {
            if (c is Field f) f.ApplyTheme();
            foreach (Control k in c.Controls) Restyle(k);
        }

        protected void Post(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Theme.Changed -= OnThemeChanged;
            base.Dispose(disposing);
        }
    }
}
