using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace Kvanity
{
    public static class QrRenderer
    {
        /// <summary>Metni QR modul matrisine cevirir (1 modul = 1 hucre, 4 modul sessiz bolge dahil).</summary>
        public static BitMatrix Encode(string text, ErrorCorrectionLevel ecc)
        {
            var hints = new Dictionary<EncodeHintType, object>
            {
                { EncodeHintType.ERROR_CORRECTION, ecc },
                { EncodeHintType.MARGIN, 4 },
            };
            return new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, hints);
        }

        /// <summary>Matrisi, verilen alana sigacak en buyuk tam sayi olcekle keskin (bulaniksiz) cizer.</summary>
        public static Bitmap Render(BitMatrix m, int maxSize)
        {
            int scale = Math.Max(1, maxSize / Math.Max(m.Width, m.Height));
            int w = m.Width * scale, h = m.Height * scale;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                var row = new int[w];
                for (int y = 0; y < m.Height; y++)
                {
                    for (int x = 0; x < m.Width; x++)
                    {
                        int c = m[x, y] ? unchecked((int)0xFF000000) : unchecked((int)0xFFFFFFFF);
                        for (int k = 0; k < scale; k++) row[x * scale + k] = c;
                    }
                    for (int k = 0; k < scale; k++)
                        Marshal.Copy(row, 0, data.Scan0 + (y * scale + k) * data.Stride, w);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }
    }

    /// <summary>
    /// Kamera karelerinden QR cozen yardimci. Her is parcacigi kendi ornegini kullanir.
    /// Once yerel esiklemeli (Hybrid), olmazsa genel histogramli binarizer ile dener:
    /// bulanik / dusuk cozunurluklu goruntulerde ikincisi belirgin sekilde daha basarili.
    /// </summary>
    public sealed class QrDecoder
    {
        private readonly BarcodeReader _primary;
        private readonly BarcodeReader _fallback;

        public QrDecoder()
        {
            _primary = new BarcodeReader { Options = Options(true) };
            _fallback = new BarcodeReader(null, null, ls => new GlobalHistogramBinarizer(ls)) { Options = Options(false) };
        }

        private static DecodingOptions Options(bool tryHarder) => new DecodingOptions
        {
            PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
            TryHarder = tryHarder,
            CharacterSet = "ISO-8859-1",
        };

        public string Decode(Bitmap bmp)
        {
            try
            {
                var r = _primary.Decode(bmp) ?? _fallback.Decode(bmp);
                return r?.Text;
            }
            catch
            {
                return null;
            }
        }
    }
}
