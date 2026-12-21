using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlashCap;
using FlashCap.Devices;

namespace Kvanity
{
    public enum CameraKind
    {
        /// <summary>Windows'un kendi kamera altyapisi (MediaCapture) – Kamera uygulamasi, Skype, Teams bunu kullanir.</summary>
        Windows,
        /// <summary>FlashCap uzerinden Media Foundation / DirectShow (yedek).</summary>
        FlashCap,
        /// <summary>Test: KVANITY_TEST_CAMERA ortam degiskenindeki klasorden resim okur.</summary>
        TestFolder,
    }

    public sealed class CameraInfo
    {
        public CameraKind Kind;
        public string Name;
        // Windows
        public string GroupId;
        public string SourceId;
        // FlashCap
        public CaptureDeviceDescriptor Descriptor;

        public string Backend
        {
            get
            {
                if (Kind == CameraKind.Windows) return "Windows Kamera";
                if (Kind == CameraKind.TestFolder) return "Test klasörü";
                switch (Descriptor.DeviceType)
                {
                    case DeviceTypes.MediaFoundation: return "Yedek: Media Foundation";
                    case DeviceTypes.DirectShow: return "Yedek: DirectShow";
                    case DeviceTypes.VideoForWindows: return "Yedek: VFW";
                    default: return "Yedek: " + Descriptor.DeviceType;
                }
            }
        }

        public override string ToString() => Name + "   [" + Backend + "]";
    }

    public sealed class FormatInfo
    {
        // FlashCap
        public VideoCharacteristics Characteristics;
        // Windows: hedef cozunurluk (0 = otomatik ~1280x720)
        public int TargetWidth, TargetHeight;
        public string Label;

        public override string ToString()
        {
            if (Label != null) return Label;
            var c = Characteristics;
            string pf = c.PixelFormat == PixelFormats.JPEG ? "MJPEG" : c.PixelFormat.ToString();
            return $"{c.Width}×{c.Height}  {CameraScanner.Fps(c):0.#} fps  {pf}";
        }
    }

    internal interface ICaptureBackend
    {
        Task StopAsync();
    }

    public sealed class CameraAccessDeniedException : Exception
    {
        public CameraAccessDeniedException(Exception inner)
            : base("Windows bu uygulamanın kameraya erişmesini engelliyor (gizlilik ayarı).", inner) { }
    }

    /// <summary>
    /// Kameradan kare alir, QR cozumunu arka planda (birden fazla cekirdekte) yapar.
    /// Cozum yetismezse gelen kareler atlanir; kamera hic bekletilmez.
    /// Tani bilgisi toplar: gelen/cozulebilen kare sayisi, ortalama parlaklik, son hata.
    /// </summary>
    public sealed class CameraScanner : IDisposable
    {
        // =====================================================================
        //  Kamera listeleme
        // =====================================================================

        public static async Task<List<CameraInfo>> ListCamerasAsync(StringBuilder log)
        {
            var result = new List<CameraInfo>();

            string testDir = Environment.GetEnvironmentVariable("KVANITY_TEST_CAMERA");
            if (!string.IsNullOrEmpty(testDir) && Directory.Exists(testDir))
                result.Add(new CameraInfo { Kind = CameraKind.TestFolder, Name = "Test: " + testDir, GroupId = testDir });

            // 1) Windows MediaCapture (ayri metotta: API yoksa yalnizca bu kisim basarisiz olur)
            try
            {
                await ListWindowsCamerasAsync(result, log);
            }
            catch (Exception ex)
            {
                log?.AppendLine("  Windows kamera listesi alınamadı: " + ex.GetType().Name + ": " + ex.Message);
            }

            // 2) Yedek: FlashCap (Media Foundation, DirectShow)
            var fc = new List<CaptureDeviceDescriptor>();
            try { fc.AddRange(new MediaFoundationDevices().EnumerateDescriptors()); }
            catch (Exception ex) { log?.AppendLine("  Media Foundation: " + ex.Message); }
            try { fc.AddRange(new DirectShowDevices().EnumerateDescriptors()); }
            catch (Exception ex) { log?.AppendLine("  DirectShow: " + ex.Message); }
            if (result.Count == 0 && fc.Count == 0)
            {
                try { fc.AddRange(new CaptureDevices().EnumerateDescriptors()); }
                catch (Exception ex) { log?.AppendLine("  Varsayılan: " + ex.Message); }
            }
            foreach (var d in fc)
                log?.AppendLine($"  Yedek aygıt: {d.Name} [{d.DeviceType}] – {d.Characteristics.Count(Usable)} biçim");

            result.AddRange(fc
                .Where(d => d.Characteristics.Any(Usable))
                .OrderBy(d => d.DeviceType == DeviceTypes.MediaFoundation ? 0 : d.DeviceType == DeviceTypes.DirectShow ? 1 : 2)
                .Select(d => new CameraInfo { Kind = CameraKind.FlashCap, Name = d.Name, Descriptor = d }));
            return result;
        }

        /// <summary>Windows API'si olmayan sistemde yalnizca bu cagri basarisiz olur (JIT burada patlar).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Task ListWindowsCamerasAsync(List<CameraInfo> result, StringBuilder log) => WinRtCapture.ListAsync(result, log);

        private static bool Usable(VideoCharacteristics c) => c.PixelFormat != PixelFormats.Unknown && c.Width > 0 && c.Height > 0;

        public static List<FormatInfo> ListFormats(CameraInfo cam)
        {
            if (cam.Kind == CameraKind.TestFolder)
                return new List<FormatInfo> { new FormatInfo { Label = "Dosyalar, 15 fps" } };
            if (cam.Kind == CameraKind.Windows)
            {
                return new List<FormatInfo>
                {
                    new FormatInfo { Label = "Otomatik (≈1280×720)" },
                    new FormatInfo { Label = "640×480", TargetWidth = 640, TargetHeight = 480 },
                    new FormatInfo { Label = "1280×720", TargetWidth = 1280, TargetHeight = 720 },
                    new FormatInfo { Label = "1920×1080", TargetWidth = 1920, TargetHeight = 1080 },
                };
            }
            return cam.Descriptor.Characteristics
                .Where(Usable)
                .GroupBy(c => (c.Width, c.Height, c.PixelFormat, Fps: Math.Round(Fps(c), 1)))
                .Select(g => g.First())
                .OrderByDescending(c => c.Width * c.Height)
                .ThenByDescending(Fps)
                .Select(c => new FormatInfo { Characteristics = c })
                .ToList();
        }

        public static double Fps(VideoCharacteristics c) =>
            c.FramesPerSecond.Denominator == 0 ? 0 : (double)c.FramesPerSecond.Numerator / c.FramesPerSecond.Denominator;

        /// <summary>QR icin makul varsayilan: 1280x720 civari, en az 15 fps, sikistirilmamis tercihli.</summary>
        public static int PickDefaultFormat(List<FormatInfo> formats, ICollection<int> exclude = null)
        {
            int best = -1;
            double bestScore = double.MinValue;
            for (int i = 0; i < formats.Count; i++)
            {
                if (exclude != null && exclude.Contains(i)) continue;
                if (formats[i].Label != null) return i;          // Windows: "Otomatik"
                var c = formats[i].Characteristics;
                double px = c.Width * (double)c.Height;
                double score = -Math.Abs(Math.Log(px / (1280.0 * 720.0)));
                if (px > 1920.0 * 1080.0) score -= 1.0;
                if (px < 640.0 * 480.0) score -= 0.5;
                double fps = Fps(c);
                if (fps < 14.5) score -= 1.5;
                if (fps > 61) score -= 0.2;
                if (c.PixelFormat == PixelFormats.JPEG || c.PixelFormat == PixelFormats.PNG) score -= 0.3;
                if (score > bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        // =====================================================================
        //  Calisma
        // =====================================================================

        private CaptureDevice _fcDevice;
        private ICaptureBackend _win;

        private Bitmap _latest;   // on izleme icin en son kare (arayuz TakeLatestFrame ile alir)
        private volatile bool _running;
        internal bool Running => _running;
        private readonly QrDecoder[] _decoders;
        private readonly Stack<int> _freeDecoders = new Stack<int>();

        /// <summary>Cozulmus QR metni (arka plan is parcaciginda cagrilir).</summary>
        public event Action<string> QrDecoded;
        /// <summary>
        /// En son islenen kareyi alir (sahiplik cagirana gecer); yeni kare yoksa null.
        /// Arayuz bunu bir zamanlayiciyla cagirir: zaman hesabi / bayrak yok, takilamaz.
        /// </summary>
        public Bitmap TakeLatestFrame() => Interlocked.Exchange(ref _latest, null);

        // ---- Tani bilgileri ----
        public long FramesSeen;          // kameradan gelen tum kareler
        public long FramesDecoded;       // goruntuye cevrilebilen kareler
        public long FramesFailed;        // goruntuye cevrilemeyen kareler
        public long FramesRepaired;      // Huffman tablosu eklenerek kurtarilan MJPEG kareleri
        public volatile int LastBrightness = -1;   // 0-255
        public volatile string LastError;
        public volatile string LastFrameInfo;
        public string StartInfo;         // acilista secilen gercek bicim / mod

        public CameraScanner()
        {
            int workers = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            _decoders = new QrDecoder[workers];
            for (int i = 0; i < workers; i++) { _decoders[i] = new QrDecoder(); _freeDecoders.Push(i); }
        }

        public async Task StartAsync(CameraInfo cam, FormatInfo fmt)
        {
            await StopAsync();
            _running = true;
            if (cam.Kind == CameraKind.Windows) await StartWindowsAsync(cam, fmt);
            else if (cam.Kind == CameraKind.TestFolder) StartTestFolder(cam.GroupId);
            else await StartFlashCapAsync(cam, fmt);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private Task StartWindowsAsync(CameraInfo cam, FormatInfo fmt)
        {
            var w = new WinRtCapture(this);
            _win = w;
            return w.StartAsync(cam, fmt);
        }

        internal void CountFrame() => Interlocked.Increment(ref FramesSeen);
        internal void CountFailed() => Interlocked.Increment(ref FramesFailed);

        internal void ProcessBgra(byte[] pixels, int w, int h, int slot)
        {
            Bitmap bmp = null;
            try
            {
                if (w <= 0 || h <= 0 || pixels.Length < w * h * 4) throw new InvalidOperationException($"Geçersiz kare boyutu {w}×{h}, {pixels.Length} bayt");
                int stride = pixels.Length / h;
                bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                var dd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                long sum = 0, count = 0;
                try
                {
                    var drow = new byte[dd.Stride];
                    for (int y = 0; y < h; y++)
                    {
                        int si = y * stride;
                        bool sample = (y & 7) == 0;
                        for (int x = 0, di = 0; x < w; x++, si += 4, di += 3)
                        {
                            byte b = pixels[si], g = pixels[si + 1], r = pixels[si + 2];
                            drow[di] = b; drow[di + 1] = g; drow[di + 2] = r;
                            if (sample && (x & 7) == 0) { sum += (r * 299 + g * 587 + b * 114) / 1000; count++; }
                        }
                        Marshal.Copy(drow, 0, dd.Scan0 + y * dd.Stride, drow.Length);
                    }
                }
                finally { bmp.UnlockBits(dd); }
                LastBrightness = count == 0 ? 0 : (int)(sum / count);
                LastFrameInfo = $"{w}×{h}";
                Interlocked.Increment(ref FramesDecoded);
                bmp = Deliver(bmp, slot);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref FramesFailed);
                LastError = ex.Message;
            }
            finally
            {
                bmp?.Dispose();
                EndFrame(slot);
            }
        }

        // ---------------- Test klasoru ----------------

        private void StartTestFolder(string dir)
        {
            var files = Directory.GetFiles(dir).Where(f => new[] { ".png", ".jpg", ".jpeg", ".bmp" }
                .Contains(Path.GetExtension(f).ToLowerInvariant())).OrderBy(f => f).ToArray();
            if (files.Length == 0) throw new InvalidOperationException("Test klasöründe resim yok: " + dir);
            StartInfo = $"Test klasörü, {files.Length} resim";
            var t = new Thread(() =>
            {
                for (int i = 0; _running; i = (i + 1) % files.Length)
                {
                    Interlocked.Increment(ref FramesSeen);
                    if (TryBeginFrame(out int slot))
                    {
                        byte[] data = File.ReadAllBytes(files[i]);
                        Task.Run(() => ProcessEncoded(data, slot));
                    }
                    Thread.Sleep(66);
                }
            }) { IsBackground = true, Name = "Kvanity test kamera" };
            t.Start();
        }

        // ---------------- FlashCap (yedek) ----------------

        private async Task StartFlashCapAsync(CameraInfo cam, FormatInfo fmt)
        {
            PixelBufferArrivedDelegate handler = OnFlashCapFrame;
            // UI (STA) is parcaciginda acilir: bazi DirectShow/VFW suruculeri bunu bekler
            _fcDevice = await cam.Descriptor.OpenAsync(fmt.Characteristics, handler);
            await _fcDevice.StartAsync();
            StartInfo = $"{cam.Backend}, {fmt}";
        }

        private void OnFlashCapFrame(PixelBufferScope scope)
        {
            if (!_running) { scope.ReleaseNow(); return; }
            Interlocked.Increment(ref FramesSeen);
            if (!TryBeginFrame(out int slot)) { scope.ReleaseNow(); return; }

            byte[] image;
            try
            {
                image = scope.Buffer.CopyImage();
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref FramesFailed);
                LastError = "Kare kopyalanamadı: " + ex.Message;
                EndFrame(slot);
                return;
            }
            finally
            {
                scope.ReleaseNow();
            }

            Task.Run(() => ProcessEncoded(image, slot));
        }

        private void ProcessEncoded(byte[] image, int slot)
        {
            Bitmap bmp = null;
            try
            {
                bmp = LoadFrame(image);
                if (bmp == null) { Interlocked.Increment(ref FramesFailed); return; }
                Interlocked.Increment(ref FramesDecoded);
                bmp = Deliver(bmp, slot);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                bmp?.Dispose();
                EndFrame(slot);
            }
        }

        /// <summary>
        /// Kamera verisini (BMP / JPEG / PNG) opak 24 bit bitmap'e cevirir ve parlakligi olcer.
        /// MJPEG karelerinde Huffman tablosu yoksa (cok yaygin) standart tabloyu ekleyip tekrar dener.
        /// </summary>
        private Bitmap LoadFrame(byte[] data)
        {
            Bitmap src = TryLoad(data, out string err);
            if (src == null && Mjpeg.IsJpeg(data) && !Mjpeg.HasHuffmanTables(data))
            {
                var fixedJpeg = Mjpeg.InsertStandardHuffmanTables(data);
                if (fixedJpeg != null)
                {
                    src = TryLoad(fixedJpeg, out string err2);
                    if (src != null) Interlocked.Increment(ref FramesRepaired);
                    else err = err2;
                }
            }
            if (src == null)
            {
                string kind = Mjpeg.IsJpeg(data) ? "JPEG" : (data.Length > 1 && data[0] == 'B' && data[1] == 'M') ? "BMP" : "bilinmeyen";
                LastError = $"Kare görüntüye çevrilemedi ({kind}, {data.Length} bayt): {err}";
                return null;
            }
            using (src)
            {
                LastFrameInfo = $"{src.Width}×{src.Height} {src.PixelFormat}";
                return ToOpaque24(src);
            }
        }

        private static Bitmap TryLoad(byte[] data, out string error)
        {
            error = null;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms, false, true))
                    return new Bitmap(img);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>Alfa kanalini yok sayarak 24 bit kopya olusturur, ortalama parlakligi hesaplar.</summary>
        private Bitmap ToOpaque24(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            var rect = new Rectangle(0, 0, w, h);
            var dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var sd = src.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dd = dst.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            long sum = 0, count = 0;
            try
            {
                var srow = new byte[w * 4];
                var drow = new byte[dd.Stride];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(sd.Scan0 + y * sd.Stride, srow, 0, srow.Length);
                    bool sample = (y & 7) == 0;
                    for (int x = 0, si = 0, di = 0; x < w; x++, si += 4, di += 3)
                    {
                        byte b = srow[si], g = srow[si + 1], r = srow[si + 2];
                        drow[di] = b; drow[di + 1] = g; drow[di + 2] = r;
                        if (sample && (x & 7) == 0) { sum += (r * 299 + g * 587 + b * 114) / 1000; count++; }
                    }
                    Marshal.Copy(drow, 0, dd.Scan0 + y * dd.Stride, drow.Length);
                }
            }
            finally
            {
                src.UnlockBits(sd);
                dst.UnlockBits(dd);
            }
            LastBrightness = count == 0 ? 0 : (int)(sum / count);
            return dst;
        }

        // ---------------- Ortak ----------------

        /// <summary>Bu kare islenecek mi? (bos bir cozucu varsa)</summary>
        internal bool TryBeginFrame(out int slot)
        {
            slot = -1;
            lock (_freeDecoders)
            {
                if (_freeDecoders.Count > 0) slot = _freeDecoders.Pop();
            }
            return slot >= 0;
        }

        internal void EndFrame(int slot)
        {
            if (slot >= 0) lock (_freeDecoders) _freeDecoders.Push(slot);
        }

        /// <summary>QR cozer, sonra kareyi on izleme icin birakir. Sahiplik devredildiyse null doner.</summary>
        private Bitmap Deliver(Bitmap bmp, int slot)
        {
            if (slot >= 0 && _running)
            {
                string text = _decoders[slot].Decode(bmp);
                if (text != null && _running) QrDecoded?.Invoke(text);
            }
            if (!_running) return bmp;
            Interlocked.Exchange(ref _latest, bmp)?.Dispose();   // arayuzun almadigi eski kare atilir
            return null;
        }

        public async Task StopAsync()
        {
            _running = false;
            var w = _win; _win = null;
            var d = _fcDevice; _fcDevice = null;
            if (w != null) { try { await w.StopAsync().ConfigureAwait(false); } catch { } }
            if (d != null)
            {
                try { await d.StopAsync().ConfigureAwait(false); } catch { }
                try { d.Dispose(); } catch { }
            }
        }

        public void Dispose()
        {
            _running = false;
            try { StopAsync().Wait(3000); } catch { }
            Interlocked.Exchange(ref _latest, null)?.Dispose();
        }
    }
}
