using System;
using System.Collections.Generic;
using System.Linq;
using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace Kvanity
{
    /// <summary>
    /// Reads several QR codes from one grey picture. The library's own multi reader mixes up the corner
    /// marks of neighbouring codes, so the codes are first told apart by the white space around them and
    /// each one is then enlarged and decoded alone.
    /// </summary>
    public static class MultiQrReader
    {
        // Block sizes in px. Small ones keep close codes apart, large ones hold together a code with big squares.
        private static readonly int[] Blocks = { 5, 10, 20 };
        private const int MinSide = 60;         // px; anything smaller cannot be a readable code

        private struct Box { public int X, Y, W, H; public bool Read; }

        private static bool Overlaps(Box a, Box b)
        {
            int cx = b.X + b.W / 2, cy = b.Y + b.H / 2, ax = a.X + a.W / 2, ay = a.Y + a.H / 2;
            return cx > a.X && cx < a.X + a.W && cy > a.Y && cy < a.Y + a.H || ax > b.X && ax < b.X + b.W && ay > b.Y && ay < b.Y + b.H;
        }

        private static bool Same(Box a, Box b) =>
            Math.Abs(a.X - b.X) <= 20 && Math.Abs(a.Y - b.Y) <= 20 && Math.Abs(a.X + a.W - b.X - b.W) <= 20 && Math.Abs(a.Y + a.H - b.Y - b.H) <= 20;

        private static readonly Dictionary<DecodeHintType, object> Hints = new Dictionary<DecodeHintType, object>
        {
            { DecodeHintType.TRY_HARDER, true }, { DecodeHintType.CHARACTER_SET, "ISO-8859-1" },
        };

        public static List<string> Read(byte[] grey, int w, int h, int max)
        {
            var found = new List<string>();
            var done = new List<Box>();
            foreach (int block in Blocks)
                foreach (var b in FindCandidates(grey, w, h, block).OrderByDescending(b => b.W * b.H).Take(max * 2))
                {
                    // Skip a spot that is already read, and one that failed with the same outline.
                    if (done.Any(d => d.Read ? Overlaps(d, b) : Same(d, b))) continue;
                    var tried = b;
                    string text = ReadOne(grey, w, h, b);
                    tried.Read = text != null;
                    done.Add(tried);
                    if (text == null || found.Contains(text)) continue;
                    found.Add(text);
                    if (found.Count == max) return found;
                }
            return found;
        }

        /// <summary>Groups of touching high-contrast blocks that are roughly square.</summary>
        private static List<Box> FindCandidates(byte[] grey, int w, int h, int block)
        {
            int bw = w / block, bh = h / block;
            var lo = new byte[bw * bh];
            var hi = new byte[bw * bh];
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    byte a = 255, z = 0;
                    for (int y = by * block; y < (by + 1) * block; y++)
                        for (int i = y * w + bx * block, e = i + block; i < e; i++)
                        {
                            byte v = grey[i];
                            if (v < a) a = v;
                            if (v > z) z = v;
                        }
                    lo[by * bw + bx] = a; hi[by * bw + bx] = z;
                }

            // Contrast that counts as "code" follows the picture: a third of its dark-to-light range.
            int black = Percentile(lo, 0.05), white = Percentile(hi, 0.95);
            int need = Math.Max(24, (white - black) / 3);

            var seen = new bool[bw * bh];
            var stack = new Stack<int>();
            var boxes = new List<Box>();
            for (int s = 0; s < seen.Length; s++)
            {
                if (seen[s] || hi[s] - lo[s] < need) continue;
                int x0 = bw, x1 = 0, y0 = bh, y1 = 0, n = 0;
                seen[s] = true;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), cx = c % bw, cy = c / bw;
                    n++;
                    if (cx < x0) x0 = cx; if (cx > x1) x1 = cx;
                    if (cy < y0) y0 = cy; if (cy > y1) y1 = cy;
                    for (int y = Math.Max(0, cy - 1); y <= Math.Min(bh - 1, cy + 1); y++)
                        for (int x = Math.Max(0, cx - 1); x <= Math.Min(bw - 1, cx + 1); x++)
                        {
                            int k = y * bw + x;
                            if (seen[k] || hi[k] - lo[k] < need) continue;
                            seen[k] = true;
                            stack.Push(k);
                        }
                }
                var b = new Box { X = x0 * block, Y = y0 * block, W = (x1 - x0 + 1) * block, H = (y1 - y0 + 1) * block };
                double ratio = b.W / (double)b.H;
                if (b.W >= MinSide && b.H >= MinSide && ratio > 0.6 && ratio < 1.67 && n > 0.25 * (x1 - x0 + 1) * (y1 - y0 + 1)) boxes.Add(b);
            }
            return boxes;
        }

        private static int Percentile(byte[] v, double p)
        {
            var count = new int[256];
            foreach (byte b in v) count[b]++;
            int target = (int)(v.Length * p), sum = 0;
            for (int i = 0; i < 256; i++) { sum += count[i]; if (sum > target) return i; }
            return 255;
        }

        private static string ReadOne(byte[] grey, int w, int h, Box b)
        {
            int pad = 10;
            int x0 = Math.Max(0, b.X - pad), y0 = Math.Max(0, b.Y - pad), x1 = Math.Min(w, b.X + b.W + pad), y1 = Math.Min(h, b.Y + b.H + pad);
            int cw = x1 - x0, ch = y1 - y0;
            var crop = new byte[cw * ch];
            for (int y = 0; y < ch; y++) Buffer.BlockCopy(grey, (y0 + y) * w + x0, crop, y * cw, cw);

            // A few patterns in a hundred defeat the decoder in one position but not in another,
            // so a failure is tried again turned by 90 degrees and at the original size.
            bool small = Math.Max(cw, ch) < 640;
            var big = small ? Enlarge(crop, cw, ch) : crop;
            int k = small ? 2 : 1;
            var bits = Threshold(big, cw * k, ch * k);
            string text = Decode(bits) ?? Decode(Turn(bits));
            if (text != null) return text;
            if (small)
            {
                bits = Threshold(crop, cw, ch);
                text = Decode(bits) ?? Decode(Turn(bits));
            }
            return text ?? DecodeHybrid(crop, cw, ch);
        }

        private static BitMatrix Turn(BitMatrix m)
        {
            var t = new BitMatrix(m.Height, m.Width);
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++)
                    if (m[x, y]) t[m.Height - 1 - y, x] = true;
            return t;
        }

        /// <summary>Doubles the size with smooth interpolation: the decoder measures modules in whole pixels.</summary>
        private static byte[] Enlarge(byte[] src, int w, int h)
        {
            var dst = new byte[w * h * 4];
            for (int y = 0; y < h * 2; y++)
            {
                int ay = Math.Max(0, (y - 1) / 2), by = Math.Min(h - 1, ay + 1);
                int fy = y == 0 ? 0 : (y & 1) == 1 ? 1 : 3;     // quarters towards the next row
                for (int x = 0; x < w * 2; x++)
                {
                    int ax = Math.Max(0, (x - 1) / 2), bx = Math.Min(w - 1, ax + 1);
                    int fx = x == 0 ? 0 : (x & 1) == 1 ? 1 : 3;
                    int top = src[ay * w + ax] * (4 - fx) + src[ay * w + bx] * fx;
                    int bot = src[by * w + ax] * (4 - fx) + src[by * w + bx] * fx;
                    dst[y * w * 2 + x] = (byte)((top * (4 - fy) + bot * fy + 8) >> 4);
                }
            }
            return dst;
        }

        /// <summary>
        /// Black or white by the middle between the darkest and lightest nearby pixels. A cell is large enough
        /// to hold both colours of a code, and the threshold changes smoothly from cell to cell.
        /// </summary>
        private static BitMatrix Threshold(byte[] v, int w, int h)
        {
            int nx = Math.Max(2, w / 48), ny = Math.Max(2, h / 48);
            var mid = new float[nx * ny];
            for (int cy = 0; cy < ny; cy++)
                for (int cx = 0; cx < nx; cx++)
                {
                    int xa = Math.Max(0, (cx * 2 - 1) * w / (nx * 2)), xb = Math.Min(w, (cx * 2 + 3) * w / (nx * 2));
                    int ya = Math.Max(0, (cy * 2 - 1) * h / (ny * 2)), yb = Math.Min(h, (cy * 2 + 3) * h / (ny * 2));
                    var count = new int[256];
                    int n = 0;
                    for (int y = ya; y < yb; y += 2) for (int x = xa; x < xb; x += 2) { count[v[y * w + x]]++; n++; }
                    int lo = 0, hi = 255;
                    for (int s = 0; lo < 255 && (s += count[lo]) <= n / 20; lo++) { }
                    for (int s = 0; hi > 0 && (s += count[hi]) <= n / 20; hi--) { }
                    mid[cy * nx + cx] = (lo + hi) / 2f;
                }

            var m = new BitMatrix(w, h);
            for (int y = 0; y < h; y++)
            {
                float gy = Math.Max(0, Math.Min(ny - 1, (y + 0.5f) * ny / h - 0.5f));
                int iy = Math.Min(ny - 2, (int)gy); gy -= iy;
                for (int x = 0; x < w; x++)
                {
                    float gx = Math.Max(0, Math.Min(nx - 1, (x + 0.5f) * nx / w - 0.5f));
                    int ix = Math.Min(nx - 2, (int)gx); gx -= ix;
                    int i = iy * nx + ix;
                    float t = (mid[i] * (1 - gx) + mid[i + 1] * gx) * (1 - gy) + (mid[i + nx] * (1 - gx) + mid[i + nx + 1] * gx) * gy;
                    if (v[y * w + x] < t) m[x, y] = true;
                }
            }
            return m;
        }

        private static string Decode(BitMatrix bits)
        {
            try
            {
                var found = new Detector(bits).detect(Hints);
                return found == null ? null : new Decoder().decode(found.Bits, Hints)?.Text;
            }
            catch { return null; }
        }

        private static string DecodeHybrid(byte[] v, int w, int h)
        {
            try { return Decode(new HybridBinarizer(new RGBLuminanceSource(v, w, h, RGBLuminanceSource.BitmapFormat.Gray8)).BlackMatrix); }
            catch { return null; }
        }
    }
}
