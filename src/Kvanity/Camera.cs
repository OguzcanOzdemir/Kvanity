using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FlashCap;

namespace Kvanity
{
    public sealed class CameraInfo
    {
        public CaptureDeviceDescriptor Descriptor;
        public override string ToString() => Descriptor.Name + "  [" + Descriptor.DeviceType + "]";
    }

    public sealed class FormatInfo
    {
        public VideoCharacteristics Characteristics;
        public override string ToString()
        {
            var c = Characteristics;
            double fps = c.FramesPerSecond.Denominator == 0 ? 0 : (double)c.FramesPerSecond.Numerator / c.FramesPerSecond.Denominator;
            return $"{c.Width}×{c.Height}  {fps:0.#} fps  {c.PixelFormat}";
        }
    }

    /// <summary>
    /// Kameradan kare alir, QR cozumunu arka planda (birden fazla cekirdekte) yapar.
    /// Cozum yetismezse gelen kareler atlanir; kamera hic bekletilmez.
    /// </summary>
    public sealed class CameraScanner : IDisposable
    {
        public static List<CameraInfo> ListCameras()
        {
            var devices = new CaptureDevices();
            var all = devices.EnumerateDescriptors().ToList();
            // Windows'ta ayni kamera hem DirectShow hem VFW olarak gorunebilir: DirectShow'u one al
            return all
                .Where(d => d.Characteristics.Any(c => c.PixelFormat != PixelFormats.Unknown))
                .OrderBy(d => d.DeviceType == DeviceTypes.DirectShow ? 0 : 1)
                .Select(d => new CameraInfo { Descriptor = d })
                .ToList();
        }

        public static List<FormatInfo> ListFormats(CameraInfo cam)
        {
            return cam.Descriptor.Characteristics
                .Where(c => c.PixelFormat != PixelFormats.Unknown && c.Width > 0 && c.Height > 0)
                .GroupBy(c => (c.Width, c.Height, c.PixelFormat, Fps: Fps(c)))
                .Select(g => g.First())
                .OrderByDescending(c => c.Width * c.Height)
                .ThenByDescending(Fps)
                .Select(c => new FormatInfo { Characteristics = c })
                .ToList();
        }

        public static double Fps(VideoCharacteristics c) =>
            c.FramesPerSecond.Denominator == 0 ? 0 : (double)c.FramesPerSecond.Numerator / c.FramesPerSecond.Denominator;

        /// <summary>QR okumak icin makul varsayilan: 1280x720 civari, en az 15 fps, MJPEG tercihli.</summary>
        public static int PickDefaultFormat(List<FormatInfo> formats)
        {
            if (formats.Count == 0) return -1;
            int best = 0;
            double bestScore = double.MinValue;
            for (int i = 0; i < formats.Count; i++)
            {
                var c = formats[i].Characteristics;
                double px = c.Width * (double)c.Height;
                double score = -Math.Abs(Math.Log(px / (1280.0 * 720.0)));
                if (px > 1920.0 * 1080.0) score -= 1.0;
                double fps = Fps(c);
                if (fps < 14.5) score -= 1.5;
                if (fps > 61) score -= 0.2;
                if (c.PixelFormat == PixelFormats.JPEG) score += 0.15;
                if (score > bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        private CaptureDevice _device;
        private readonly int _workers;
        private int _previewBusy;
        private long _lastPreviewTicks;
        private volatile bool _running;
        private readonly QrDecoder[] _decoders;
        private readonly Stack<int> _freeDecoders = new Stack<int>();

        /// <summary>Cozulmus QR metni (arka plan is parcaciginda cagrilir).</summary>
        public event Action<string> QrDecoded;
        /// <summary>On izleme karesi (arka plan is parcaciginda; alan bitmap'i sahiplenir).</summary>
        public event Action<Bitmap> Preview;
        public event Action<string> Error;

        public long FramesSeen;
        public long FramesDecodedAttempted;

        public CameraScanner()
        {
            _workers = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            _decoders = new QrDecoder[_workers];
            for (int i = 0; i < _workers; i++) { _decoders[i] = new QrDecoder(); _freeDecoders.Push(i); }
        }

        public async Task StartAsync(CameraInfo cam, FormatInfo fmt)
        {
            await StopAsync().ConfigureAwait(false);
            _running = true;
            PixelBufferArrivedDelegate handler = OnFrame;
            _device = await cam.Descriptor.OpenAsync(fmt.Characteristics, handler).ConfigureAwait(false);
            await _device.StartAsync().ConfigureAwait(false);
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
            if (!_running) return;
            Interlocked.Increment(ref FramesSeen);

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
            if (slot < 0 && !wantPreview) return;

            byte[] image;
            try
            {
                image = scope.Buffer.CopyImage();
            }
            catch (Exception ex)
            {
                if (slot >= 0) lock (_freeDecoders) _freeDecoders.Push(slot);
                if (wantPreview) Interlocked.Exchange(ref _previewBusy, 0);
                Error?.Invoke(ex.Message);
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
                using (var ms = new MemoryStream(image))
                using (var tmp = (Bitmap)Image.FromStream(ms))
                {
                    // Akistan bagimsiz kopya (akis kapandiktan sonra da kullanilabilsin)
                    bmp = new Bitmap(tmp);
                }

                if (slot >= 0 && _running)
                {
                    Interlocked.Increment(ref FramesDecodedAttempted);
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
                Error?.Invoke(ex.Message);
            }
            finally
            {
                bmp?.Dispose();
                if (slot >= 0) lock (_freeDecoders) _freeDecoders.Push(slot);
                if (wantPreview) Interlocked.Exchange(ref _previewBusy, 0);
            }
        }

        public void Dispose()
        {
            _running = false;
            try { StopAsync().Wait(2000); } catch { }
        }
    }
}
