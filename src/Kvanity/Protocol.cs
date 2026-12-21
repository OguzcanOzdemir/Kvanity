using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Kvanity
{
    /// <summary>
    /// Kare (QR) formati - tum sayilar big-endian:
    ///
    ///   [0]      Magic 'K' (0x4B)
    ///   [1]      ust 4 bit: protokol surumu (1), alt 4 bit: kare tipi (0 = baslik, 1 = veri)
    ///   [2..5]   Oturum kimligi (rastgele uint32) - farkli gonderimler karismaz
    ///   [6..7]   Toplam veri karesi sayisi (N)
    ///   [8..9]   Kare sirasi (veri icin 0..N-1, baslik icin 0)
    ///   [10]     Varyant: her turda degisir. Yuk, (oturum, kare, varyant) ile tohumlanan
    ///            bir anahtar akisiyla XOR'lanir; boylece ayni veri her turda tamamen farkli
    ///            bir QR deseni uretir ve okuyucunun cozemedigi nadir bir desen kalici olmaz.
    ///   [11..]   Yuk (payload)
    ///   [son 4]  CRC32 (onceki tum baytlar uzerinden)
    ///
    /// Baslik yuku:
    ///   flags(1: bit0=sikistirilmis, bit1=dosya) | orijinalBoyut(4) | paketBoyutu(4) |
    ///   SHA-256(32, orijinal veri) | parcaBoyutu(2) | isimUzunlugu(2) | isim(UTF-8)
    ///
    /// Kare baytlari QR'a Base45 (RFC 9285) ile yazilir. Base45 karakterleri QR'in
    /// "alfanumerik" moduna tam uydugu icin Base64'e gore ~%25 daha az yer kaplar.
    /// </summary>
    public static class Protocol
    {
        public const byte Magic = 0x4B;
        public const byte Version = 1;
        public const byte TypeHeader = 0;
        public const byte TypeData = 1;
        public const int HeaderSize = 11;
        public const int FrameOverhead = HeaderSize + 4;
        public const int MaxNameBytes = 150;
        public const int MaxFrames = 65535;

        public static string EncodeFrame(byte[] frame) => Base45.Encode(frame);

        public static byte[] BuildFrame(byte type, uint session, int total, int index, byte variant, byte[] payload, int payloadOffset, int payloadLength)
        {
            var f = new byte[HeaderSize + payloadLength + 4];
            f[0] = Magic;
            f[1] = (byte)((Version << 4) | (type & 0x0F));
            WriteU32(f, 2, session);
            WriteU16(f, 6, (ushort)total);
            WriteU16(f, 8, (ushort)index);
            f[10] = variant;
            Buffer.BlockCopy(payload, payloadOffset, f, HeaderSize, payloadLength);
            Whiten(f, HeaderSize, payloadLength, session, index, type, variant);
            uint crc = Crc32.Compute(f, 0, f.Length - 4);
            WriteU32(f, f.Length - 4, crc);
            return f;
        }

        /// <summary>QR'dan okunan metni cozer. Gecersizse null doner (hata firlatmaz).</summary>
        public static Frame TryParse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            byte[] b = Base45.TryDecode(text);
            if (b == null || b.Length < FrameOverhead) return null;
            if (b[0] != Magic) return null;
            if ((b[1] >> 4) != Version) return null;
            uint crc = ReadU32(b, b.Length - 4);
            if (Crc32.Compute(b, 0, b.Length - 4) != crc) return new Frame { CrcError = true };
            var fr = new Frame
            {
                Type = (byte)(b[1] & 0x0F),
                Session = ReadU32(b, 2),
                Total = ReadU16(b, 6),
                Index = ReadU16(b, 8),
                Payload = new byte[b.Length - FrameOverhead]
            };
            Buffer.BlockCopy(b, HeaderSize, fr.Payload, 0, fr.Payload.Length);
            Whiten(fr.Payload, 0, fr.Payload.Length, fr.Session, fr.Index, fr.Type, b[10]);
            if (fr.Total == 0) return null;
            if (fr.Type == TypeData && fr.Index >= fr.Total) return null;
            if (fr.Type != TypeData && fr.Type != TypeHeader) return null;
            return fr;
        }

        /// <summary>Yuku sozde rastgele akisla XOR'lar (ayni cagri geri alir). Sifreleme degildir.</summary>
        private static void Whiten(byte[] b, int offset, int count, uint session, int index, byte type, byte variant)
        {
            uint x = session ^ ((uint)index * 0x9E3779B1u) ^ ((uint)variant * 0x85EBCA77u) ^ ((uint)type << 28) ^ 0xA5A5A5A5u;
            if (x == 0) x = 0x1234567u;
            for (int i = 0; i < count; i++)
            {
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;   // xorshift32
                b[offset + i] ^= (byte)(x >> 24);
            }
        }

        internal static void WriteU16(byte[] b, int o, ushort v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
        internal static void WriteU32(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        internal static ushort ReadU16(byte[] b, int o) => (ushort)((b[o] << 8) | b[o + 1]);
        internal static uint ReadU32(byte[] b, int o) => (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);

        public static byte[] Sha256(byte[] data) { using (var s = SHA256.Create()) return s.ComputeHash(data); }

        public static byte[] Deflate(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true)) ds.Write(data, 0, data.Length);
                return ms.ToArray();
            }
        }

        public static byte[] Inflate(byte[] data, int expectedLength)
        {
            using (var ms = new MemoryStream(data))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream(Math.Max(16, expectedLength)))
            {
                var buf = new byte[8192];
                int n;
                while ((n = ds.Read(buf, 0, buf.Length)) > 0)
                {
                    outMs.Write(buf, 0, n);
                    if (outMs.Length > expectedLength) throw new InvalidDataException("Beklenenden uzun veri");
                }
                return outMs.ToArray();
            }
        }

        /// <summary>"1,4,7-9" gibi 1 tabanli listeyi 0 tabanli indekslere cevirir.</summary>
        public static SortedSet<int> ParseRanges(string s, int total)
        {
            var set = new SortedSet<int>();
            if (string.IsNullOrWhiteSpace(s)) return set;
            foreach (var raw in s.Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim();
                int dash = part.IndexOf('-');
                if (dash > 0)
                {
                    if (int.TryParse(part.Substring(0, dash), out int a) && int.TryParse(part.Substring(dash + 1), out int b))
                    {
                        if (a > b) { var t = a; a = b; b = t; }
                        for (int i = Math.Max(1, a); i <= Math.Min(total, b); i++) set.Add(i - 1);
                    }
                }
                else if (int.TryParse(part, out int v) && v >= 1 && v <= total) set.Add(v - 1);
            }
            return set;
        }

        /// <summary>0 tabanli indeksleri "1,4,7-9" bicimine (1 tabanli) cevirir.</summary>
        public static string FormatRanges(IEnumerable<int> indexes, int maxParts = int.MaxValue)
        {
            var list = indexes.OrderBy(x => x).ToList();
            var sb = new StringBuilder();
            int parts = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int start = list[i], end = start;
                while (i + 1 < list.Count && list[i + 1] == end + 1) { end++; i++; }
                if (parts == maxParts) { sb.Append(", ..."); break; }
                if (sb.Length > 0) sb.Append(',');
                sb.Append(start + 1);
                if (end > start) sb.Append('-').Append(end + 1);
                parts++;
            }
            return sb.ToString();
        }
    }

    public sealed class Frame
    {
        public bool CrcError;
        public byte Type;
        public uint Session;
        public int Total;
        public int Index;
        public byte[] Payload;
    }

    public sealed class PacketHeader
    {
        public bool Compressed;
        public bool IsFile;
        public int OriginalLength;
        public int PackedLength;
        public byte[] Sha256;
        public int ChunkSize;
        public string Name;

        public byte[] ToBytes()
        {
            byte[] name = Encoding.UTF8.GetBytes(Name ?? "");
            if (name.Length > Protocol.MaxNameBytes)
            {
                // UTF-8 karakterini ortadan bolmemek icin karakter bazinda kisalt
                string n = Name;
                while (Encoding.UTF8.GetByteCount(n) > Protocol.MaxNameBytes) n = n.Substring(0, n.Length - 1);
                name = Encoding.UTF8.GetBytes(n);
            }
            var b = new byte[1 + 4 + 4 + 32 + 2 + 2 + name.Length];
            b[0] = (byte)((Compressed ? 1 : 0) | (IsFile ? 2 : 0));
            Protocol.WriteU32(b, 1, (uint)OriginalLength);
            Protocol.WriteU32(b, 5, (uint)PackedLength);
            Buffer.BlockCopy(Sha256, 0, b, 9, 32);
            Protocol.WriteU16(b, 41, (ushort)ChunkSize);
            Protocol.WriteU16(b, 43, (ushort)name.Length);
            Buffer.BlockCopy(name, 0, b, 45, name.Length);
            return b;
        }

        public static PacketHeader TryParse(byte[] b)
        {
            if (b == null || b.Length < 45) return null;
            int nameLen = Protocol.ReadU16(b, 43);
            if (b.Length < 45 + nameLen) return null;
            var h = new PacketHeader
            {
                Compressed = (b[0] & 1) != 0,
                IsFile = (b[0] & 2) != 0,
                OriginalLength = (int)Protocol.ReadU32(b, 1),
                PackedLength = (int)Protocol.ReadU32(b, 5),
                Sha256 = new byte[32],
                ChunkSize = Protocol.ReadU16(b, 41),
                Name = Encoding.UTF8.GetString(b, 45, nameLen)
            };
            Buffer.BlockCopy(b, 9, h.Sha256, 0, 32);
            if (h.OriginalLength < 0 || h.PackedLength < 0 || h.ChunkSize <= 0) return null;
            return h;
        }
    }

    /// <summary>Gonderilecek veriyi karelere boler ve gonderim sirasini uretir.</summary>
    public sealed class OutgoingPacket
    {
        private readonly byte[] _packed;
        private readonly byte[] _headerBytes;

        public uint Session { get; }
        public PacketHeader Header { get; }
        public int Total { get; }

        public OutgoingPacket(byte[] data, bool isFile, string name, int chunkSize)
        {
            if (chunkSize < 16) chunkSize = 16;
            byte[] packed = Protocol.Deflate(data);
            bool compressed = packed.Length < data.Length;
            if (!compressed) packed = data;
            _packed = packed;

            Total = Math.Max(1, (packed.Length + chunkSize - 1) / chunkSize);
            if (Total > Protocol.MaxFrames)
                throw new InvalidOperationException("Veri bu parça boyutu için çok büyük. Daha büyük parça boyutu seçin veya daha küçük veri gönderin.");

            var rnd = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(rnd);
            Session = Protocol.ReadU32(rnd, 0);

            Header = new PacketHeader
            {
                Compressed = compressed,
                IsFile = isFile,
                OriginalLength = data.Length,
                PackedLength = packed.Length,
                Sha256 = Protocol.Sha256(data),
                ChunkSize = chunkSize,
                Name = name ?? ""
            };
            _headerBytes = Header.ToBytes();
        }

        /// <summary>Baslik karesinin QR metni.</summary>
        public string HeaderQr(byte variant = 0) =>
            Protocol.EncodeFrame(Protocol.BuildFrame(Protocol.TypeHeader, Session, Total, 0, variant, _headerBytes, 0, _headerBytes.Length));

        /// <summary>Veri karesinin (0 tabanli) QR metni.</summary>
        public string DataQr(int index, byte variant = 0)
        {
            int off = index * Header.ChunkSize;
            int len = Math.Max(0, Math.Min(Header.ChunkSize, _packed.Length - off));
            return Protocol.EncodeFrame(Protocol.BuildFrame(Protocol.TypeData, Session, Total, index, variant, _packed, Math.Min(off, _packed.Length), len));
        }

        /// <summary>-1 = baslik, digerleri veri karesi.</summary>
        public string Qr(int index, byte variant) => index < 0 ? HeaderQr(variant) : DataQr(index, variant);

        /// <summary>
        /// Bir tur icin gosterim sirasi. -1 = baslik karesi. Baslik, alicinin her an
        /// dosya bilgisini yakalayabilmesi icin belirli araliklarla tekrar edilir.
        /// </summary>
        public List<int> BuildCycle(ICollection<int> onlyThese)
        {
            var indexes = (onlyThese != null && onlyThese.Count > 0) ? onlyThese.OrderBy(x => x).ToList() : Enumerable.Range(0, Total).ToList();
            var order = new List<int>();
            const int headerEvery = 8;
            for (int i = 0; i < indexes.Count; i++)
            {
                if (i % headerEvery == 0) order.Add(-1);
                order.Add(indexes[i]);
            }
            return order;
        }
    }

    public enum FrameResult { Ignored, CrcError, Duplicate, New, Completed, AlreadyCompleted, VerifyFailed }

    public sealed class ReceivedItem
    {
        public DateTime Time;
        public bool IsFile;
        public string Name;
        public byte[] Data;
        public uint Session;

        public string Text => IsFile ? null : Encoding.UTF8.GetString(Data);

        public override string ToString()
        {
            string t = Time.ToString("HH:mm:ss");
            if (IsFile) return $"{t}  📄 {Name}  ({Util.FormatSize(Data.Length)})";
            string s = Text.Replace("\r", " ").Replace("\n", " ");
            if (s.Length > 60) s = s.Substring(0, 60) + "…";
            return $"{t}  ✎ {s}";
        }
    }

    /// <summary>Alinan kareleri biriktirip veriyi yeniden olusturur ve dogrular.</summary>
    public sealed class Receiver
    {
        public sealed class Session
        {
            public uint Id;
            public int Total;
            public byte[][] Chunks;
            public int Count;
            public PacketHeader Header;
            public DateTime LastSeen;
            public int Duplicates;

            public IEnumerable<int> Missing()
            {
                for (int i = 0; i < Total; i++) if (Chunks[i] == null) yield return i;
            }
        }

        private readonly Dictionary<uint, Session> _sessions = new Dictionary<uint, Session>();
        private readonly HashSet<uint> _completed = new HashSet<uint>();

        public Session Current { get; private set; }
        public int CrcErrors { get; private set; }
        public int VerifyFailures { get; private set; }
        public ReceivedItem LastItem { get; private set; }
        public string LastError { get; private set; }

        public void ResetCurrent()
        {
            if (Current != null) _sessions.Remove(Current.Id);
            Current = null;
        }

        public FrameResult Accept(string qrText)
        {
            var f = Protocol.TryParse(qrText);
            if (f == null) return FrameResult.Ignored;
            if (f.CrcError) { CrcErrors++; return FrameResult.CrcError; }
            if (_completed.Contains(f.Session)) return FrameResult.AlreadyCompleted;

            if (!_sessions.TryGetValue(f.Session, out var s))
            {
                s = new Session { Id = f.Session, Total = f.Total, Chunks = new byte[f.Total][] };
                _sessions[f.Session] = s;
                // Eski, yarim kalmis oturumlari bellekte birikmemesi icin temizle
                if (_sessions.Count > 8)
                {
                    var old = _sessions.Values.OrderBy(x => x.LastSeen).First();
                    _sessions.Remove(old.Id);
                }
            }
            if (s.Total != f.Total) return FrameResult.Ignored;
            s.LastSeen = DateTime.UtcNow;
            Current = s;

            bool isNew = false;
            if (f.Type == Protocol.TypeHeader)
            {
                if (s.Header == null)
                {
                    var h = PacketHeader.TryParse(f.Payload);
                    if (h == null) return FrameResult.Ignored;
                    s.Header = h;
                    isNew = true;
                }
            }
            else
            {
                if (s.Chunks[f.Index] == null)
                {
                    s.Chunks[f.Index] = f.Payload;
                    s.Count++;
                    isNew = true;
                }
                else s.Duplicates++;
            }

            if (s.Header != null && s.Count == s.Total)
                return TryComplete(s);
            return isNew ? FrameResult.New : FrameResult.Duplicate;
        }

        private FrameResult TryComplete(Session s)
        {
            try
            {
                var h = s.Header;
                int len = s.Chunks.Sum(c => c.Length);
                if (len != h.PackedLength) throw new InvalidDataException($"Paket boyutu uyuşmuyor ({len} ≠ {h.PackedLength})");
                var packed = new byte[len];
                int off = 0;
                foreach (var c in s.Chunks) { Buffer.BlockCopy(c, 0, packed, off, c.Length); off += c.Length; }
                byte[] data = h.Compressed ? Protocol.Inflate(packed, h.OriginalLength) : packed;
                if (data.Length != h.OriginalLength) throw new InvalidDataException("Veri boyutu uyuşmuyor");
                if (!Protocol.Sha256(data).SequenceEqual(h.Sha256)) throw new InvalidDataException("SHA-256 doğrulaması başarısız");

                _completed.Add(s.Id);
                _sessions.Remove(s.Id);
                LastItem = new ReceivedItem { Time = DateTime.Now, IsFile = h.IsFile, Name = h.Name, Data = data, Session = s.Id };
                Current = null;
                return FrameResult.Completed;
            }
            catch (Exception ex)
            {
                // Dogrulama basarisiz: tum parcalari at, bir sonraki turda bastan topla
                VerifyFailures++;
                LastError = ex.Message;
                for (int i = 0; i < s.Total; i++) s.Chunks[i] = null;
                s.Count = 0;
                s.Header = null;
                return FrameResult.VerifyFailed;
            }
        }
    }

    public static class Base45
    {
        private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        private static readonly int[] Rev = BuildRev();

        private static int[] BuildRev()
        {
            var r = new int[128];
            for (int i = 0; i < r.Length; i++) r[i] = -1;
            for (int i = 0; i < Alphabet.Length; i++) r[Alphabet[i]] = i;
            return r;
        }

        public static string Encode(byte[] data)
        {
            var sb = new StringBuilder((data.Length + 1) / 2 * 3);
            int i = 0;
            for (; i + 1 < data.Length; i += 2)
            {
                int n = data[i] * 256 + data[i + 1];
                sb.Append(Alphabet[n % 45]);
                sb.Append(Alphabet[(n / 45) % 45]);
                sb.Append(Alphabet[n / 2025]);
            }
            if (i < data.Length)
            {
                int n = data[i];
                sb.Append(Alphabet[n % 45]);
                sb.Append(Alphabet[n / 45]);
            }
            return sb.ToString();
        }

        public static byte[] TryDecode(string s)
        {
            if (s.Length % 3 == 1) return null;
            var outB = new byte[s.Length / 3 * 2 + (s.Length % 3 == 2 ? 1 : 0)];
            int o = 0;
            for (int i = 0; i < s.Length; i += 3)
            {
                int c = Val(s[i]), d = i + 1 < s.Length ? Val(s[i + 1]) : -1;
                if (c < 0 || d < 0) return null;
                if (i + 2 < s.Length)
                {
                    int e = Val(s[i + 2]);
                    if (e < 0) return null;
                    int n = c + d * 45 + e * 2025;
                    if (n > 0xFFFF) return null;
                    outB[o++] = (byte)(n >> 8);
                    outB[o++] = (byte)n;
                }
                else
                {
                    int n = c + d * 45;
                    if (n > 0xFF) return null;
                    outB[o++] = (byte)n;
                }
            }
            return outB;
        }

        private static int Val(char ch) => ch < 128 ? Rev[ch] : -1;
    }

    public static class Crc32
    {
        private static readonly uint[] Table = Build();

        private static uint[] Build()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }

        public static uint Compute(byte[] data, int offset, int count)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++) c = Table[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }
    }

    public static class Util
    {
        public static string FormatSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.#") + " KB";
            return (n / 1024.0 / 1024.0).ToString("0.##") + " MB";
        }
    }
}
