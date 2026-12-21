using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Kvanity
{
    /// <summary>
    /// Windows'un kendi kamera altyapisi (MediaCapture + MediaFrameReader): Windows Kamera uygulamasi,
    /// Skype ve Teams ile ayni yol. Kamera izni kapaliysa acikca UnauthorizedAccessException verir.
    /// Windows API'sine bagli tum kod bu sinifta tutulur; API'si olmayan sistemde yalnizca bu kisim calismaz.
    /// </summary>
    internal sealed class WinRtCapture : ICaptureBackend
    {
        private readonly CameraScanner _o;
        private MediaCapture _mc;
        private MediaFrameReader _reader;

        public WinRtCapture(CameraScanner owner) { _o = owner; }

        public static async Task ListAsync(List<CameraInfo> result, StringBuilder log)
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            foreach (var g in groups)
            {
                var colors = g.SourceInfos.Where(i => i.SourceKind == MediaFrameSourceKind.Color).ToList();
                log?.AppendLine($"  Windows grubu: {g.DisplayName} – kaynaklar: " +
                    string.Join(", ", g.SourceInfos.Select(i => i.SourceKind + "/" + i.MediaStreamType)));
                var pick = colors.FirstOrDefault(i => i.MediaStreamType == MediaStreamType.VideoPreview)
                           ?? colors.FirstOrDefault(i => i.MediaStreamType == MediaStreamType.VideoRecord)
                           ?? colors.FirstOrDefault();
                if (pick == null) continue;
                result.Add(new CameraInfo { Kind = CameraKind.Windows, Name = g.DisplayName, GroupId = g.Id, SourceId = pick.Id });
            }
        }


        public async Task StartAsync(CameraInfo cam, FormatInfo fmt)
        {
            var group = await MediaFrameSourceGroup.FromIdAsync(cam.GroupId);
            if (group == null) throw new InvalidOperationException("Kamera artık bulunamıyor. “Yenile”ye basın.");

            MediaCapture mc = null;
            bool exclusive = true;
            foreach (var mode in new[] { MediaCaptureSharingMode.ExclusiveControl, MediaCaptureSharingMode.SharedReadOnly })
            {
                mc = new MediaCapture();
                mc.Failed += (s, e) => _o.LastError = $"Kamera hatası: {e.Message} (0x{e.Code:X8})";
                try
                {
                    await mc.InitializeAsync(new MediaCaptureInitializationSettings
                    {
                        SourceGroup = group,
                        SharingMode = mode,
                        MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                        StreamingCaptureMode = StreamingCaptureMode.Video,
                    });
                    exclusive = mode == MediaCaptureSharingMode.ExclusiveControl;
                    break;
                }
                catch (UnauthorizedAccessException ex)
                {
                    mc.Dispose();
                    throw new CameraAccessDeniedException(ex);
                }
                catch (Exception ex)
                {
                    mc.Dispose();
                    mc = null;
                    _o.LastError = $"Başlatma ({mode}): {ex.Message}";
                    if (mode == MediaCaptureSharingMode.SharedReadOnly) throw;
                    // Kamera baska bir uygulamada aciksa paylasimli modu dene
                }
            }
            _mc = mc;

            if (!mc.FrameSources.TryGetValue(cam.SourceId, out var source))
                source = mc.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (source == null) throw new InvalidOperationException("Kameranın renkli görüntü kaynağı bulunamadı.");

            if (exclusive)
            {
                var chosen = ChooseWindowsFormat(source, fmt);
                if (chosen != null)
                {
                    try { await source.SetFormatAsync(chosen); }
                    catch (Exception ex) { _o.LastError = "Biçim ayarlanamadı: " + ex.Message; }
                }
            }
            var cur = source.CurrentFormat;
            _o.StartInfo = $"Windows Kamera, {(exclusive ? "özel" : "paylaşımlı")} mod, " +
                        (cur?.VideoFormat != null ? $"{cur.VideoFormat.Width}×{cur.VideoFormat.Height} {cur.Subtype} " +
                         $"{(cur.FrameRate.Denominator == 0 ? 0 : (double)cur.FrameRate.Numerator / cur.FrameRate.Denominator):0.#} fps" : "biçim bilinmiyor");

            _reader = await mc.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _reader.FrameArrived += OnWindowsFrame;
            var status = await _reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException("Kamera akışı başlatılamadı: " + status +
                    (status == MediaFrameReaderStartStatus.ExclusiveControlNotAvailable ? " (kamera başka bir uygulamada açık)" : ""));
        }

        private static MediaFrameFormat ChooseWindowsFormat(MediaFrameSource source, FormatInfo fmt)
        {
            int tw = fmt?.TargetWidth > 0 ? fmt.TargetWidth : 1280;
            int th = fmt?.TargetHeight > 0 ? fmt.TargetHeight : 720;
            MediaFrameFormat best = null;
            double bestScore = double.MinValue;
            foreach (var f in source.SupportedFormats)
            {
                if (f.VideoFormat == null || f.VideoFormat.Width == 0) continue;
                double px = f.VideoFormat.Width * (double)f.VideoFormat.Height;
                double fps = f.FrameRate.Denominator == 0 ? 0 : (double)f.FrameRate.Numerator / f.FrameRate.Denominator;
                double score = -Math.Abs(Math.Log(px / (tw * (double)th)));
                if (fps < 14.5) score -= 1.5;
                if (fps > 61) score -= 0.2;
                if (score > bestScore) { bestScore = score; best = f; }
            }
            return best;
        }

        private void OnWindowsFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            if (!_o.Running) return;
            using (var frame = sender.TryAcquireLatestFrame())
            {
                if (frame == null) return;
                _o.CountFrame();
                if (!_o.TryBeginFrame(out int slot, out bool wantPreview)) return;

                byte[] pixels = null;
                int w = 0, h = 0;
                try
                {
                    var vf = frame.VideoMediaFrame;
                    SoftwareBitmap sb = vf?.SoftwareBitmap;
                    SoftwareBitmap owned = null;
                    if (sb == null && vf?.Direct3DSurface != null)
                        sb = owned = SoftwareBitmap.CreateCopyFromSurfaceAsync(vf.Direct3DSurface, BitmapAlphaMode.Ignore).AsTask().GetAwaiter().GetResult();
                    if (sb == null) throw new InvalidOperationException("Karede görüntü verisi yok");

                    if (sb.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
                    {
                        var conv = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                        owned?.Dispose();
                        sb = owned = conv;
                    }

                    w = sb.PixelWidth; h = sb.PixelHeight;
                    var buf = new Windows.Storage.Streams.Buffer((uint)(w * h * 4));
                    sb.CopyToBuffer(buf);
                    pixels = buf.ToArray();
                    owned?.Dispose();
                }
                catch (Exception ex)
                {
                    _o.CountFailed();
                    _o.LastError = "Kare okunamadı: " + ex.Message;
                    _o.EndFrame(slot, wantPreview);
                    return;
                }

                Task.Run(() => _o.ProcessBgra(pixels, w, h, slot, wantPreview));
            }
        }

        public async Task StopAsync()
        {
            var r = _reader; _reader = null;
            var mc = _mc; _mc = null;
            if (r != null)
            {
                try { r.FrameArrived -= OnWindowsFrame; await r.StopAsync().AsTask().ConfigureAwait(false); } catch { }
                try { r.Dispose(); } catch { }
            }
            if (mc != null) { try { mc.Dispose(); } catch { } }
        }
    }
}
