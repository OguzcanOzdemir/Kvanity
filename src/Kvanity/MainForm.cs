using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZXing.QrCode.Internal;

namespace Kvanity
{
    public sealed class MainForm : Form
    {
        // ---------------- Gonder ----------------
        private RadioButton _rbText, _rbFile;
        private TextBox _txtSend;
        private Button _btnPickFile;
        private Label _lblFile;
        private ComboBox _cmbDensity, _cmbEcc;
        private NumericUpDown _numFps;
        private Label _lblPlan;
        private TextBox _txtOnly;
        private Button _btnSend, _btnFullscreen;
        private PictureBox _picQr;
        private Label _lblFrame;
        private Timer _sendTimer;

        private byte[] _fileData;
        private string _fileName;
        private OutgoingPacket _packet;
        private List<int> _cycle;
        private int _cyclePos;
        private int _round;
        private ErrorCorrectionLevel _ecc = ErrorCorrectionLevel.M;
        private FullscreenQrForm _fullscreen;

        // ---------------- Al ----------------
        private ComboBox _cmbCamera, _cmbFormat;
        private Button _btnRefreshCams, _btnCam;
        private PictureBox _picCam;
        private Label _lblSeen;
        private ProgressBar _progress;
        private Label _lblRecvStatus, _lblStats;
        private TextBox _txtMissing;
        private Button _btnResetRecv;
        private ListBox _lstReceived;
        private TextBox _txtReceived;
        private Button _btnCopy, _btnSave;
        private Timer _uiTimer, _previewTimer;
        private long _previewShown;
        private SplitContainer _sendSplit, _recvSplit;

        private CameraScanner _scanner;
        private readonly Receiver _receiver = new Receiver();
        private DateTime _lastQrSeen = DateTime.MinValue;
        private DateTime _lastNewFrame = DateTime.MinValue;
        private int _qrCount, _qrCountShown;
        private DateTime _rateStamp = DateTime.UtcNow;
        private double _qrRate;
        private bool _camRunning;

        // Kamera izleme / otomatik yedege gecme
        private List<(CameraInfo Cam, FormatInfo Fmt)> _camAttempts = new List<(CameraInfo, FormatInfo)>();
        private int _camAttempt;
        private DateTime _camStart;
        private bool _camChecked, _camSwitching, _camHelpShown;
        private string _camProblem;
        private long _camFramesPrev;
        private double _camFps;
        private readonly List<string> _camLog = new List<string>();

        private static readonly (string Label, int Size)[] Densities =
        {
            ("Çok düşük – 80 B/kare (zayıf kamera)", 80),
            ("Düşük – 160 B/kare", 160),
            ("Orta – 300 B/kare (önerilen)", 300),
            ("Yüksek – 500 B/kare", 500),
            ("Çok yüksek – 800 B/kare (iyi kamera)", 800),
        };

        public static readonly string AppVersion = typeof(MainForm).Assembly.GetName().Version.ToString(3);

        public MainForm()
        {
            Text = "Kvanity " + AppVersion + " – QR ile Ağsız Veri Transferi";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1180, 760);
            MinimumSize = new Size(900, 600);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(18, 6) };
            var tabSend = new TabPage("  📤  GÖNDER  ") { Padding = new Padding(8) };
            var tabRecv = new TabPage("  📥  AL  ") { Padding = new Padding(8) };
            tabs.TabPages.Add(tabSend);
            tabs.TabPages.Add(tabRecv);
            Controls.Add(tabs);

            BuildSendTab(tabSend);
            BuildReceiveTab(tabRecv);

            _sendTimer = new Timer();
            _sendTimer.Tick += (s, e) => ShowNextFrame();

            _previewTimer = new Timer { Interval = 50 };
            _previewTimer.Tick += (s, e) => ShowLatestCameraFrame();
            _previewTimer.Start();

            _uiTimer = new Timer { Interval = 250 };
            _uiTimer.Tick += (s, e) => UpdateReceiveUi();
            _uiTimer.Start();

            tabs.SelectedIndexChanged += (s, e) =>
            {
                if (tabs.SelectedTab == tabRecv && !_camRunning && _cmbCamera.Items.Count == 0) RefreshCameras();
            };

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F11 && _packet != null) { ToggleFullscreen(); e.Handled = true; }
            };

            FormClosing += (s, e) =>
            {
                _sendTimer.Stop();
                _uiTimer.Stop();
                _previewTimer.Stop();
                _scanner?.Dispose();
            };

            UpdatePlan();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // Bolme cizgileri form olceklendikten sonra ayarlanmali (DPI'a gore)
            float k = CurrentAutoScaleDimensions.Width / 96f;
            if (k <= 0) k = 1;
            try
            {
                _sendSplit.Panel1MinSize = (int)(340 * k);
                _sendSplit.SplitterDistance = (int)(410 * k);
                _recvSplit.Panel1MinSize = (int)(360 * k);
                _recvSplit.Panel2MinSize = (int)(320 * k);
                _recvSplit.SplitterDistance = Math.Max(_recvSplit.Panel1MinSize, (int)(_recvSplit.Width * 0.55));
            }
            catch { /* cok kucuk pencerede sinirlar cakisabilir; varsayilanla devam */ }
        }

        // =====================================================================
        //                               GONDER
        // =====================================================================

        private void BuildSendTab(TabPage tab)
        {
            var split = _sendSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                FixedPanel = FixedPanel.Panel1,
            };
            tab.Controls.Add(split);

            var left = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(0, 0, 8, 0),
            };
            split.Panel1.Controls.Add(left);

            var modeRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
            _rbText = new RadioButton { Text = "Metin gönder", Checked = true, AutoSize = true };
            _rbFile = new RadioButton { Text = "Dosya gönder", AutoSize = true, Margin = new Padding(16, 3, 3, 3) };
            modeRow.Controls.Add(_rbText);
            modeRow.Controls.Add(_rbFile);

            _txtSend = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                AcceptsReturn = true,
                AcceptsTab = true,
                Font = new Font("Consolas", 10.5f),
                MaxLength = 0,
            };

            var fileRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
            fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _btnPickFile = new Button { Text = "Dosya Seç…", AutoSize = true, Enabled = false };
            _lblFile = new Label { Text = "(dosya seçilmedi)", AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            fileRow.Controls.Add(_btnPickFile, 0, 0);
            fileRow.Controls.Add(_lblFile, 1, 0);

            var settings = new GroupBox { Text = "Ayarlar", Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };
            var sg = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            sg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _cmbDensity = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            foreach (var d in Densities) _cmbDensity.Items.Add(d.Label);
            _cmbDensity.SelectedIndex = 2;
            _numFps = new NumericUpDown { Minimum = 1, Maximum = 20, Value = 4, DecimalPlaces = 0, Width = 70 };
            _cmbEcc = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            _cmbEcc.Items.AddRange(new object[] { "L – %7 (en yoğun)", "M – %15 (önerilen)", "Q – %25", "H – %30 (en dayanıklı)" });
            _cmbEcc.SelectedIndex = 1;
            AddRow(sg, "Kare yoğunluğu:", _cmbDensity);
            AddRow(sg, "Hız (kare/sn):", _numFps);
            AddRow(sg, "QR hata düzeltme:", _cmbEcc);
            settings.Controls.Add(sg);

            _lblPlan = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 0, 6), MaximumSize = new Size(390, 0) };

            var onlyLbl = new Label
            {
                Text = "Sadece şu kareleri gönder (alıcıdaki “Eksik kareler” listesi, örn. 3,7,10-12). Boş = hepsi:",
                AutoSize = true,
                Dock = DockStyle.Fill,
                MaximumSize = new Size(390, 0),
            };
            _txtOnly = new TextBox { Dock = DockStyle.Fill };

            var btnRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
            _btnSend = new Button { Text = "▶  GÖNDERMEYE BAŞLA", AutoSize = true, Padding = new Padding(10, 6, 10, 6), Font = new Font(Font, FontStyle.Bold) };
            _btnFullscreen = new Button { Text = "⛶ Tam ekran (F11)", AutoSize = true, Padding = new Padding(6, 6, 6, 6), Enabled = false };
            btnRow.Controls.Add(_btnSend);
            btnRow.Controls.Add(_btnFullscreen);

            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 6; i++) left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(modeRow, 0, 0);
            left.Controls.Add(_txtSend, 0, 1);
            left.Controls.Add(fileRow, 0, 2);
            left.Controls.Add(settings, 0, 3);
            left.Controls.Add(_lblPlan, 0, 4);
            left.Controls.Add(onlyLbl, 0, 5);
            left.Controls.Add(_txtOnly, 0, 6);
            left.Controls.Add(btnRow, 0, 7);

            // Sag: QR alani
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Color.White };
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _picQr = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.White };
            _lblFrame = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 40, 40),
                Padding = new Padding(0, 4, 0, 8),
                Text = "Metin yazın veya dosya seçin → “Göndermeye Başla”",
            };
            right.Controls.Add(_picQr, 0, 0);
            right.Controls.Add(_lblFrame, 0, 1);
            split.Panel2.Controls.Add(right);
            _picQr.Resize += (s, e) => { if (_packet != null && !_sendTimer.Enabled) RenderCurrent(); };

            // Olaylar
            _rbText.CheckedChanged += (s, e) => { ApplyMode(); UpdatePlan(); };
            _txtSend.TextChanged += (s, e) => UpdatePlan();
            _btnPickFile.Click += (s, e) => PickFile();
            _cmbDensity.SelectedIndexChanged += (s, e) => UpdatePlan();
            _numFps.ValueChanged += (s, e) =>
            {
                UpdatePlan();
                if (_sendTimer.Enabled) _sendTimer.Interval = Math.Max(30, 1000 / (int)_numFps.Value);
            };
            _cmbEcc.SelectedIndexChanged += (s, e) => UpdatePlan();
            _txtOnly.TextChanged += (s, e) => { if (_packet != null) RebuildCycle(); UpdatePlan(); };
            _btnSend.Click += (s, e) => { if (_packet == null) StartSending(); else StopSending(); };
            _btnFullscreen.Click += (s, e) => ToggleFullscreen();

            // Surukle-birak ile dosya
            tab.AllowDrop = true;
            _txtSend.AllowDrop = true;
            DragEventHandler enter = (s, e) => { if (_packet == null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragEventHandler drop = (s, e) =>
            {
                if (_packet != null) return;
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) LoadFile(files[0]);
            };
            tab.DragEnter += enter; tab.DragDrop += drop;
            _txtSend.DragEnter += enter; _txtSend.DragDrop += drop;
        }

        private static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            int r = t.RowCount++;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, r);
            c.Margin = new Padding(0, 3, 0, 3);
            t.Controls.Add(c, 1, r);
        }

        private void ApplyMode()
        {
            bool text = _rbText.Checked;
            _txtSend.Enabled = text && _packet == null;
            _btnPickFile.Enabled = !text && _packet == null;
        }

        private void PickFile()
        {
            using (var dlg = new OpenFileDialog { Title = "Gönderilecek dosyayı seçin", CheckFileExists = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadFile(dlg.FileName);
            }
        }

        private void LoadFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                const long hardLimit = 20L * 1024 * 1024;
                if (info.Length > hardLimit)
                {
                    MessageBox.Show(this, "Dosya çok büyük (" + Util.FormatSize(info.Length) + "). Bu yöntem küçük dosyalar içindir (en fazla 20 MB).", "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _fileData = File.ReadAllBytes(path);
                _fileName = Path.GetFileName(path);
                _lblFile.Text = _fileName + "  (" + Util.FormatSize(_fileData.Length) + ")";
                _rbFile.Checked = true;
                UpdatePlan();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Dosya okunamadı:\n" + ex.Message, "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Secilen yogunluk; ancak yuksek hata duzeltmede QR cok buyuyup (surum 25+)
        /// kamerayla okunamaz hale gelmesin diye ust sinir uygulanir.
        /// </summary>
        private int ChunkSize
        {
            get
            {
                int size = Densities[Math.Max(0, _cmbDensity.SelectedIndex)].Size;
                switch (_cmbEcc?.SelectedIndex ?? 1)
                {
                    case 3: return Math.Min(size, 500);
                    case 2: return Math.Min(size, 650);
                    default: return size;
                }
            }
        }

        private ErrorCorrectionLevel SelectedEcc
        {
            get
            {
                switch (_cmbEcc.SelectedIndex)
                {
                    case 0: return ErrorCorrectionLevel.L;
                    case 2: return ErrorCorrectionLevel.Q;
                    case 3: return ErrorCorrectionLevel.H;
                    default: return ErrorCorrectionLevel.M;
                }
            }
        }

        private byte[] CurrentPayload(out bool isFile, out string name)
        {
            isFile = _rbFile.Checked;
            if (isFile) { name = _fileName; return _fileData; }
            name = "";
            return Encoding.UTF8.GetBytes(_txtSend.Text ?? "");
        }

        private void UpdatePlan()
        {
            if (_lblPlan == null) return;
            if (_packet != null)
            {
                int n = _cycle?.Count ?? 0;
                double secs = n / (double)_numFps.Value;
                _lblPlan.Text = $"Gönderiliyor: {_packet.Total} veri karesi + başlık. Bir tur ≈ {FormatDuration(secs)}.\n" +
                                "Alıcıda “TAMAMLANDI” görünene kadar açık bırakın; kaçan kareler sonraki turlarda yakalanır.";
                return;
            }
            var data = CurrentPayload(out bool isFile, out _);
            if (data == null || (!isFile && data.Length == 0))
            {
                _lblPlan.Text = isFile ? "Dosya seçin (veya sürükleyip bırakın)." : "Gönderilecek metni yazın.";
                return;
            }
            // Sikistirma oncesi kaba tahmin (gercek sayi baslatinca hesaplanir)
            int frames = Math.Max(1, (data.Length + ChunkSize - 1) / ChunkSize);
            int cycle = frames + (frames + 7) / 8;
            double s = cycle / (double)_numFps.Value;
            _lblPlan.Text = $"Boyut: {Util.FormatSize(data.Length)} → en fazla {frames} kare (sıkıştırma ile daha az).\nBir tur ≈ {FormatDuration(s)}.";
        }

        private static string FormatDuration(double s)
        {
            if (s < 60) return s.ToString("0.#") + " sn";
            if (s < 3600) return ((int)(s / 60)) + " dk " + ((int)(s % 60)) + " sn";
            return (s / 3600).ToString("0.#") + " saat";
        }

        private void StartSending()
        {
            var data = CurrentPayload(out bool isFile, out string name);
            if (isFile && data == null) { MessageBox.Show(this, "Önce bir dosya seçin.", "Kvanity"); return; }
            if (!isFile && data.Length == 0) { MessageBox.Show(this, "Gönderilecek metin boş.", "Kvanity"); return; }

            OutgoingPacket p;
            try
            {
                Cursor = Cursors.WaitCursor;
                p = new OutgoingPacket(data, isFile, name, ChunkSize);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Cursor = Cursors.Default; }

            double secs = (p.Total + (p.Total + 7) / 8) / (double)_numFps.Value;
            if (secs > 300)
            {
                var r = MessageBox.Show(this,
                    $"Bu veri {p.Total} kare tutuyor ve bir tur yaklaşık {FormatDuration(secs)} sürecek.\n" +
                    "Daha yüksek yoğunluk veya hız seçebilirsiniz. Yine de devam edilsin mi?",
                    "Kvanity", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            _packet = p;
            _ecc = SelectedEcc;
            _round = 1;
            RebuildCycle();
            _cyclePos = 0;

            foreach (Control c in new Control[] { _rbText, _rbFile, _cmbDensity, _cmbEcc }) c.Enabled = false;
            ApplyMode();
            _btnSend.Text = "■  DURDUR";
            _btnFullscreen.Enabled = true;
            _sendTimer.Interval = Math.Max(30, 1000 / (int)_numFps.Value);
            UpdatePlan();
            ShowNextFrame();
            _sendTimer.Start();
        }

        private void StopSending()
        {
            _sendTimer.Stop();
            _packet = null;
            _cycle = null;
            CloseFullscreen();
            foreach (Control c in new Control[] { _rbText, _rbFile, _cmbDensity, _cmbEcc }) c.Enabled = true;
            ApplyMode();
            _btnSend.Text = "▶  GÖNDERMEYE BAŞLA";
            _btnFullscreen.Enabled = false;
            var old = _picQr.Image;
            _picQr.Image = null;
            old?.Dispose();
            _lblFrame.Text = "Gönderim durduruldu.";
            UpdatePlan();
        }

        private void RebuildCycle()
        {
            if (_packet == null) return;
            var only = Protocol.ParseRanges(_txtOnly.Text, _packet.Total);
            _cycle = _packet.BuildCycle(only);
            if (_cyclePos >= _cycle.Count) _cyclePos = 0;
        }

        private int _currentIndex = -1;

        private void ShowNextFrame()
        {
            if (_packet == null || _cycle == null || _cycle.Count == 0) return;
            if (_cyclePos >= _cycle.Count) { _cyclePos = 0; _round++; }
            _currentIndex = _cycle[_cyclePos++];
            RenderCurrent();
        }

        private void RenderCurrent()
        {
            if (_packet == null) return;
            // Varyant her turda (ve tekrarlanan baslik karelerinde) degisir: QR deseni farklilasir
            byte variant = (byte)(_round * 31 + (_currentIndex < 0 ? _cyclePos : 0));
            string text = _packet.Qr(_currentIndex, variant);
            var matrix = QrRenderer.Encode(text, _ecc);
            string caption = _currentIndex < 0
                ? $"Başlık karesi   •   Tur {_round}   •   {_packet.Total} kare"
                : $"Kare {_currentIndex + 1} / {_packet.Total}   •   Tur {_round}";

            if (_fullscreen != null && !_fullscreen.IsDisposed)
            {
                _fullscreen.ShowMatrix(matrix, caption);
            }
            int size = Math.Min(_picQr.ClientSize.Width, _picQr.ClientSize.Height);
            if (size > 20)
            {
                var bmp = QrRenderer.Render(matrix, size);
                var old = _picQr.Image;
                _picQr.Image = bmp;
                old?.Dispose();
            }
            _lblFrame.Text = caption;
        }

        private void ToggleFullscreen()
        {
            if (_fullscreen != null && !_fullscreen.IsDisposed) { CloseFullscreen(); return; }
            if (_packet == null) return;
            _fullscreen = new FullscreenQrForm();
            var screen = Screen.FromControl(this);
            _fullscreen.Bounds = screen.Bounds;
            _fullscreen.FormClosed += (s, e) => { _fullscreen = null; };
            _fullscreen.Show(this);
            RenderCurrent();
        }

        private void CloseFullscreen()
        {
            if (_fullscreen != null && !_fullscreen.IsDisposed) _fullscreen.Close();
            _fullscreen = null;
        }

        // =====================================================================
        //                                 AL
        // =====================================================================

        private void BuildReceiveTab(TabPage tab)
        {
            var split = _recvSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
            };
            tab.Controls.Add(split);

            // Sol: kamera
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(0, 0, 6, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            split.Panel1.Controls.Add(left);

            var camGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
            camGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            camGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            camGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _cmbCamera = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            _cmbFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            _btnRefreshCams = new Button { Text = "↻ Yenile", AutoSize = true };
            _btnCam = new Button { Text = "▶  KAMERAYI BAŞLAT", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(6, 3, 6, 3) };
            camGrid.Controls.Add(new Label { Text = "Kamera:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            camGrid.Controls.Add(_cmbCamera, 1, 0);
            camGrid.Controls.Add(_btnRefreshCams, 2, 0);
            camGrid.Controls.Add(new Label { Text = "Çözünürlük:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            camGrid.Controls.Add(_cmbFormat, 1, 1);
            camGrid.Controls.Add(_btnCam, 2, 1);

            _picCam = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(30, 30, 30), Margin = new Padding(0, 6, 0, 0) };
            _lblSeen = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(0, 6, 0, 6),
                Font = new Font(Font, FontStyle.Bold),
                Text = "Kamera kapalı",
                BackColor = Color.Gainsboro,
            };
            left.Controls.Add(camGrid, 0, 0);
            left.Controls.Add(_picCam, 0, 1);
            left.Controls.Add(_lblSeen, 0, 2);

            // Sag: durum + alinanlar
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(6, 0, 0, 0) };
            split.Panel2.Controls.Add(right);

            _lblRecvStatus = new Label { AutoSize = true, Dock = DockStyle.Fill, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Text = "Bekleniyor…", Margin = new Padding(0, 0, 0, 4) };
            _progress = new ProgressBar { Dock = DockStyle.Fill, Height = 22, Maximum = 1000 };
            var missLbl = new Label { Text = "Eksik kareler (gerekirse göndericideki “sadece şu kareler” kutusuna yazılır):", AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 2), MaximumSize = new Size(520, 0) };
            var missRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            missRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            missRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _txtMissing = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 10f) };
            _btnResetRecv = new Button { Text = "Sıfırla", AutoSize = true };
            missRow.Controls.Add(_txtMissing, 0, 0);
            missRow.Controls.Add(_btnResetRecv, 1, 0);
            _lblStats = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.DimGray, Margin = new Padding(0, 4, 0, 8), MaximumSize = new Size(560, 0) };

            var recvLbl = new Label { Text = "Alınanlar:", AutoSize = true, Dock = DockStyle.Fill, Font = new Font(Font, FontStyle.Bold) };
            _lstReceived = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Height = 120 };
            _txtReceived = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 10.5f), BackColor = Color.White };
            var actRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            _btnCopy = new Button { Text = "📋 Panoya kopyala", AutoSize = true, Enabled = false };
            _btnSave = new Button { Text = "💾 Kaydet…", AutoSize = true, Enabled = false };
            actRow.Controls.Add(_btnCopy);
            actRow.Controls.Add(_btnSave);
            var btnDiag = new Button { Text = "🩺 Tanı raporunu kopyala", AutoSize = true, Margin = new Padding(16, 3, 3, 3) };
            btnDiag.Click += (s, e) => CopyDiagnostics();
            actRow.Controls.Add(btnDiag);

            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // status
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // progress
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // miss lbl
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // miss row
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // stats
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // recv lbl
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 130)); // list
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // text
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // actions
            right.Controls.Add(_lblRecvStatus, 0, 0);
            right.Controls.Add(_progress, 0, 1);
            right.Controls.Add(missLbl, 0, 2);
            right.Controls.Add(missRow, 0, 3);
            right.Controls.Add(_lblStats, 0, 4);
            right.Controls.Add(recvLbl, 0, 5);
            right.Controls.Add(_lstReceived, 0, 6);
            right.Controls.Add(_txtReceived, 0, 7);
            right.Controls.Add(actRow, 0, 8);

            _btnRefreshCams.Click += (s, e) => RefreshCameras();
            _cmbCamera.SelectedIndexChanged += (s, e) => FillFormats();
            _btnCam.Click += async (s, e) => { if (_camRunning) await StopCamera(); else await StartCamera(); };
            _btnResetRecv.Click += (s, e) => { _receiver.ResetCurrent(); UpdateReceiveUi(); };
            _lstReceived.SelectedIndexChanged += (s, e) => ShowSelectedItem();
            _btnCopy.Click += (s, e) => CopySelected();
            _btnSave.Click += (s, e) => SaveSelected();
        }

        private readonly StringBuilder _camListLog = new StringBuilder();
        private bool _refreshing;

        private async void RefreshCameras()
        {
            if (_camRunning || _refreshing) return;
            _refreshing = true;
            _btnRefreshCams.Enabled = _btnCam.Enabled = false;
            _cmbCamera.Items.Clear();
            _cmbFormat.Items.Clear();
            _lblSeen.Text = "Kameralar aranıyor…";
            _camListLog.Clear();
            try
            {
                var cams = await CameraScanner.ListCamerasAsync(_camListLog);
                foreach (var c in cams) _cmbCamera.Items.Add(c);
            }
            catch (Exception ex)
            {
                _camListLog.AppendLine("  Listeleme hatası: " + ex);
                _lblSeen.Text = "Kameralar listelenemedi: " + ex.Message;
            }
            finally
            {
                _refreshing = false;
                _btnRefreshCams.Enabled = true;
            }

            if (_cmbCamera.Items.Count > 0)
            {
                _cmbCamera.SelectedIndex = 0;
                _lblSeen.Text = "Kamera seçin ve “Kamerayı Başlat”a basın";
            }
            else
            {
                _lblSeen.Text = "Kamera bulunamadı. Kamerayı takıp “Yenile”ye basın.";
            }
            _btnCam.Enabled = _cmbCamera.Items.Count > 0;
        }

        private void FillFormats()
        {
            _cmbFormat.Items.Clear();
            if (!(_cmbCamera.SelectedItem is CameraInfo cam)) return;
            var formats = CameraScanner.ListFormats(cam);
            foreach (var f in formats) _cmbFormat.Items.Add(f);
            int def = CameraScanner.PickDefaultFormat(formats);
            if (def >= 0) _cmbFormat.SelectedIndex = def;
        }

        private static string NameKey(string n) => new string((n ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static bool SameCamera(CameraInfo a, CameraInfo b)
        {
            string x = NameKey(a.Name), y = NameKey(b.Name);
            return x.Length > 0 && y.Length > 0 && (x == y || x.Contains(y) || y.Contains(x));
        }

        private async Task StartCamera()
        {
            if (!(_cmbCamera.SelectedItem is CameraInfo cam) || !(_cmbFormat.SelectedItem is FormatInfo fmt))
            {
                MessageBox.Show(this, "Kamera ve çözünürlük seçin.", "Kvanity");
                return;
            }

            // Secilen ayar calismazsa sirayla denenecek alternatifler:
            //  1) ayni kamera, diger altyapilar (Windows Kamera -> Media Foundation -> DirectShow)
            //  2) yedek altyapilarda farkli goruntu bicimi (MJPEG <-> sikistirilmamis)
            var all = _cmbCamera.Items.OfType<CameraInfo>().ToList();
            var cams = new List<CameraInfo> { cam };
            cams.AddRange(all.Where(c => c != cam && SameCamera(c, cam)));
            if (cams.Count == 1) cams.AddRange(all.Where(c => c != cam && c.Kind != cam.Kind)); // isimler eslesmediyse
            _camAttempts = new List<(CameraInfo, FormatInfo)> { (cam, fmt) };
            foreach (var c in cams.Skip(1))
            {
                var f = CameraScanner.ListFormats(c);
                int i = CameraScanner.PickDefaultFormat(f);
                if (i >= 0) _camAttempts.Add((c, f[i]));
            }
            foreach (var c in cams.Where(c => c.Kind == CameraKind.FlashCap).ToList())
            {
                var f = CameraScanner.ListFormats(c);
                bool usedJpeg = _camAttempts.Any(a => a.Cam == c && a.Fmt.Characteristics.PixelFormat == FlashCap.PixelFormats.JPEG);
                var excl = new HashSet<int>(Enumerable.Range(0, f.Count).Where(k =>
                    (f[k].Characteristics.PixelFormat == FlashCap.PixelFormats.JPEG) == usedJpeg));
                int i = CameraScanner.PickDefaultFormat(f, excl);
                if (i >= 0) _camAttempts.Add((c, f[i]));
            }
            if (_camAttempts.Count > 6) _camAttempts = _camAttempts.Take(6).ToList();
            _camAttempt = 0;
            _camHelpShown = false;
            _camLog.Clear();
            await StartAttempt();
        }

        private async Task StartAttempt()
        {
            var (cam, fmt) = _camAttempts[_camAttempt];
            _btnCam.Enabled = false;
            _camSwitching = true;
            try
            {
                var old = _scanner;
                _scanner = null;
                if (old != null) await Task.Run(() => old.Dispose());

                var sc = new CameraScanner();
                sc.QrDecoded += text => BeginInvokeSafe(() => OnQr(text));
                _scanner = sc;
                _camLog.Add($"Deneme {_camAttempt + 1}: {cam} – {fmt}");
                _lblSeen.Text = "Kamera açılıyor: " + cam.Backend + "…";
                _lblSeen.BackColor = Color.Gainsboro;
                await sc.StartAsync(cam, fmt);
                _camLog.Add("  açıldı: " + sc.StartInfo);

                _camRunning = true;
                _camStart = DateTime.UtcNow;
                _camChecked = false;
                _camProblem = null;
                _camFramesPrev = 0;
                _btnCam.Text = "■  KAMERAYI DURDUR";
                _cmbCamera.Enabled = _cmbFormat.Enabled = _btnRefreshCams.Enabled = false;
                ShowAttemptInCombos(cam, fmt);
            }
            catch (CameraAccessDeniedException ex)
            {
                _camLog.Add("  ERİŞİM ENGELLİ: " + ex.InnerException?.Message);
                ResetCameraUi();
                ShowPrivacyHelp();
            }
            catch (Exception ex)
            {
                _camLog.Add("  açılamadı: " + ex.GetType().Name + ": " + ex.Message);
                if (_camAttempt + 1 < _camAttempts.Count)
                {
                    _camAttempt++;
                    _camSwitching = false;
                    await StartAttempt();
                    return;
                }
                ResetCameraUi();
                ShowCameraProblem("Kamera açılamadı: " + ex.Message);
            }
            finally
            {
                _camSwitching = false;
                _btnCam.Enabled = true;
            }
        }

        private void ResetCameraUi()
        {
            _camRunning = false;
            var sc = _scanner;
            _scanner = null;
            sc?.Dispose();
            _cmbCamera.Enabled = _cmbFormat.Enabled = _btnRefreshCams.Enabled = true;
            _btnCam.Text = "▶  KAMERAYI BAŞLAT";
            _lblSeen.Text = "Kamera kapalı";
            _lblSeen.BackColor = Color.Gainsboro;
        }

        private void ShowAttemptInCombos(CameraInfo cam, FormatInfo fmt)
        {
            if (_cmbCamera.SelectedItem != cam) _cmbCamera.SelectedItem = cam;   // bicim listesi yeniden dolar
            var match = _cmbFormat.Items.OfType<FormatInfo>().FirstOrDefault(f => f.ToString() == fmt.ToString());
            if (match != null) _cmbFormat.SelectedItem = match;
        }

        private static void OpenCameraPrivacySettings()
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true }); }
            catch { }
        }

        private void ShowPrivacyHelp()
        {
            var r = MessageBox.Show(this,
                "Windows, bu uygulamanın kameraya erişmesini ENGELLİYOR.\n" +
                "(Skype'ın çalışması, masaüstü uygulamalarına izin verildiği anlamına gelmez.)\n\n" +
                "Düzeltmek için açılacak pencerede:\n" +
                "  • “Kamera erişimi”  →  AÇIK\n" +
                "  • “Uygulamaların kameranıza erişmesine izin ver”  →  AÇIK\n" +
                "  • En altta “Masaüstü uygulamalarının kameranıza erişmesine izin ver”  →  AÇIK\n\n" +
                "Sonra buraya dönüp tekrar “Kamerayı Başlat”a basın.\n\n" +
                "Kamera gizlilik ayarlarını şimdi açayım mı?",
                "Kvanity – Kamera izni", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes) OpenCameraPrivacySettings();
        }

        private void ShowCameraProblem(string problem)
        {
            if (_camHelpShown) return;
            _camHelpShown = true;
            var r = MessageBox.Show(this,
                problem + ".\n\nDenenen ayarlar:\n" + string.Join("\n", _camLog) + "\n\n" +
                "Kontrol edin:\n" +
                "1) Skype, Teams, Zoom, Kamera uygulaması gibi kamerayı kullanan programları tamamen kapatın.\n" +
                "2) Dizüstü bilgisayarda kamera kapağı açık, klavyedeki kamera kapatma tuşu (F-tuşu) kapalı olmasın.\n" +
                "3) Windows kamera gizlilik ayarları açık olsun (“Evet” ile açılır).\n\n" +
                "Sorun sürerse “Tanı raporunu kopyala” düğmesine basıp raporu gönderin.\n\n" +
                "Kamera gizlilik ayarlarını açayım mı?",
                "Kvanity – Kamera", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes) OpenCameraPrivacySettings();
        }

        /// <summary>Kamera acildiktan birkac saniye sonra goruntunun gercekten geldigini denetler.</summary>
        private void CheckCameraHealth(DateTime now)
        {
            var sc = _scanner;
            if (sc == null || !_camRunning || _camSwitching || _camChecked) return;
            if ((now - _camStart).TotalSeconds < 4) return;
            _camChecked = true;

            string problem = null;
            if (Interlocked.Read(ref sc.FramesSeen) == 0)
                problem = "Kameradan hiç görüntü gelmiyor" + (sc.LastError != null ? " (" + sc.LastError + ")" : "");
            else if (Interlocked.Read(ref sc.FramesDecoded) == 0)
                problem = "Kamera görüntüsü çözülemiyor (" + (sc.LastError ?? "bilinmeyen hata") + ")";
            else if (sc.LastBrightness >= 0 && sc.LastBrightness < 8)
                problem = "Kamera görüntüsü tamamen siyah (parlaklık " + sc.LastBrightness + ")";

            _camLog.Add($"  4 sn sonra: {Interlocked.Read(ref sc.FramesSeen)} kare geldi, {Interlocked.Read(ref sc.FramesDecoded)} çözüldü, " +
                        $"{Interlocked.Read(ref sc.FramesFailed)} hata, parlaklık {sc.LastBrightness}" + (sc.LastError != null ? ", son hata: " + sc.LastError : ""));
            if (problem == null) { _camProblem = null; return; }
            _camLog.Add("  sorun: " + problem);

            if (_camAttempt + 1 < _camAttempts.Count)
            {
                _camAttempt++;
                var next = _camAttempts[_camAttempt];
                _lblSeen.Text = problem + " → " + next.Cam.Backend + " deneniyor…";
                _ = StartAttempt();
                return;
            }

            _camProblem = problem;
            BeginInvokeSafe(() => ShowCameraProblem(problem));
        }

        private void CopyDiagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kvanity " + AppVersion + " tanı raporu – " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try { sb.AppendLine("Exe: " + Application.ExecutablePath + " (" + File.GetLastWriteTime(Application.ExecutablePath).ToString("yyyy-MM-dd HH:mm") + ")"); } catch { }
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit"));
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    sb.AppendLine("Sürüm: " + k?.GetValue("ProductName") + " " + k?.GetValue("DisplayVersion") + " (build " + k?.GetValue("CurrentBuild") + ")");
            }
            catch { }
            sb.AppendLine(".NET: " + Environment.Version + ", işlemci: " + Environment.ProcessorCount);
            sb.AppendLine("Kamera izni (kayıt defteri): " + ReadConsent());
            sb.AppendLine();
            sb.AppendLine("Kamera listesi:");
            sb.Append(_camListLog);
            sb.AppendLine();
            sb.AppendLine("Denemeler:");
            foreach (var l in _camLog) sb.AppendLine(l);
            var sc = _scanner;
            if (sc != null)
            {
                sb.AppendLine();
                sb.AppendLine($"Şu an: {sc.StartInfo}");
                sb.AppendLine($"  kare: {Interlocked.Read(ref sc.FramesSeen)}, çözülen: {Interlocked.Read(ref sc.FramesDecoded)}, hata: {Interlocked.Read(ref sc.FramesFailed)}, " +
                              $"MJPEG onarım: {Interlocked.Read(ref sc.FramesRepaired)}, parlaklık: {sc.LastBrightness}, {sc.LastFrameInfo}, fps {_camFps:0}");
                sb.AppendLine($"  ekrana çizilen kare: {_previewShown}, önizleme alanı: {_picCam.ClientSize.Width}×{_picCam.ClientSize.Height}, resim: {(_picCam.Image == null ? "yok" : _picCam.Image.Width + "×" + _picCam.Image.Height + " " + _picCam.Image.PixelFormat)}");
                sb.AppendLine("  son hata: " + (sc.LastError ?? "-"));
            }
            sb.AppendLine($"QR okunan: {_qrCount}, CRC reddi: {_receiver.CrcErrors}");
            try
            {
                Clipboard.SetText(sb.ToString());
                MessageBox.Show(this, "Tanı raporu panoya kopyalandı. Sohbete yapıştırıp (Ctrl+V) gönderebilirsiniz.\n\n" + sb, "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Panoya kopyalanamadı: " + ex.Message + "\n\n" + sb, "Kvanity");
            }
        }

        private static string ReadConsent()
        {
            string Read(Microsoft.Win32.RegistryKey root, string path)
            {
                try { using (var k = root.OpenSubKey(path)) return k?.GetValue("Value") as string ?? "-"; }
                catch { return "?"; }
            }
            const string b = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
            return "makine=" + Read(Microsoft.Win32.Registry.LocalMachine, b) +
                   ", kullanıcı=" + Read(Microsoft.Win32.Registry.CurrentUser, b) +
                   ", masaüstü=" + Read(Microsoft.Win32.Registry.CurrentUser, b + @"\NonPackaged");
        }

        private async Task StopCamera()
        {
            _btnCam.Enabled = false;
            _camRunning = false;
            var sc = _scanner;
            _scanner = null;
            if (sc != null) await Task.Run(() => sc.Dispose());
            _btnCam.Text = "▶  KAMERAYI BAŞLAT";
            _btnCam.Enabled = true;
            _cmbCamera.Enabled = _cmbFormat.Enabled = _btnRefreshCams.Enabled = true;
            var old = _picCam.Image;
            _picCam.Image = null;
            old?.Dispose();
            _camProblem = null;
            _lblSeen.Text = "Kamera kapalı";
            _lblSeen.BackColor = Color.Gainsboro;
        }

        /// <summary>Kameranin en son karesini on izleme alanina koyar (20 kez/sn).</summary>
        private void ShowLatestCameraFrame()
        {
            var sc = _scanner;
            if (sc == null) return;
            var bmp = sc.TakeLatestFrame();
            if (bmp == null) return;
            if (!_camRunning) { bmp.Dispose(); return; }
            var old = _picCam.Image;
            _picCam.Image = bmp;
            old?.Dispose();
            _previewShown++;
        }

        private void BeginInvokeSafe(Action a, IDisposable disposeOnFail = null)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) { disposeOnFail?.Dispose(); return; }
                BeginInvoke(a);
            }
            catch { disposeOnFail?.Dispose(); }
        }

        private void OnQr(string text)
        {
            _qrCount++;
            _lastQrSeen = DateTime.UtcNow;
            var res = _receiver.Accept(text);
            switch (res)
            {
                case FrameResult.New:
                    _lastNewFrame = DateTime.UtcNow;
                    break;
                case FrameResult.Completed:
                    _lastNewFrame = DateTime.UtcNow;
                    OnCompleted(_receiver.LastItem);
                    break;
                case FrameResult.VerifyFailed:
                    SystemSounds.Hand.Play();
                    break;
            }
            UpdateReceiveUi();
        }

        private void OnCompleted(ReceivedItem item)
        {
            SystemSounds.Asterisk.Play();
            _lstReceived.Items.Insert(0, item);
            _lstReceived.SelectedIndex = 0;
            _lblRecvStatus.Text = "✔ TAMAMLANDI – veri doğrulandı (SHA-256)";
            _lblRecvStatus.ForeColor = Color.ForestGreen;
            _progress.Value = _progress.Maximum;
            _txtMissing.Text = "";
            _lastCompleted = DateTime.UtcNow;
        }

        private DateTime _lastCompleted = DateTime.MinValue;

        private void UpdateReceiveUi()
        {
            var now = DateTime.UtcNow;
            if ((now - _rateStamp).TotalSeconds >= 1)
            {
                double dt = (now - _rateStamp).TotalSeconds;
                _qrRate = (_qrCount - _qrCountShown) / dt;
                _qrCountShown = _qrCount;
                var scn = _scanner;
                if (scn != null)
                {
                    long fs = Interlocked.Read(ref scn.FramesSeen);
                    _camFps = (fs - _camFramesPrev) / dt;
                    _camFramesPrev = fs;
                }
                _rateStamp = now;
            }

            CheckCameraHealth(now);

            if (_camRunning && _camProblem != null)
            {
                _lblSeen.Text = "⚠ " + _camProblem + " – kamera ayarlarını kontrol edin";
                _lblSeen.BackColor = Color.FromArgb(245, 170, 160);
            }
            else if (_camRunning && !_camSwitching && (now - _camStart).TotalSeconds < 4 && _scanner != null && Interlocked.Read(ref _scanner.FramesDecoded) == 0)
            {
                _lblSeen.Text = "Kamera açılıyor…";
                _lblSeen.BackColor = Color.Gainsboro;
            }
            else if (_camRunning && !_camSwitching)
            {
                if ((now - _lastNewFrame).TotalMilliseconds < 400)
                {
                    _lblSeen.Text = "● Yeni kare alındı";
                    _lblSeen.BackColor = Color.FromArgb(150, 230, 150);
                }
                else if ((now - _lastQrSeen).TotalMilliseconds < 700)
                {
                    _lblSeen.Text = "● QR okunuyor";
                    _lblSeen.BackColor = Color.FromArgb(200, 235, 200);
                }
                else
                {
                    _lblSeen.Text = "QR aranıyor… (kamerayı ekrana tutun, yansıma olmasın)";
                    _lblSeen.BackColor = Color.FromArgb(250, 230, 170);
                }
            }

            var s = _receiver.Current;
            if (s != null)
            {
                int pct = s.Total == 0 ? 0 : (int)(1000L * s.Count / s.Total);
                _progress.Value = Math.Min(_progress.Maximum, Math.Max(0, pct));
                string head = s.Header == null
                    ? "başlık bekleniyor"
                    : (s.Header.IsFile ? "📄 " + s.Header.Name : "✎ metin") + " – " + Util.FormatSize(s.Header.OriginalLength);
                _lblRecvStatus.Text = $"Alınıyor: {s.Count} / {s.Total} kare  ({pct / 10}%)\n{head}";
                _lblRecvStatus.ForeColor = Color.FromArgb(0, 70, 140);
                var missing = s.Missing().ToList();
                if (missing.Count == 0 && s.Header == null) _txtMissing.Text = "Tüm veri kareleri alındı, başlık karesi bekleniyor";
                else _txtMissing.Text = missing.Count == 0 ? "" : Protocol.FormatRanges(missing, 60);
            }
            else if ((now - _lastCompleted).TotalSeconds > 4 && _lstReceived.Items.Count == 0)
            {
                _lblRecvStatus.Text = _camRunning ? "Gönderim bekleniyor…" : "Kamerayı başlatın";
                _lblRecvStatus.ForeColor = Color.Black;
                _progress.Value = 0;
            }

            string err = _receiver.VerifyFailures > 0 ? $"   •   Doğrulama hatası: {_receiver.VerifyFailures} ({_receiver.LastError})" : "";
            string cam = "";
            var sc = _scanner;
            if (sc != null && _camRunning)
            {
                cam = $"\n{sc.StartInfo}\nKamera: {_camFps:0} fps, {Interlocked.Read(ref sc.FramesDecoded)} görüntü, ekranda {_previewShown}" +
                      (sc.LastBrightness >= 0 ? $", parlaklık {sc.LastBrightness}" : "") +
                      (sc.LastFrameInfo != null ? $", {sc.LastFrameInfo}" : "") +
                      (Interlocked.Read(ref sc.FramesRepaired) > 0 ? ", MJPEG onarıldı" : "") +
                      (Interlocked.Read(ref sc.FramesFailed) > 0 ? $"\nÇözülemeyen kare: {Interlocked.Read(ref sc.FramesFailed)} – {sc.LastError}" : "");
            }
            _lblStats.Text = $"Okunan QR: {_qrRate:0.0}/sn   •   Bozuk kare (CRC): {_receiver.CrcErrors}" +
                             (s != null ? $"   •   Tekrar: {s.Duplicates}" : "") + err + cam;
        }

        private ReceivedItem SelectedItem => _lstReceived.SelectedItem as ReceivedItem;

        private void ShowSelectedItem()
        {
            var it = SelectedItem;
            _btnCopy.Enabled = _btnSave.Enabled = it != null;
            if (it == null) { _txtReceived.Text = ""; return; }
            if (it.IsFile)
            {
                _txtReceived.Text = $"Dosya: {it.Name}\r\nBoyut: {Util.FormatSize(it.Data.Length)} ({it.Data.Length} bayt)\r\n" +
                                    $"SHA-256: {BitConverter.ToString(Protocol.Sha256(it.Data)).Replace("-", "").ToLowerInvariant()}\r\n\r\n" +
                                    "Kaydetmek için “Kaydet…” düğmesine basın.";
                _btnCopy.Text = "📋 Dosyayı panoya kopyala";
            }
            else
            {
                _txtReceived.Text = it.Text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                _btnCopy.Text = "📋 Panoya kopyala";
            }
        }

        private void CopySelected()
        {
            var it = SelectedItem;
            if (it == null) return;
            try
            {
                if (it.IsFile)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "Kvanity", it.Session.ToString("x8"));
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, SafeFileName(it.Name));
                    File.WriteAllBytes(path, it.Data);
                    var col = new System.Collections.Specialized.StringCollection { path };
                    Clipboard.SetFileDropList(col);
                }
                else Clipboard.SetText(it.Text.Length == 0 ? " " : it.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Kopyalanamadı: " + ex.Message, "Kvanity");
            }
        }

        private void SaveSelected()
        {
            var it = SelectedItem;
            if (it == null) return;
            using (var dlg = new SaveFileDialog
            {
                FileName = it.IsFile ? SafeFileName(it.Name) : "alinan_metin_" + it.Time.ToString("yyyyMMdd_HHmmss") + ".txt",
                Title = "Kaydet",
                OverwritePrompt = true,
            })
            {
                if (!it.IsFile) dlg.Filter = "Metin dosyası (*.txt)|*.txt|Tüm dosyalar (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllBytes(dlg.FileName, it.Data);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Kaydedilemedi: " + ex.Message, "Kvanity", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "alinan_dosya.bin";
            name = Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (string.IsNullOrWhiteSpace(name) || name.Trim('.').Length == 0) name = "alinan_dosya.bin";
            return name;
        }
    }

    /// <summary>QR kodu ekranin tamamina yayan kenarliksiz pencere. Esc / tiklama ile kapanir.</summary>
    internal sealed class FullscreenQrForm : Form
    {
        private readonly PictureBox _pic;
        private readonly Label _lbl;

        public FullscreenQrForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            _lbl = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Color.FromArgb(40, 40, 40),
            };
            _pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.White };
            Controls.Add(_pic);
            Controls.Add(_lbl);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F11) Close(); };
            _pic.Click += (s, e) => Close();
            FormClosed += (s, e) => { _pic.Image?.Dispose(); };
        }

        public void ShowMatrix(ZXing.Common.BitMatrix m, string caption)
        {
            int size = Math.Min(_pic.ClientSize.Width, _pic.ClientSize.Height);
            if (size > 20)
            {
                var bmp = QrRenderer.Render(m, size);
                var old = _pic.Image;
                _pic.Image = bmp;
                old?.Dispose();
            }
            _lbl.Text = caption + "      (Esc: kapat)";
        }
    }
}
