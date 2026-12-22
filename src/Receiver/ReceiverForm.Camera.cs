using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kvanity
{
    internal sealed partial class ReceiverForm
    {
        private CameraScanner _scanner;
        private bool _camRunning, _camSwitching, _refreshing;
        private readonly StringBuilder _camListLog = new StringBuilder();
        private readonly List<string> _camLog = new List<string>();

        // Settings tried one after the other until one gives a picture
        private List<(CameraInfo Cam, FormatInfo Fmt)> _camAttempts = new List<(CameraInfo, FormatInfo)>();
        private int _camAttempt;
        private DateTime _camStart;
        private bool _camChecked;
        private string _camProblem;

        private DateTime _rateStamp = DateTime.UtcNow;
        private long _camFramesPrev, _previewShown;
        private double _camFps;
        private int _stalledSeconds;

        private static string CameraKey(CameraInfo c) => c.Backend + "|" + c.Name;

        // ---------------------------------------------------------------- choosing

        private async Task RefreshCameras(bool start)
        {
            if (_camRunning || _refreshing || _camSwitching) return;
            _refreshing = true;
            _view.SetState(ViewState.Opening, "Looking for cameras");
            UpdateCameraButtons();
            _camListLog.Clear();
            var cams = new List<CameraInfo>();
            try { cams = await CameraScanner.ListCamerasAsync(_camListLog); }
            catch (Exception ex) { _camListLog.AppendLine("  Listing failed: " + ex); }
            finally { _refreshing = false; }
            if (IsDisposed) return;

            string last = Settings.Get("camera");
            _camera.SetItems(cams, cams.Count == 0 ? -1 : Math.Max(0, cams.FindIndex(c => CameraKey(c) == last)));
            FillQualities(Settings.Get("resolution"));
            ShowCameraOff();
            UpdateCameraButtons();
            if (start && cams.Count > 0) await StartCamera();
        }

        private void FillQualities(string preferred)
        {
            if (!(_camera.SelectedItem is CameraInfo cam)) { _quality.SetItems(new object[0]); return; }
            var formats = CameraScanner.ListFormats(cam);
            int i = formats.FindIndex(f => f.ToString() == preferred);
            _quality.SetItems(formats, i >= 0 ? i : CameraScanner.PickDefaultFormat(formats));
        }

        private static string NameKey(string n) => new string((n ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static bool SameCamera(CameraInfo a, CameraInfo b)
        {
            string x = NameKey(a.Name), y = NameKey(b.Name);
            return x.Length > 0 && y.Length > 0 && (x == y || x.Contains(y) || y.Contains(x));
        }

        private void UpdateCameraButtons()
        {
            bool busy = _camSwitching || _refreshing;
            _camera.Enabled = _quality.Enabled = !busy && _camera.Items.Count > 0;
            _camButton.Enabled = !busy;
            _camButton.Text = _camRunning ? "Stop camera" : _camera.Items.Count == 0 ? "Look again" : "Start camera";
            _camButton.Glyph = _camRunning ? Icon24.Stop : _camera.Items.Count == 0 ? Icon24.Refresh : Icon24.Camera;
            _camButton.Kind = _camRunning ? BtnKind.Secondary : BtnKind.Primary;
            _camButton.Invalidate();
            Native.KeepScreenOn(_camRunning);
        }

        private void ShowCameraOff()
        {
            if (_camera.Items.Count == 0) _view.SetState(ViewState.Problem, "No camera found", "Plug in a camera. It is picked up by itself.");
            else _view.SetState(ViewState.Off, "Camera is off", "Start the camera to receive.");
        }

        private void ShowOptions()
        {
            bool auto = Settings.Get("autostart", "1") == "1", mirror = Mirror;
            Menus.Show(_more, new[]
            {
                new MenuEntry { Text = "Start camera when the app opens", Checked = auto, Run = () => Settings.Set("autostart", auto ? "0" : "1") },
                new MenuEntry { Text = "Mirror the picture", Checked = mirror, Run = () => Settings.Set("mirror", mirror ? "0" : "1") },
                MenuEntry.Separator,
                new MenuEntry { Text = "Camera privacy settings", Run = OpenCameraPrivacySettings },
                new MenuEntry { Text = "Copy diagnostic report", Run = CopyDiagnostics },
            }, false);
        }

        private static bool Mirror => Settings.Get("mirror", "0") == "1";

        // ---------------------------------------------------------------- running

        private async Task Restart()
        {
            if (_camRunning) await StartCamera();
        }

        private async Task StartCamera()
        {
            if (_camSwitching || !(_camera.SelectedItem is CameraInfo cam) || !(_quality.SelectedItem is FormatInfo fmt)) return;

            // If the chosen setting gives no picture, these are tried in turn:
            //  1) the same camera through the other Windows interfaces
            //  2) another picture format (MJPEG or uncompressed) on the fallback interfaces
            var all = _camera.Items.OfType<CameraInfo>().ToList();
            var cams = new List<CameraInfo> { cam };
            cams.AddRange(all.Where(c => c != cam && SameCamera(c, cam)));
            if (cams.Count == 1) cams.AddRange(all.Where(c => c != cam && c.Kind != cam.Kind)); // names did not match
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
            _camLog.Clear();
            Notice.Visible = false;
            await StartAttempt();
        }

        private async Task StartAttempt()
        {
            var (cam, fmt) = _camAttempts[_camAttempt];
            _camSwitching = true;
            UpdateCameraButtons();
            try
            {
                var old = _scanner;
                _scanner = null;
                if (old != null) await Task.Run(() => old.Dispose());
                if (IsDisposed) return;

                var sc = new CameraScanner { MaxCodes = MaxCodes };
                sc.QrDecoded += text => Post(() => OnQr(text));
                _scanner = sc;
                _camLog.Add($"Attempt {_camAttempt + 1}: {cam}, {fmt}");
                _view.SetState(ViewState.Opening, "Opening the camera", cam.Name);
                await sc.StartAsync(cam, fmt);
                if (IsDisposed) { sc.Dispose(); return; }
                _camLog.Add("  opened: " + sc.StartInfo);

                _camRunning = true;
                _camStart = DateTime.UtcNow;
                _camChecked = false;
                _camProblem = null;
                _camFramesPrev = 0;
                _stalledSeconds = 0;
                if (_camera.SelectedItem != cam) _camera.SelectedIndex = _camera.Items.ToList().IndexOf(cam);
                FillQualities(fmt.ToString());
            }
            catch (CameraAccessDeniedException ex)
            {
                _camLog.Add("  ACCESS DENIED: " + ex.InnerException?.Message);
                CameraFailed();
                Notice.Open("Windows is blocking the camera for this app",
                    "In camera privacy settings, turn on camera access, then “Let apps access your camera”, then “Let desktop apps access your camera”. Then start the camera again.",
                    ("Open privacy settings", OpenCameraPrivacySettings), ("Try again", TryAgain));
            }
            catch (Exception ex)
            {
                _camLog.Add("  failed to open: " + ex.GetType().Name + ": " + ex.Message);
                if (_camAttempt + 1 < _camAttempts.Count && !IsDisposed)
                {
                    _camAttempt++;
                    await StartAttempt();
                    return;
                }
                CameraFailed();
                ShowCameraProblem("The camera could not be opened", ex.Message);
            }
            finally
            {
                _camSwitching = false;
                if (!IsDisposed) UpdateCameraButtons();
            }
        }

        private async void TryAgain() { _camRunning = false; await StartCamera(); }

        private void CameraFailed()
        {
            _camRunning = false;
            var sc = _scanner;
            _scanner = null;
            sc?.Dispose();
            ClearPicture();
            _view.SetState(ViewState.Problem, "No picture from the camera", "See the message above.");
        }

        private void ClearPicture()
        {
            var old = _view.Image;
            _view.Image = null;
            old?.Dispose();
        }

        private async Task StopCamera()
        {
            _camSwitching = true;
            _camRunning = false;
            UpdateCameraButtons();
            var sc = _scanner;
            _scanner = null;
            if (sc != null) await Task.Run(() => sc.Dispose());
            _camSwitching = false;
            if (IsDisposed) return;
            _camProblem = null;
            ClearPicture();
            ShowCameraOff();
            UpdateCameraButtons();
            UpdateProgress();
        }

        /// <summary>Puts the newest camera frame on screen, 20 times a second.</summary>
        private void ShowLatestCameraFrame()
        {
            var sc = _scanner;
            if (sc == null) return;
            var bmp = sc.TakeLatestFrame();
            if (bmp == null) return;
            if (!_camRunning) { bmp.Dispose(); return; }
            if (Mirror) bmp.RotateFlip(System.Drawing.RotateFlipType.RotateNoneFlipX);
            var old = _view.Image;
            _view.Image = bmp;
            old?.Dispose();
            _previewShown++;
        }

        // ---------------------------------------------------------------- health

        /// <summary>A few seconds after opening, checks that a real picture is arriving.</summary>
        private void CheckCameraHealth(DateTime now)
        {
            var sc = _scanner;
            if (sc == null || !_camRunning || _camSwitching || _camChecked) return;
            if ((now - _camStart).TotalSeconds < 4) return;
            _camChecked = true;

            string problem = null;
            if (Interlocked.Read(ref sc.FramesSeen) == 0)
                problem = "The camera is not sending any pictures" + (sc.LastError != null ? " (" + sc.LastError + ")" : "");
            else if (Interlocked.Read(ref sc.FramesDecoded) == 0)
                problem = "The camera picture could not be read (" + (sc.LastError ?? "unknown error") + ")";
            else if (sc.LastBrightness >= 0 && sc.LastBrightness < 8)
                problem = "The camera picture is completely black";

            _camLog.Add($"  after 4 s: {Interlocked.Read(ref sc.FramesSeen)} frames in, {Interlocked.Read(ref sc.FramesDecoded)} decoded, " +
                        $"{Interlocked.Read(ref sc.FramesFailed)} failed, brightness {sc.LastBrightness}" + (sc.LastError != null ? ", last error: " + sc.LastError : ""));
            if (problem == null)
            {
                // This works on this PC: start with it next time.
                var ok = _camAttempts[_camAttempt];
                Settings.Set("camera", CameraKey(ok.Cam));
                Settings.Set("resolution", ok.Fmt);
                return;
            }
            _camLog.Add("  problem: " + problem);

            if (_camAttempt + 1 < _camAttempts.Count)
            {
                _camAttempt++;
                _ = StartAttempt();
                return;
            }
            _camProblem = problem;
            ShowCameraProblem(problem, null);
        }

        private void ShowCameraProblem(string problem, string detail)
        {
            Notice.Open(problem, (detail == null ? "" : detail.TrimEnd('.') + ". ") +
                "Close other apps that use the camera (Teams, Zoom, Skype), check the lens cover and the camera key on the keyboard, then try again.",
                ("Try again", TryAgain), ("Privacy settings", OpenCameraPrivacySettings), ("Copy diagnostic report", CopyDiagnostics));
        }

        private void UpdateCameraState()
        {
            var now = DateTime.UtcNow;
            var sc = _scanner;
            double dt = (now - _rateStamp).TotalSeconds;
            if (dt >= 1)
            {
                _rateStamp = now;
                if (sc != null && _camRunning && !_camSwitching)
                {
                    long seen = Interlocked.Read(ref sc.FramesSeen);
                    _camFps = (seen - _camFramesPrev) / dt;
                    _stalledSeconds = seen == _camFramesPrev ? _stalledSeconds + 1 : 0;
                    _camFramesPrev = seen;
                    if (_camChecked && _camProblem == null && _stalledSeconds >= 4)
                    {
                        _camLog.Add("  stopped sending frames after " + (int)(now - _camStart).TotalSeconds + " s");
                        _camProblem = "The camera stopped sending pictures";
                        ShowCameraProblem(_camProblem, "It may have been unplugged or taken over by another app");
                    }
                    else if (_camProblem != null && _stalledSeconds == 0 && seen > 0 && sc.LastBrightness >= 8)
                    {
                        _camProblem = null;     // the picture is back
                        Notice.Visible = false;
                    }
                }
            }
            CheckCameraHealth(now);
            if (!_camRunning || _camSwitching) return;

            if (_camProblem != null) _view.SetState(ViewState.Problem, _camProblem);
            else if (_view.Image == null) _view.SetState(ViewState.Opening, "Opening the camera", (_camera.SelectedItem as CameraInfo)?.Name ?? "");
            else if ((now - _lastQrSeen).TotalMilliseconds < 900)
                _view.SetState(ViewState.Reading, (now - _lastNewFrame).TotalMilliseconds < 900 ? (sc != null && sc.LastCodeCount > 1 ? $"Receiving {sc.LastCodeCount} codes at once" : "Receiving") : _done != null ? "All received" : "Reading, waiting for missing codes");
            else _view.SetState(ViewState.Looking, _receiver.Current != null && _done == null ? "Code lost, point at the screen again" : "Looking for a code");
        }

        private static void OpenCameraPrivacySettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true }); }
            catch { }
        }

        // A camera was plugged in while none was available
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int deviceChange = 0x0219, nodesChanged = 7;
            if (m.Msg == deviceChange && m.WParam.ToInt64() == nodesChanged && !_camRunning && !_refreshing && !_camSwitching && _camera.Items.Count == 0)
                Post(async () => { await Task.Delay(1200); if (_camera.Items.Count == 0) await RefreshCameras(true); });
        }

        // ---------------------------------------------------------------- report

        private void CopyDiagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Brand.Name + " " + Brand.Version + " diagnostic report, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit"));
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    sb.AppendLine("Edition: " + k?.GetValue("ProductName") + " " + k?.GetValue("DisplayVersion") + " (build " + k?.GetValue("CurrentBuild") + ")");
            }
            catch { }
            sb.AppendLine(".NET: " + Environment.Version + ", processors: " + Environment.ProcessorCount + ", scale: " + Ui.Scale.ToString("0.##") + ", theme: " + Theme.Mode);
            sb.AppendLine("Camera permission: " + ReadConsent());
            sb.AppendLine().AppendLine("Cameras:").Append(_camListLog);
            sb.AppendLine().AppendLine("Attempts:");
            foreach (var l in _camLog) sb.AppendLine(l);
            var sc = _scanner;
            if (sc != null)
            {
                sb.AppendLine().AppendLine("Now: " + sc.StartInfo);
                sb.AppendLine($"  frames in: {Interlocked.Read(ref sc.FramesSeen)}, decoded: {Interlocked.Read(ref sc.FramesDecoded)}, failed: {Interlocked.Read(ref sc.FramesFailed)}, " +
                              $"MJPEG repaired: {Interlocked.Read(ref sc.FramesRepaired)}, brightness: {sc.LastBrightness}, {sc.LastFrameInfo}, {_camFps:0} fps");
                sb.AppendLine($"  shown: {_previewShown}, view: {_view.Width}×{_view.Height}, picture: {(_view.Image == null ? "none" : _view.Image.Width + "×" + _view.Image.Height)}");
                sb.AppendLine("  last error: " + (sc.LastError ?? "none"));
            }
            sb.AppendLine($"Codes read: {_qrCount}, at once: {_scanner?.LastCodeCount ?? 0} of up to {MaxCodes}, rejected by CRC: {_receiver.CrcErrors}, failed checks: {_receiver.VerifyFailures}" + (_receiver.LastError == null ? "" : " (" + _receiver.LastError + ")"));
            try { Clipboard.SetText(sb.ToString()); Say("Diagnostic report copied"); }
            catch (Exception ex) { Notice.Open("Could not copy the report", ex.Message); }
        }

        private static string ReadConsent()
        {
            string Read(Microsoft.Win32.RegistryKey root, string path)
            {
                try { using (var k = root.OpenSubKey(path)) return k?.GetValue("Value") as string ?? "not set"; }
                catch { return "unknown"; }
            }
            const string b = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
            return "PC " + Read(Microsoft.Win32.Registry.LocalMachine, b) + ", user " + Read(Microsoft.Win32.Registry.CurrentUser, b) +
                   ", desktop apps " + Read(Microsoft.Win32.Registry.CurrentUser, b + @"\NonPackaged");
        }
    }
}
