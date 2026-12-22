using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace Kvanity
{
    internal sealed class SenderForm : AppForm
    {
        private const int MaxFile = 20 * 1024 * 1024;

        private sealed class Option
        {
            public string Label; public int Value;
            public override string ToString() => Label;
        }

        private static readonly Option[] Densities =
        {
            new Option { Label = "Very low, for weak cameras", Value = 80 },
            new Option { Label = "Low", Value = 160 },
            new Option { Label = "Medium", Value = 300 },
            new Option { Label = "High", Value = 500 },
            new Option { Label = "Very high, for sharp cameras", Value = 800 },
        };

        private static readonly Option[] Corrections =
        {
            new Option { Label = "Low (7%)" }, new Option { Label = "Medium (15%)" }, new Option { Label = "High (25%)" }, new Option { Label = "Very high (30%)" },
        };

        // Density index, error correction index, codes per second
        private static readonly (int Density, int Ecc, int Fps)[] Presets = { (1, 1, 3), (2, 1, 4), (3, 1, 8) };

        // Compose
        private readonly Card _left = new Card(), _right = new Card();
        private readonly Segmented _mode = new Segmented("What to send", new[] { "Text", "File" }, new[] { Icon24.Text, Icon24.File });
        private readonly Field _text = new Field("Text to send", true);
        private readonly DropZone _drop = new DropZone();
        private readonly Lbl _speedTitle = new Lbl("Speed", 13.5, Ink.Text, true) { Single = true };
        private readonly Segmented _preset = new Segmented("Speed", new[] { "Reliable", "Balanced", "Fast" });
        private static readonly int[] CodeCounts = { 1, 2, 4, 8 };
        private readonly Lbl _countTitle = new Lbl("Codes at once", 13.5, Ink.Text, true) { Single = true };
        private readonly Segmented _count = new Segmented("Codes at once", new[] { "1", "2", "4", "8" });
        private readonly Btn _tune = new Btn("Fine-tune", Icon24.Tune, BtnKind.Ghost) { Px = 13 };
        private readonly Lbl _densityTitle = new Lbl("Data per code", 13, Ink.Muted) { Single = true }, _eccTitle = new Lbl("Error correction", 13, Ink.Muted) { Single = true };
        private readonly Dropdown _density = new Dropdown("Data per code"), _ecc = new Dropdown("Error correction");
        private readonly Lbl _fpsTitle = new Lbl("", 13, Ink.Muted) { Single = true };
        private readonly Slider _fps = new Slider("Codes per second", 1, 20);
        private readonly Lbl _estimate = new Lbl("", 13, Ink.Muted);
        private readonly Btn _start = new Btn("Start sending", Icon24.Play, BtnKind.Primary) { Px = 15 };

        // Sending
        private readonly Lbl _sendTitle = new Lbl("", 18, Ink.Text, true) { Single = true }, _sendInfo = new Lbl("", 13.5, Ink.Muted);
        private readonly Lbl _onlyTitle = new Lbl("Send only missing codes", 13.5, Ink.Text, true) { Single = true };
        private readonly Lbl _onlyHelp = new Lbl("Type the numbers Kvanity Receiver lists, such as 3, 7, 10-12. Leave empty to send all.", 13, Ink.Muted);
        private readonly Field _only = new Field("Missing codes", false);
        private readonly Lbl _keep = new Lbl("Keep this running until Kvanity Receiver shows Received.", 13.5);
        private readonly Btn _stop = new Btn("Stop sending", Icon24.Stop) { Px = 15 };

        // Stage
        private readonly Steps _steps = new Steps();
        private readonly QrView _qr = new QrView { Rounded = true };
        private readonly Bar _bar = new Bar();
        private readonly Lbl _caption = new Lbl("", 14, Ink.Text, true) { Single = true };
        private readonly Btn _pause = new Btn("Pause", Icon24.Pause), _full = new Btn("Full screen", Icon24.Expand);

        private readonly Timer _timer = new Timer(), _measure = new Timer { Interval = 250 };
        private bool _advanced, _quiet, _paused;

        private byte[] _fileData;
        private string _fileName;
        private int _packedLength;          // size after compression, for the estimate
        private int _measureRun;

        private OutgoingPacket _packet;
        private List<int> _cycle;
        private int _cyclePos, _round;
        private readonly Random _random = new Random();
        private BitMatrix[] _shown;         // what is on screen now
        private string _shownWhat;
        private ErrorCorrectionLevel _level = ErrorCorrectionLevel.M;
        private FullscreenForm _fullscreen;

        private bool Sending => _packet != null;
        private bool FileMode => _mode.SelectedIndex == 1;

        public SenderForm(string openPath)
        {
            _left.Controls.AddRange(new Control[] { _mode, _text, _drop, _speedTitle, _preset, _tune, _countTitle, _count, _densityTitle, _density, _eccTitle, _ecc,
                _sendTitle, _sendInfo, _fpsTitle, _fps, _onlyTitle, _onlyHelp, _only, _keep, _estimate, _start, _stop });
            _right.Controls.AddRange(new Control[] { _steps, _qr, _caption, _bar, _pause, _full });
            int t = 0;
            foreach (Control c in _left.Controls) c.TabIndex = t++;

            _mode.SelectedIndex = 0;
            _density.SetItems(Densities, Settings.GetInt("density", 2, 0, Densities.Length - 1));
            _ecc.SetItems(Corrections, Settings.GetInt("correction", 1, 0, Corrections.Length - 1));
            _count.SelectedIndex = Settings.GetInt("codes", 2, 0, CodeCounts.Length - 1);
            _fps.Value = Settings.GetInt("speed", 4, 1, 20);
            MatchPreset();
            _advanced = _preset.SelectedIndex < 0;

            _mode.Picked += () => { Arrange(); Measure(); if (!FileMode) _text.Box.Focus(); };
            _text.Box.TextChanged += (s, e) => { _start.Enabled = false; _measure.Stop(); _measure.Start(); };
            _measure.Tick += (s, e) => Measure();
            _drop.Click += (s, e) => PickFile();
            _preset.Picked += () =>
            {
                var p = Presets[_preset.SelectedIndex];
                _quiet = true;
                _density.SelectedIndex = p.Density; _ecc.SelectedIndex = p.Ecc; _fps.Value = p.Fps;
                _quiet = false;
                OptionsChanged();
            };
            _tune.Click += (s, e) => { _advanced = !_advanced; Arrange(); };
            _density.Picked += OptionsChanged;
            _count.Picked += CountChanged;
            _ecc.Picked += OptionsChanged;
            _fps.Changed += () => { if (!_quiet) OptionsChanged(); };
            _only.Box.TextChanged += (s, e) => { RebuildCycle(); UpdateSending(); };
            _start.Click += (s, e) => StartSending();
            _stop.Click += (s, e) => StopSending();
            _pause.Click += (s, e) => TogglePause();
            _full.Click += (s, e) => ToggleFullscreen();
            _timer.Tick += (s, e) => ShowNextFrame();

            AllowDrop = true;
            DragEnter += (s, e) => { if (!Sending && DroppedFile(e.Data) != null) { e.Effect = DragDropEffects.Copy; _mode.SelectedIndex = 1; _drop.Dragging = true; Arrange(); _drop.Invalidate(); } };
            DragLeave += (s, e) => { _drop.Dragging = false; _drop.Invalidate(); };
            DragDrop += (s, e) => { _drop.Dragging = false; _drop.Invalidate(); var f = DroppedFile(e.Data); if (f != null) LoadFile(f); };

            Finish(_left, _right);
            Arrange();
            Measure();
            Shown += (s, e) => { if (openPath != null) LoadFile(openPath); else _text.Box.Focus(); };
        }

        // ---------------------------------------------------------------- layout

        private void Arrange()
        {
            bool c = !Sending;
            _mode.Visible = _speedTitle.Visible = _preset.Visible = _tune.Visible = _estimate.Visible = _start.Visible = c;
            _text.Visible = c && !FileMode;
            _drop.Visible = c && FileMode;
            _densityTitle.Visible = _density.Visible = _eccTitle.Visible = _ecc.Visible = c && _advanced;
            _fpsTitle.Visible = _fps.Visible = !c || _advanced;
            _sendTitle.Visible = _sendInfo.Visible = _keep.Visible = _stop.Visible = !c;
            _onlyTitle.Visible = _onlyHelp.Visible = _only.Visible = !c && _packet.Total > 1;
            _steps.Visible = c;
            _qr.Visible = _caption.Visible = _bar.Visible = _pause.Visible = _full.Visible = !c;
            _tune.Text = _advanced ? "Hide options" : "Fine-tune";
            PerformLayout();
        }

        private void CountChanged()
        {
            OptionsChanged();
            if (!Sending) return;
            // Show the change even while paused
            _shown = null;
            ShowNextFrame();
        }

        protected override void LayoutBody(Rectangle r)
        {
            int gap = Ui.S(16), lw = Math.Max(Ui.S(340), Math.Min(Ui.S(420), r.Width * 2 / 5));
            _left.SetBounds(r.X, r.Y, lw, r.Height);
            _right.SetBounds(r.X + lw + gap, r.Y, r.Width - lw - gap, r.Height);
            int pad = Ui.S(20), w = lw - pad * 2, h = r.Height;

            if (!Sending)
            {
                _mode.SetBounds(pad, pad, w, Ui.S(38));
                // Everything below the input is stacked upwards from the bottom edge.
                int y = h - pad - Ui.S(46);
                _start.SetBounds(pad, y, w, Ui.S(46));
                int eh = Math.Max(_estimate.HeightFor(w), _estimate.TextFont.Height * 2);
                y -= eh + Ui.S(12);
                _estimate.SetBounds(pad, y, w, eh);
                if (_advanced)
                {
                    int lab = Ui.S(126);
                    y -= Ui.S(14) + Ui.S(28);
                    _fpsTitle.SetBounds(pad, y, lab, Ui.S(28)); _fps.SetBounds(pad + lab, y, w - lab, Ui.S(28));
                    y -= Ui.S(42);
                    _eccTitle.SetBounds(pad, y, lab, Ui.S(34)); _ecc.SetBounds(pad + lab, y, w - lab, Ui.S(34));
                    y -= Ui.S(42);
                    _densityTitle.SetBounds(pad, y, lab, Ui.S(34)); _density.SetBounds(pad + lab, y, w - lab, Ui.S(34));
                }
                y -= Ui.S(12) + Ui.S(38);
                _countTitle.SetBounds(pad, y, Ui.S(126), Ui.S(38)); _count.SetBounds(pad + Ui.S(126), y, w - Ui.S(126), Ui.S(38));
                y -= Ui.S(10) + Ui.S(38);
                _preset.SetBounds(pad, y, w, Ui.S(38));
                y -= Ui.S(36);
                _speedTitle.SetBounds(pad, y, Ui.S(120), Ui.S(30));
                _tune.SetBounds(pad + w - _tune.PreferredWidth, y, _tune.PreferredWidth, Ui.S(30));
                int top = pad + Ui.S(38) + Ui.S(12);
                var input = new Rectangle(pad, top, w, Math.Max(Ui.S(60), y - Ui.S(12) - top));
                _text.Bounds = input;
                _drop.Bounds = input;
            }
            else
            {
                int y = pad;
                _sendTitle.SetBounds(pad, y, w, _sendTitle.TextFont.Height); y += _sendTitle.Height + Ui.S(6);
                _sendInfo.SetBounds(pad, y, w, _sendInfo.HeightFor(w)); y += _sendInfo.Height + Ui.S(26);
                _fpsTitle.SetBounds(pad, y, w, _fpsTitle.TextFont.Height); y += _fpsTitle.Height + Ui.S(6);
                _fps.SetBounds(pad, y, w, Ui.S(28)); y += Ui.S(28) + Ui.S(16);
                _countTitle.SetBounds(pad, y, Ui.S(126), Ui.S(38)); _count.SetBounds(pad + Ui.S(126), y, w - Ui.S(126), Ui.S(38)); y += Ui.S(38) + Ui.S(26);
                _onlyTitle.SetBounds(pad, y, w, _onlyTitle.TextFont.Height); y += _onlyTitle.Height + Ui.S(4);
                _onlyHelp.SetBounds(pad, y, w, _onlyHelp.HeightFor(w)); y += _onlyHelp.Height + Ui.S(10);
                _only.SetBounds(pad, y, w, Ui.S(40));
                int by = h - pad - Ui.S(46);
                _stop.SetBounds(pad, by, w, Ui.S(46));
                int kh = _keep.HeightFor(w);
                _keep.SetBounds(pad, by - Ui.S(14) - kh, w, kh);
            }

            int rw = _right.Width;
            _steps.SetBounds(Ui.S(4), Ui.S(4), rw - Ui.S(8), h - Ui.S(8));
            int bh = Ui.S(36), foot = h - pad - bh;
            _full.SetBounds(rw - pad - _full.PreferredWidth, foot, _full.PreferredWidth, bh);
            int pw = Ui.S(108);
            _pause.SetBounds(_full.Left - Ui.S(8) - pw, foot, pw, bh);
            _caption.SetBounds(pad, foot, _pause.Left - pad - Ui.S(8), bh);
            _bar.SetBounds(pad, foot - Ui.S(18), rw - pad * 2, Ui.S(5));
            _qr.SetBounds(pad, pad, rw - pad * 2, _bar.Top - Ui.S(14) - pad);
        }

        // ---------------------------------------------------------------- what to send

        private static string DroppedFile(IDataObject d)
        {
            try { return d != null && d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 ? f[0] : null; }
            catch { return null; }
        }

        private void PickFile()
        {
            using (var dlg = new OpenFileDialog { Title = "Choose a file to send" })
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadFile(dlg.FileName);
        }

        private void LoadFile(string path)
        {
            if (Sending) return;
            try
            {
                if (Directory.Exists(path)) { Notice.Open("That is a folder", "Kvanity sends one file at a time. Zip the folder and send the zip file."); return; }
                long len = new FileInfo(path).Length;
                if (len > MaxFile) { Notice.Open("That file is too large", $"It is {Util.FormatSize(len)}. The limit is 20 MB, and files under 100 KB work best."); return; }
                _fileData = File.ReadAllBytes(path);
                _fileName = Path.GetFileName(path);
                Notice.Visible = false;
                _drop.FileName = _fileName;
                _drop.Detail = Util.FormatSize(_fileData.Length);
                _drop.AccessibleName = _fileName + ", " + _drop.Detail + ". Choose another file";
                _mode.SelectedIndex = 1;
                Arrange();
                Measure();
                _start.Focus();
            }
            catch (Exception ex) { Notice.Open("Could not open the file", ex.Message); }
        }

        private byte[] Payload() => FileMode ? _fileData : Encoding.UTF8.GetBytes(_text.Box.Text);

        /// <summary>Finds the compressed size in the background, then refreshes the estimate.</summary>
        private async void Measure()
        {
            _measure.Stop();
            int run = ++_measureRun;
            var data = Payload();
            if (data == null || data.Length == 0) { _packedLength = 0; UpdateEstimate(); return; }
            _start.Enabled = false;
            int size = await Task.Run(() => Math.Min(data.Length, Protocol.Deflate(data).Length));
            if (run != _measureRun || IsDisposed) return;
            _packedLength = size;
            UpdateEstimate();
        }

        // ---------------------------------------------------------------- options

        private void MatchPreset() =>
            _preset.SelectedIndex = Array.FindIndex(Presets, p => p.Density == _density.SelectedIndex && p.Ecc == _ecc.SelectedIndex && p.Fps == _fps.Value);

        private void OptionsChanged()
        {
            Settings.Set("density", _density.SelectedIndex);
            Settings.Set("correction", _ecc.SelectedIndex);
            Settings.Set("speed", _fps.Value);
            Settings.Set("codes", _count.SelectedIndex);
            MatchPreset();
            _timer.Interval = Math.Max(30, 1000 / _fps.Value);
            if (Sending) UpdateSending(); else UpdateEstimate();
        }

        /// <summary>
        /// Strong error correction makes the code larger, so the data per code is capped
        /// to keep it below QR version 25 or so, where cameras stop reading it.
        /// </summary>
        private int ChunkSize
        {
            get
            {
                int size = Densities[_density.SelectedIndex].Value;
                size = _ecc.SelectedIndex == 3 ? Math.Min(size, 500) : _ecc.SelectedIndex == 2 ? Math.Min(size, 650) : size;
                return Math.Min(size, MaxChunkFor(Count));
            }
        }

        private int Count => CodeCounts[Math.Max(0, _count.SelectedIndex)];

        /// <summary>
        /// Codes shown together are smaller, so each may hold less. Measured with a simulated 720p camera:
        /// with 4 or 8 codes, 300 bytes each is read reliably and 500 is not.
        /// </summary>
        private static int MaxChunkFor(int count) => count >= 4 ? 300 : count == 2 ? 500 : int.MaxValue;

        private void UpdateFps() => _fpsTitle.Text = _fps.Value + (Count == 1 ? " code" : " screen") + (_fps.Value == 1 ? " a second" : "s a second");

        private double LoopSeconds(int cycle) => Math.Ceiling(cycle / (double)Math.Min(Count, cycle)) / _fps.Value;

        private void UpdateEstimate()
        {
            UpdateFps();
            if (_packedLength == 0)
            {
                _start.Enabled = false;
                _estimate.Ink = Ink.Muted;
                _estimate.Text = FileMode ? "Choose a file to send." : "Type or paste the text to send.";
                return;
            }
            int codes = Math.Max(1, (_packedLength + ChunkSize - 1) / ChunkSize);
            if (codes > Protocol.MaxFrames)
            {
                _start.Enabled = false;
                _estimate.Ink = Ink.Bad;
                _estimate.Text = "Too large for this speed. Choose Fast, or send something smaller.";
                return;
            }
            double secs = LoopSeconds(codes + (codes + 7) / 8);
            _start.Enabled = true;
            _estimate.Ink = secs > 300 ? Ink.Warn : Ink.Muted;
            _estimate.Text = $"{Util.FormatSize(_packedLength)} to send in {Codes(codes)}. One full loop takes about {Duration(secs)}." +
                             (secs > 300 ? " Consider Fast, or something smaller." : "") +
                             (ChunkSize < Densities[_density.SelectedIndex].Value && Count > 1 ? $" Each code holds {ChunkSize} bytes so {Count} stay readable." : "");
        }

        private static string Codes(int n) => n == 1 ? "1 code" : n + " codes";

        private static string Duration(double s)
        {
            if (s < 1.5) return "1 second";
            if (s < 60) return Math.Round(s) + " seconds";
            if (s < 3600) return s < 90 ? "1 minute" : Math.Round(s / 60) + " minutes";
            return (s / 3600).ToString("0.#") + " hours";
        }

        // ---------------------------------------------------------------- sending

        private void StartSending()
        {
            if (Sending) return;
            var data = Payload();
            if (data == null || data.Length == 0) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                _packet = new OutgoingPacket(data, FileMode, FileMode ? _fileName : "", ChunkSize);
            }
            catch (Exception ex) { Notice.Open("Could not start", ex.Message); return; }
            finally { Cursor = Cursors.Default; }

            _level = new[] { ErrorCorrectionLevel.L, ErrorCorrectionLevel.M, ErrorCorrectionLevel.Q, ErrorCorrectionLevel.H }[_ecc.SelectedIndex];
            _round = 1;
            _cyclePos = 0;
            _only.Box.Text = "";
            RebuildCycle();
            _sendTitle.Text = FileMode ? _fileName : "Sending text";
            SetPaused(false);
            UpdateSending();
            Arrange();
            Native.KeepScreenOn(true);
            _timer.Interval = Math.Max(30, 1000 / _fps.Value);
            _shown = null;
            ShowNextFrame();
            _timer.Start();
            _pause.Focus();
            if (Count > 1) ToggleFullscreen();      // several codes need the room
        }

        private void StopSending()
        {
            _timer.Stop();
            _packet = null;
            _cycle = null;
            _fullscreen?.Close();
            _qr.Show(new BitMatrix[0]);
            Native.KeepScreenOn(false);
            UpdateEstimate();
            Arrange();
            _start.Focus();
        }

        private void SetPaused(bool paused)
        {
            _paused = paused;
            _pause.Text = paused ? "Resume" : "Pause";
            _pause.Glyph = paused ? Icon24.Play : Icon24.Pause;
        }

        private void TogglePause()
        {
            if (!Sending) return;
            SetPaused(!_paused);
            _timer.Enabled = !_paused;
            RenderCurrent();
        }

        private void RebuildCycle()
        {
            if (!Sending) return;
            _cycle = _packet.BuildCycle(Protocol.ParseRanges(_only.Box.Text, _packet.Total));
            if (_cyclePos >= _cycle.Count) _cyclePos = 0;
        }

        private void UpdateSending()
        {
            if (!Sending) return;
            UpdateFps();
            int picked = Protocol.ParseRanges(_only.Box.Text, _packet.Total).Count;
            string loop = Duration(LoopSeconds(_cycle.Count));
            _sendInfo.Text = Util.FormatSize(_packet.Header.OriginalLength) + " in " + Codes(_packet.Total) + ". " +
                             (picked > 0 ? $"Showing {picked} of them, " : "One loop takes ") + (picked > 0 ? "one loop takes about " : "about ") + loop + "." +
                             (_packet.Header.ChunkSize > MaxChunkFor(Count) ? $" These codes are too detailed to show {Count} at once. Stop and start again to resize them." : "");
            PerformLayout();
        }

        /// <summary>Takes the next codes from the endless loop and puts them on screen.</summary>
        private void ShowNextFrame()
        {
            if (_packet == null || _cycle == null || _cycle.Count == 0) return;
            int n = Math.Min(Count, _cycle.Count);
            var texts = new string[n];
            var numbers = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (_cyclePos >= _cycle.Count) { _cyclePos = 0; _round++; }
                int index = _cycle[_cyclePos++];
                if (index >= 0) numbers.Add(index);
                // The variant changes every loop (and for each repeated header), so a pattern the camera
                // cannot read is drawn differently the next time.
                texts[i] = _packet.Qr(index, (byte)(_round * 31 + (index < 0 ? _cyclePos : 0)));
            }

            // Places are shuffled round, so a spot with glare never hides the same code every time.
            int shift = n > 1 ? _random.Next(n) : 0;
            var codes = new BitMatrix[n];
            Parallel.For(0, n, i => codes[(i + shift) % n] = QrRenderer.Encode(texts[i], _level));
            _shown = codes;
            _shownWhat = numbers.Count == 0 ? (_packet.Header.IsFile ? "File details" : "Text details")
                : (numbers.Count == 1 ? "Code " : "Codes ") + Protocol.FormatRanges(numbers).Replace(",", ", ") + " of " + _packet.Total;
            RenderCurrent();
        }

        private void RenderCurrent()
        {
            if (_packet == null || _shown == null) return;
            string caption = $"{_shownWhat}, loop {_round}" + (_paused ? ", paused" : "");
            _caption.Text = caption;
            _bar.Value = _cyclePos / (double)_cycle.Count;
            _qr.Show(_shown);
            _fullscreen?.Show(_shown, caption);
        }

        private void ToggleFullscreen()
        {
            if (_fullscreen != null) { _fullscreen.Close(); return; }
            if (!Sending) return;
            _fullscreen = new FullscreenForm(Screen.FromControl(this).Bounds);
            _fullscreen.FormClosed += (s, e) => _fullscreen = null;
            _fullscreen.TogglePause += TogglePause;
            _fullscreen.CodesPicked += n => { _count.SelectedIndex = Array.IndexOf(CodeCounts, n); CountChanged(); };
            _fullscreen.Faster += d => { _fps.Value += d; RenderCurrent(); };
            _fullscreen.Show(this);
            RenderCurrent();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.F11) { ToggleFullscreen(); return true; }
            if (k == (Keys.Control | Keys.Enter) && _start.Visible && _start.Enabled) { StartSending(); return true; }
            if (k == (Keys.Control | Keys.V) && !Sending)
            {
                string f = null;
                try { f = DroppedFile(Clipboard.GetDataObject()); } catch { }
                if (f != null) { LoadFile(f); return true; }
            }
            return base.ProcessCmdKey(ref msg, k);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            Native.KeepScreenOn(false);
            base.OnFormClosed(e);
        }
    }
}
