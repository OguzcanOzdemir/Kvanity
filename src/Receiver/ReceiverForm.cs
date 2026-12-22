using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows.Forms;

namespace Kvanity
{
    /// <summary>Window and transfer state. The camera handling is in ReceiverForm.Camera.cs.</summary>
    internal sealed partial class ReceiverForm : AppForm
    {
        private readonly Card _camCard = new Card(), _progressCard = new Card(), _resultCard = new Card();

        private readonly Viewport _view = new Viewport();
        private readonly Dropdown _camera = new Dropdown("Camera"), _quality = new Dropdown("Resolution");
        private readonly Btn _camButton = new Btn("Start camera", Icon24.Camera, BtnKind.Primary);
        private readonly Dropdown _codes = new Dropdown("Codes to read at once");
        private static readonly int[] CodeLimits = { 8, 4, 2, 1 };
        private readonly Btn _more = new Btn("Options", Icon24.Tune);

        private readonly Lbl _title = new Lbl("", 18, Ink.Text, true) { Single = true }, _info = new Lbl("", 13.5, Ink.Muted);
        private readonly ModuleGrid _grid = new ModuleGrid();
        private readonly Lbl _missingTitle = new Lbl("Still missing", 13, Ink.Muted) { Single = true }, _missing = new Lbl("", 16, Ink.Text, true);
        private readonly Btn _reset = new Btn("Start over", Icon24.Refresh, BtnKind.Ghost) { Px = 13 };

        private readonly Lbl _resultTitle = new Lbl("Received", 14, Ink.Text, true) { Single = true };
        private readonly Lbl _empty = new Lbl("Text and files you receive appear here.", 13.5, Ink.Muted);
        private readonly Dropdown _history = new Dropdown("Received items");
        private readonly Field _content = new Field("Received content", true, true);
        private readonly Btn _copy = new Btn("Copy", Icon24.Copy, BtnKind.Primary), _save = new Btn("Save", Icon24.Save), _saveAs = new Btn("Save as", Icon24.None);

        private readonly Timer _previewTimer = new Timer { Interval = 50 }, _uiTimer = new Timer { Interval = 250 };

        private readonly Receiver _receiver = new Receiver();
        private readonly Dictionary<ReceivedItem, string> _savedTo = new Dictionary<ReceivedItem, string>();
        private readonly HashSet<ReceivedItem> _kept = new HashSet<ReceivedItem>();
        private int MaxCodes => CodeLimits[_codes.SelectedIndex];
        private ReceivedItem _done;          // finished transfer still shown in the progress card
        private int _doneTotal;
        private DateTime _lastQrSeen = DateTime.MinValue, _lastNewFrame = DateTime.MinValue;
        private int _qrCount;

        public ReceiverForm()
        {
            _camCard.Controls.AddRange(new Control[] { _view, _camera, _quality, _more, _codes, _camButton });
            _codes.SetItems(CodeLimits.Select(n => n == 1 ? "1 code at a time" : "Up to " + n + " codes"), Settings.GetInt("codes", 0, 0, CodeLimits.Length - 1));
            _progressCard.Controls.AddRange(new Control[] { _title, _info, _grid, _missingTitle, _missing, _reset });
            _resultCard.Controls.AddRange(new Control[] { _resultTitle, _empty, _history, _content, _copy, _save, _saveAs });

            _camButton.Click += async (s, e) => { if (_camRunning) await StopCamera(); else if (_camera.Items.Count == 0) await RefreshCameras(true); else await StartCamera(); };
            _camera.Picked += async () => { FillQualities(null); await Restart(); };
            _quality.Picked += async () => await Restart();
            _codes.Picked += () =>
            {
                Settings.Set("codes", _codes.SelectedIndex);
                if (_scanner != null) _scanner.MaxCodes = MaxCodes;
            };
            _more.Click += (s, e) => ShowOptions();
            _reset.Click += (s, e) => { _receiver.ResetCurrent(); _done = null; UpdateProgress(); };
            _history.Picked += ShowItem;
            _copy.Click += (s, e) => CopyItem();
            _save.Click += (s, e) => SaveItem();
            _saveAs.Click += (s, e) => SaveItemAs();
            _previewTimer.Tick += (s, e) => ShowLatestCameraFrame();
            _uiTimer.Tick += (s, e) => { UpdateCameraState(); UpdateProgress(); };

            Finish(_camCard, _progressCard, _resultCard);
            UpdateCameraButtons();
            ShowItem();
            UpdateProgress();
            Shown += async (s, e) =>
            {
                _previewTimer.Start();
                _uiTimer.Start();
                await RefreshCameras(Settings.Get("autostart", "1") == "1");
            };
        }

        // ---------------------------------------------------------------- layout

        protected override void LayoutBody(Rectangle r)
        {
            int gap = Ui.S(16), pad = Ui.S(16), rw = Math.Max(Ui.S(330), Math.Min(Ui.S(400), r.Width * 2 / 5));
            int lw = r.Width - rw - gap, bh = Ui.S(38), sp = Ui.S(8);

            _camCard.SetBounds(r.X, r.Y, lw, r.Height);
            int w = lw - pad * 2, foot = r.Height - pad - bh;
            int cb = Ui.S(160), qw = (w - sp) * 36 / 100, row = foot - sp - bh;
            _view.SetBounds(pad, pad, w, row - Ui.S(12) - pad);
            _camera.SetBounds(pad, row, w - sp - qw, bh);
            _quality.SetBounds(_camera.Right + sp, row, qw, bh);
            _more.SetBounds(pad, foot, _more.PreferredWidth, bh);
            _camButton.SetBounds(pad + w - cb, foot, cb, bh);
            _codes.SetBounds(_more.Right + sp, foot, Math.Min(Ui.S(176), _camButton.Left - _more.Right - sp * 2), bh);

            int x = r.X + lw + gap, ph = Math.Min(Ui.S(300), r.Height * 46 / 100);
            pad = Ui.S(20);
            _progressCard.SetBounds(x, r.Y, rw, ph);
            w = rw - pad * 2;
            int y = pad;
            _title.SetBounds(pad, y, w, _title.TextFont.Height); y += _title.Height + Ui.S(4);
            _info.SetBounds(pad, y, w, _info.HeightFor(w)); y += _info.Height + Ui.S(14);
            int bottom = ph - pad;
            if (_missing.Visible)
            {
                int mh = Math.Min(_missing.TextFont.Height * 2 + 2, _missing.HeightFor(w));
                _missing.SetBounds(pad, bottom - mh, w, mh);
                _missingTitle.SetBounds(pad, _missing.Top - Ui.S(28), w - _reset.PreferredWidth, Ui.S(26));
                _reset.SetBounds(rw - pad - _reset.PreferredWidth, _missing.Top - Ui.S(30), _reset.PreferredWidth, Ui.S(28));
                bottom = _reset.Top - Ui.S(10);
            }
            _grid.SetBounds(pad, y, w, Math.Max(0, bottom - y));

            int top = r.Y + ph + gap, h = r.Bottom - top;
            _resultCard.SetBounds(x, top, rw, h);
            _resultTitle.SetBounds(pad, Ui.S(16), w, Ui.S(22));
            _empty.SetBounds(pad, Ui.S(44), w, _empty.HeightFor(w));
            y = Ui.S(16);
            _history.SetBounds(pad, y, w, Ui.S(36)); y += Ui.S(46);
            foot = h - pad - bh;
            _content.SetBounds(pad, y, w, Math.Max(Ui.S(30), foot - Ui.S(12) - y));
            int each = (w - sp * 2) / 3;
            bool folder = _save.Glyph == Icon24.Folder;   // "Show in folder" needs more room
            int sw = folder ? w - sp * 2 - each * 6 / 10 * 2 - Ui.S(20) : each, ow = (w - sp * 2 - sw) / 2;
            _copy.SetBounds(pad, foot, ow, bh);
            _save.SetBounds(_copy.Right + sp, foot, sw, bh);
            _saveAs.SetBounds(_save.Right + sp, foot, w + pad - _save.Right - sp, bh);
        }

        // ---------------------------------------------------------------- receiving

        private void OnQr(string text)
        {
            _qrCount++;
            _lastQrSeen = DateTime.UtcNow;
            switch (_receiver.Accept(text))
            {
                default:
                    return;     // nothing new; the timer keeps the display current
                case FrameResult.New:
                    _lastNewFrame = DateTime.UtcNow;
                    _done = null;
                    break;
                case FrameResult.Completed:
                    _lastNewFrame = DateTime.UtcNow;
                    OnCompleted(_receiver.LastItem);
                    break;
                case FrameResult.VerifyFailed:
                    SystemSounds.Hand.Play();
                    Say("The data did not match, collecting it again");
                    break;
            }
            UpdateProgress();
        }

        private void OnCompleted(ReceivedItem item)
        {
            SystemSounds.Asterisk.Play();
            Native.FlashTaskbar(this);
            _done = item;
            _doneTotal = Math.Max(1, _lastTotal);
            _history.SetItems(new object[] { item }.Concat(_history.Items).ToList(), 0);
            ShowItem();
        }

        private int _lastTotal;

        private void UpdateProgress()
        {
            var s = _receiver.Current;
            string title, info, missing = "";
            var ink = Ink.Text;
            bool[] grid = null;

            if (s != null && _done == null)
            {
                _lastTotal = s.Total;
                grid = Array.ConvertAll(s.Chunks, c => c != null);
                title = s.Header == null ? "Receiving" : s.Header.IsFile ? "Receiving " + SaveFiles.SafeName(s.Header.Name) : "Receiving text";
                info = $"{s.Count} of {s.Total} codes, {100L * s.Count / Math.Max(1, s.Total)}%" + (s.Header == null ? "" : ", " + Util.FormatSize(s.Header.OriginalLength));
                missing = s.Count == s.Total ? "Only the details code" : Protocol.FormatRanges(s.Missing(), 12).Replace(", ", ",").Replace(",", ", ");
            }
            else if (_done != null)
            {
                title = _done.IsFile ? "Received " + SaveFiles.SafeName(_done.Name) : "Received text";
                info = $"Complete and checked, {Util.FormatSize(_done.Data.Length)}. You can stop the sender.";
                ink = Ink.Good;
                grid = Enumerable.Repeat(true, _doneTotal).ToArray();
            }
            else if (_camRunning)
            {
                title = "Ready to receive";
                info = "Start sending on the other PC and point this camera at its screen. Fit all the codes inside the corners.";
            }
            else
            {
                bool none = _camera.Items.Count == 0 && !_refreshing;
                title = none ? "No camera" : _camSwitching || _refreshing ? "Getting ready" : "Camera is off";
                info = none ? "Kvanity Receiver needs a camera to read the codes." : _camSwitching || _refreshing ? "The camera is starting." : "Start the camera to receive.";
            }

            bool relayout = _info.Text != info || _missing.Text != missing;
            _title.Text = title; _title.Ink = ink;
            _info.Text = info;
            _missing.Text = missing;
            _missing.Visible = _missingTitle.Visible = _reset.Visible = missing.Length > 0;
            _grid.SetState(grid);
            if (relayout) PerformLayout();
        }

        // ---------------------------------------------------------------- received items

        private ReceivedItem Item => _history.SelectedItem as ReceivedItem;

        private void ShowItem()
        {
            var it = Item;
            bool any = it != null;
            _resultTitle.Visible = _empty.Visible = !any;
            _history.Visible = _content.Visible = _copy.Visible = _save.Visible = _saveAs.Visible = any;
            if (any)
            {
                _content.Box.Text = !it.IsFile ? it.Text.Replace("\r\n", "\n").Replace("\n", "\r\n")
                    : SaveFiles.SafeName(it.Name) + "\r\n" + Util.FormatSize(it.Data.Length) +
                      "\r\n\r\nSHA-256\r\n" + BitConverter.ToString(Protocol.Sha256(it.Data)).Replace("-", "").ToLowerInvariant();
                bool saved = _savedTo.ContainsKey(it);
                _copy.Kind = it.IsFile ? BtnKind.Secondary : BtnKind.Primary;
                _save.Kind = it.IsFile && !saved ? BtnKind.Primary : BtnKind.Secondary;
                _save.Text = saved ? "Show in folder" : "Save";
                _save.Glyph = saved ? Icon24.Folder : Icon24.Save;
                _copy.Invalidate(); _save.Invalidate();
            }
            PerformLayout();
        }

        private void CopyItem()
        {
            var it = Item;
            if (it == null) return;
            try
            {
                if (it.IsFile)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "Kvanity", it.Session.ToString("x8"));
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, SaveFiles.SafeName(it.Name));
                    File.WriteAllBytes(path, it.Data);
                    Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
                    Say("File copied. Paste it into any folder");
                }
                else if (it.Text.Length > 0)
                {
                    Clipboard.SetText(it.Text);
                    Say("Text copied");
                }
                _kept.Add(it);
            }
            catch (Exception ex) { Notice.Open("Could not copy", ex.Message); }
        }

        private void SaveItem()
        {
            var it = Item;
            if (it == null) return;
            if (_savedTo.TryGetValue(it, out string where))
            {
                try { Process.Start("explorer.exe", "/select,\"" + where + "\""); } catch (Exception ex) { Notice.Open("Could not open the folder", ex.Message); }
                return;
            }
            try
            {
                Saved(it, SaveFiles.WriteNew(SaveFiles.Downloads(), SaveFiles.NameFor(it), it.Data));
                Say("Saved to Downloads");
            }
            catch (Exception ex) { Notice.Open("Could not save to Downloads", ex.Message, ("Save as", SaveItemAs)); }
        }

        private void SaveItemAs()
        {
            var it = Item;
            if (it == null) return;
            using (var dlg = new SaveFileDialog { FileName = SaveFiles.NameFor(it), Title = "Save received " + (it.IsFile ? "file" : "text"), OverwritePrompt = true })
            {
                if (!it.IsFile) dlg.Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllBytes(dlg.FileName, it.Data);
                    Saved(it, dlg.FileName);
                    Say("Saved");
                }
                catch (Exception ex) { Notice.Open("Could not save", ex.Message); }
            }
        }

        private void Saved(ReceivedItem it, string path)
        {
            _savedTo[it] = path;
            _kept.Add(it);
            ShowItem();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            int lost = _history.Items.OfType<ReceivedItem>().Count(i => !_kept.Contains(i));
            if (lost > 0 && e.CloseReason == CloseReason.UserClosing &&
                MessageBox.Show(this, (lost == 1 ? "One received item has" : lost + " received items have") + " not been copied or saved, and will be lost.\n\nClose anyway?",
                    Brand.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _previewTimer.Stop();
            _uiTimer.Stop();
            _camRunning = false;
            var sc = _scanner;
            _scanner = null;
            sc?.Dispose();
            Native.KeepScreenOn(false);
            base.OnFormClosed(e);
        }
    }
}
