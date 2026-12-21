using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FlashCap;
using FlashCap.Devices;

namespace Kvanity
{
    public sealed class CameraInfo
    {
        public CaptureDeviceDescriptor Descriptor;

        public string Backend
        {
            get
            {
                switch (Descriptor.DeviceType)
                {
                    case DeviceTypes.MediaFoundation: return "Media Foundation";
                    case DeviceTypes.DirectShow: return "DirectShow";
                    case DeviceTypes.VideoForWindows: return "VFW (eski)";
                    default: return Descriptor.DeviceType.ToString();
                }
            }
        }

        public override string ToString() => Descriptor.Name + "   [" + Backend + "]";
    }

    public sealed class FormatInfo
    {
        public VideoCharacteristics Characteristics;
        public override string ToString()
        {
            var c = Characteristics;
            string pf = c.PixelFormat == PixelFormats.JPEG ? "MJPEG" : c.PixelFormat.ToString();
            return $"{c.Width}×{c.Height}  {CameraScanner.Fps(c):0.#} fps  {pf}";
        }
    }

    /// <summary>
    /// Kameradan kare alir, QR cozumunu arka planda (birden fazla cekirdekte) yapar.
    /// Cozum yetismezse gelen kareler atlanir; kamera hic bekletilmez.
    /// Ayrica tani bilgisi toplar: gelen/cozulebilen kare sayisi, ortalama parlaklik, son hata.
    /// </summary>
    public sealed class CameraScanner : IDisposable
    {
        /// <summary>
        /// Tum kameralari Media Foundation (Windows 10/11'in modern kamera altyapisi; Skype,
        /// Kamera uygulamasi vb. bunu kullanir) ve DirectShow uzerinden listeler.
        /// Ayni kamera iki kez gorunebilir; biri calismazsa digeri denenir.
        /// </summary>
        public static List<CameraInfo> ListCameras(out string errors)
        {
            var list = new List<CaptureDeviceDescriptor>();
            var errs = new List<string>();

            try { list.AddRange(new MediaFoundationDevices().EnumerateDescriptors()); }
            catch (Exception ex) { errs.Add("Media Foundation: " + ex.Message); }

            try { list.AddRange(new DirectShowDevices().EnumerateDescriptors()); }
            catch (Exception ex) { errs.Add("DirectShow: " + ex.Message); }

            bool anyModern = list.Any(d => d.Characteristics.Any(Usable));
            if (!anyModern)
            {
                // Son care: eski VFW ve platform varsayilani
                try { list.AddRange(new VideoForWindowsDevices().EnumerateDescriptors()); }
                catch (Exception ex) { errs.Add("VFW: " + ex.Message); }
                if (list.Count == 0)
                {
                    try { list.AddRange(new CaptureDevices().EnumerateDescriptors()); }
                    catch (Exception ex) { errs.Add(ex.Message); }
                }
            }

            errors = string.Join("; ", errs);
            return list
                .Where(d => d.Characteristics.Any(Usable))
                .OrderBy(d => d.DeviceType == DeviceTypes.MediaFoundation ? 0 : d.DeviceType == DeviceTypes.DirectShow ? 1 : 2)
                .ThenBy(d => d.Name)
                .Select(d => new CameraInfo { Descriptor = d })
                .ToList();
        }

        private static bool Usable(VideoCharacteristics c) => c.PixelFormat != PixelFormats.Unknown && c.Width > 0 && c.Height > 0;

        public static List<FormatInfo> ListFormats(CameraInfo cam)
        {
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

        /// <summary>
        /// QR okumak icin makul varsayilan: 1280x720 civari, en az 15 fps.
        /// Sikistirilmamis formatlar (YUYV/NV12) MJPEG'e tercih edilir: daha az bozulma, cozum hatasi yok.
        /// </summary>
        public static int PickDefaultFormat(List<FormatInfo> formats, ICollection<int> exclude = null)
        {
            int best = -1;
            double bestScore = double.MinValue;
            for (int i = 0; i < formats.Count; i++)
            {
                if (exclude != null && exclude.Contains(i)) continue;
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

        private CaptureDevice _device;
        private int _previewBusy;
        private long _lastPreviewTicks;
        private volatile bool _running;
        private readonly QrDecoder[] _decoders;
        private readonly Stack<int> _freeDecoders = new Stack<int>();

        /// <summary>Cozulmus QR metni (arka plan is parcaciginda cagrilir).</summary>
        public event Action<string> QrDecoded;
        /// <summary>On izleme karesi (arka plan is parcaciginda; alan bitmap'i sahiplenir).</summary>
        public event Action<Bitmap> Preview;

        // ---- Tani bilgileri ----
        public long FramesSeen;          // kameradan gelen tum kareler
        public long FramesDecoded;       // goruntuye cevrilebilen kareler
        public long FramesFailed;        // goruntuye cevrilemeyen kareler
        public long FramesRepaired;      // Huffman tablosu eklenerek kurtarilan MJPEG kareleri
        public volatile int LastBrightness = -1;   // 0-255, son karenin ortalama parlakligi
        public volatile string LastError;
        public volatile string LastFrameInfo;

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
            PixelBufferArrivedDelegate handler = OnFrame;
            // UI (STA) is parcaciginda acilir: bazi DirectShow/VFW suruculeri bunu bekler
            _device = await cam.Descriptor.OpenAsync(fmt.Characteristics, handler);
            await _device.StartAsync();
        }

        public async Task StopAsync()
        {
            _running = false;
            var d = _device;
            _device = null;
            if (d != null)
            {
                try { await d.StopAsync().ConfigureAwait(false); } catch { }
                try { d.Dispose(); } catch { }
            }
        }

        private void OnFrame(PixelBufferScope scope)
        {
            if (!_running) { scope.ReleaseNow(); return; }
            long seen = Interlocked.Increment(ref FramesSeen);

            int slot = -1;
            // On izleme en fazla ~15 fps: arayuzu bogmamak icin
            long now = Environment.TickCount;
            bool wantPreview = now - Interlocked.Read(ref _lastPreviewTicks) >= 66
                               && Interlocked.CompareExchange(ref _previewBusy, 1, 0) == 0;
            if (wantPreview) Interlocked.Exchange(ref _lastPreviewTicks, now);
            lock (_freeDecoders)
            {
                if (_freeDecoders.Count > 0) slot = _freeDecoders.Pop();
            }
            if (slot < 0 && !wantPreview) { scope.ReleaseNow(); return; }

            byte[] image;
            try
            {
                image = scope.Buffer.CopyImage();
            }
            catch (Exception ex)
            {
                if (slot >= 0) lock (_freeDecoders) _freeDecoders.Push(slot);
                if (wantPreview) Interlocked.Exchange(ref _previewBusy, 0);
                Interlocked.Increment(ref FramesFailed);
                LastError = "Kare kopyalanamadı: " + ex.Message;
                return;
            }
            finally
            {
                scope.ReleaseNow();
            }

            Task.Run(() => Process(image, slot, wantPreview));
        }

        private void Process(byte[] image, int slot, bool wantPreview)
        {
            Bitmap bmp = null;
            try
            {
                bmp = LoadFrame(image);
                if (bmp == null)
                {
                    Interlocked.Increment(ref FramesFailed);
                    return;
                }
                Interlocked.Increment(ref FramesDecoded);

                if (slot >= 0 && _running)
                {
                    string text = _decoders[slot].Decode(bmp);
                    if (text != null && _running) QrDecoded?.Invoke(text);
                }

                if (wantPreview && _running)
                {
                    var p = Preview;
                    if (p != null) { p(bmp); bmp = null; }
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                bmp?.Dispose();
                if (slot >= 0) lock (_freeDecoders) _freeDecoders.Push(slot);
                if (wantPreview) Interlocked.Exchange(ref _previewBusy, 0);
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
                return ToOpaque24(src, out int brightness);
            }
        }

        private static Bitmap TryLoad(byte[] data, out string error)
        {
            error = null;
            try
            {
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms, false, true))
                {
                    // Akistan bagimsiz kopya
                    return new Bitmap(img);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>Alfa kanalini yok sayarak 24 bit kopya olusturur, ortalama parlakligi hesaplar.</summary>
        private Bitmap ToOpaque24(Bitmap src, out int brightness)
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
            brightness = count == 0 ? 0 : (int)(sum / count);
            LastBrightness = brightness;
            return dst;
        }

        public void Dispose()
        {
            _running = false;
            try { StopAsync().Wait(3000); } catch { }
        }
    }
}
