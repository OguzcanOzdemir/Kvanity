using System.Text;
using Kvanity;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

int failures = 0;
void Check(bool cond, string msg) { if (!cond) { failures++; Console.WriteLine("FAIL: " + msg); } else Console.WriteLine("ok   " + msg); }

// Gercek QR dongusu: metin -> QR matrisi -> 4x olcekli gri goruntu -> ZXing ile coz
var reader = new BarcodeReaderGeneric { Options = new DecodingOptions { PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE }, TryHarder = true, CharacterSet = "ISO-8859-1" } };
string QrRoundTrip(string text, ErrorCorrectionLevel ecc, out int version)
{
    var hints = new Dictionary<EncodeHintType, object> { { EncodeHintType.ERROR_CORRECTION, ecc }, { EncodeHintType.MARGIN, 4 } };
    var m = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, hints);
    version = (m.Width - 8 - 17) / 4;
    int s = 4, w = m.Width * s;
    var lum = new byte[w * w];
    for (int y = 0; y < w; y++) for (int x = 0; x < w; x++) lum[y * w + x] = m[x / s, y / s] ? (byte)0 : (byte)255;
    var r = reader.Decode(new RGBLuminanceSource(lum, w, w, RGBLuminanceSource.BitmapFormat.Gray8));
    return r?.Text;
}

// 1) Base45
var rnd = new Random(1);
for (int n = 0; n < 300; n++) { var b = new byte[rnd.Next(0, 50)]; rnd.NextBytes(b); var d = Base45.TryDecode(Base45.Encode(b)); if (d == null || !d.SequenceEqual(b)) { failures++; Console.WriteLine("FAIL base45 " + n); } }
Check(Encoding.ASCII.GetString(Base45.TryDecode("BB8")) == "AB", "Base45 RFC 9285 ornegi (AB -> BB8)");
Check(Base45.Encode(Encoding.ASCII.GetBytes("Hello!!")) == "%69 VD92EX0", "Base45 RFC 9285 ornegi (Hello!!)");
Check(Base45.TryDecode("GGW") == null, "Base45 tasma reddedilir");

// 2) Araliklar
Check(Protocol.FormatRanges(new[] { 0, 1, 2, 4, 6, 7 }) == "1-3,5,7-8", "FormatRanges");
Check(string.Join(",", Protocol.ParseRanges("1-3, 5;7-8 99", 10)) == "0,1,2,4,6,7", "ParseRanges");

// 3) QR kapasite / surum tablosu
foreach (var chunk in new[] { 80, 160, 300, 500, 650, 800 })
foreach (var ecc in new[] { ErrorCorrectionLevel.L, ErrorCorrectionLevel.M, ErrorCorrectionLevel.Q, ErrorCorrectionLevel.H })
{
    // Uygulamadaki ust sinirlarla ayni: H icin 500, Q icin 650
    if ((ecc == ErrorCorrectionLevel.H && chunk > 500) || (ecc == ErrorCorrectionLevel.Q && chunk > 650)) continue;
    var data = new byte[chunk * 3]; rnd.NextBytes(data); // sikistirilamaz veri
    var p = new OutgoingPacket(data, true, "x.bin", chunk);
    // Tek bir desen ZXing'te nadiren cozulemeyebilir; varyantlar sayesinde sonraki turda farkli desen gelir.
    int ver = 0, okVariant = -1;
    for (int v = 0; v < 3 && okVariant < 0; v++) { string q = p.DataQr(0, (byte)v); if (QrRoundTrip(q, ecc, out ver) == q) okVariant = v; }
    Check(okVariant >= 0, $"parca {chunk,3} B, ECC {ecc}: QR surum {ver,2} ({17 + 4 * ver} modul), {p.DataQr(0).Length} karakter" + (okVariant > 0 ? $" (varyant {okVariant} ile)" : ""));
}

// 4) Uctan uca: kayip, tekrar, karisik sira, bozuk kare, araya giren baska oturum
void EndToEnd(string label, byte[] data, bool isFile, string name, int chunk, double dropRate, int seed)
{
    var r = new Random(seed);
    var p = new OutgoingPacket(data, isFile, name, chunk);
    var other = new OutgoingPacket(Encoding.UTF8.GetBytes("baska gonderim"), false, "", chunk);
    var rx = new Receiver();
    int shown = 0, rounds = 0; bool done = false;
    // Bir onceki gonderimden kalan kareler (kamera onceki gonderimi de gormus olabilir)
    rx.Accept(other.DataQr(0));
    while (!done && rounds < 200)
    {
        rounds++;
        var cyc = p.BuildCycle(null);
        foreach (var idx in cyc)
        {
            string qr = p.Qr(idx, (byte)rounds);
            if (r.NextDouble() < dropRate) continue;              // kamera kacirdi
            shown++;
            // ZXing'in yanlis cozdugu durumu taklit et: bir karakteri degistir
            if (r.NextDouble() < 0.03) { var ch = qr.ToCharArray(); int k = r.Next(ch.Length); ch[k] = ch[k] == 'A' ? 'B' : 'A'; qr = new string(ch); }
            int times = r.Next(1, 4);                              // ayni kare birkac kez okunur
            for (int t = 0; t < times && !done; t++)
            {
                var res = rx.Accept(qr);
                if (res == FrameResult.Completed) done = true;
                if (res == FrameResult.VerifyFailed) Console.WriteLine("  dogrulama hatasi: " + rx.LastError);
            }
        }
    }
    var item = rx.LastItem;
    bool ok = done && item != null && item.Data.SequenceEqual(data) && item.IsFile == isFile && (item.Name ?? "") == (name ?? "");
    Check(ok, $"{label}: {data.Length} B, {p.Total} kare, kayip %{dropRate * 100:0}, {rounds} turda tamamlandi, CRC reddi {rx.CrcErrors}, sikistirma={p.Header.Compressed}");
    Check(rx.Accept(p.DataQr(0, 77)) == FrameResult.AlreadyCompleted, $"{label}: tamamlanan oturumun tekrar kareleri yok sayilir");
}

EndToEnd("Kisa metin", Encoding.UTF8.GetBytes("Merhaba dünya! ğüşıöç ĞÜŞİÖÇ 🙂"), false, "", 300, 0.3, 1);
EndToEnd("Bos metin degil, tek karakter", Encoding.UTF8.GetBytes("x"), false, "", 80, 0.5, 2);
var lorem = string.Concat(Enumerable.Repeat("Lorem ipsum dolor sit amet, şifre: 12345. ", 400));
EndToEnd("Uzun metin", Encoding.UTF8.GetBytes(lorem), false, "", 160, 0.4, 3);
var bin = new byte[50_000]; new Random(9).NextBytes(bin);
EndToEnd("Ikili dosya", bin, true, "rapor_ğüş.pdf", 500, 0.25, 4);
EndToEnd("Ikili dosya, cok kayip", bin.Take(8000).ToArray(), true, "a.bin", 300, 0.8, 5);
EndToEnd("Bos dosya", new byte[0], true, "bos.txt", 300, 0.2, 6);

// 5) Gercek QR uzerinden butun paket: her tur farkli varyant, cozulemeyen kareler sonraki turda yakalanmali
foreach (var (chunk, ecc) in new[] { (300, ErrorCorrectionLevel.M), (160, ErrorCorrectionLevel.L), (500, ErrorCorrectionLevel.Q) })
{
    var raw = new byte[60 * chunk]; new Random(chunk).NextBytes(raw);
    string txt = Convert.ToBase64String(raw);
    var data = Encoding.UTF8.GetBytes(txt);
    var p = new OutgoingPacket(data, false, "", chunk);
    var rx = new Receiver(); bool done = false; int round = 0, undecodable = 0, shown = 0;
    while (!done && round < 10)
    {
        round++;
        foreach (var idx in p.BuildCycle(null))
        {
            shown++;
            string got = QrRoundTrip(p.Qr(idx, (byte)(round * 31)), ecc, out _);
            if (got == null) { undecodable++; continue; }
            if (rx.Accept(got) == FrameResult.Completed) { done = true; break; }
        }
    }
    Check(done && rx.LastItem.Text == txt, $"Gercek QR ile tam paket: {p.Total} kare, ECC {ecc}, {round} turda tamam, cozulemeyen {undecodable}/{shown}");
}

// 6) Sadece eksik kareler
{
    var p = new OutgoingPacket(bin.Take(3000).ToArray(), true, "f", 100);
    var cyc = p.BuildCycle(Protocol.ParseRanges("2,5-6", p.Total));
    Check(string.Join(",", cyc) == "-1,1,4,5", "Sadece belirtilen kareler + baslik gonderilir");
}

// 7) Rastgele cop girdi cokmez
var rx2 = new Receiver();
for (int i = 0; i < 20000; i++) { var b = new byte[rnd.Next(0, 80)]; rnd.NextBytes(b); rx2.Accept(i % 2 == 0 ? Base45.Encode(b) : Encoding.Latin1.GetString(b)); }
Check(true, "20000 rastgele/cop QR metni cokmeden islendi (CRC reddi: " + rx2.CrcErrors + ")");

// 8) MJPEG onarimi: Huffman tablolari cikarilmis kare, standart tablolar eklenince orijinaliyle ayni olmali
{
    var orig = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "std_huffman.jpg"));
    var stripped = new List<byte> { orig[0], orig[1] };
    int i = 2, sosAt = -1;
    while (i < orig.Length)
    {
        byte m = orig[i + 1];
        if (m == 0xDA) { sosAt = i; break; }
        int len = (orig[i + 2] << 8) | orig[i + 3];
        if (m != 0xC4) stripped.AddRange(orig.Skip(i).Take(2 + len));
        i += 2 + len;
    }
    stripped.AddRange(orig.Skip(sosAt));
    var s2 = stripped.ToArray();
    Check(Mjpeg.IsJpeg(s2) && !Mjpeg.HasHuffmanTables(s2) && Mjpeg.HasHuffmanTables(orig), "MJPEG: DHT tespiti");
    var fixedJ = Mjpeg.InsertStandardHuffmanTables(s2);
    Check(fixedJ != null && fixedJ.SequenceEqual(orig), $"MJPEG: standart Huffman tablolari eklenince kare orijinaliyle bayt bayt ayni ({orig.Length} B)");
}

// 9) Several codes in one picture, seen by a simulated 720p camera: tilt, keystone, blur, noise, uneven light
{
    var big = new byte[60000];
    new Random(5).NextBytes(big);
    foreach (var (n, chunk, least, w, h) in new[] { (1, 300, 80, 1280, 720), (2, 500, 80, 1280, 720), (4, 300, 90, 1280, 720), (8, 300, 90, 1280, 720), (8, 160, 90, 1280, 720),
                                                    (1, 300, 80, 1920, 1080), (4, 300, 90, 1920, 1080), (8, 300, 90, 1920, 1080), (8, 160, 90, 1920, 1080), (4, 80, 90, 1920, 1080) })
    {
        var p = new OutgoingPacket(big, true, "x.bin", chunk);
        var r = new Random(3);
        int got = 0, all = 0, wrong = 0, details = 0;
        for (int k = 0; k < 8; k++)
        {
            var texts = Enumerable.Range(0, n).Select(i => p.Qr(i == k % n && (n > 1 || k % 2 == 0) ? -1 : k * n + i, (byte)k)).ToList();
            var codes = texts.Select(t => Sim.Qr(t, ErrorCorrectionLevel.M)).ToList();
            var photo = Sim.Camera(Sim.Screen(codes, 1920, 1080), 1920, 1080, w, h, 0.85, 2, 0.04, k % 2 == 0 ? 0.7 : 1.1, 4, r);
            var read = MultiQrReader.Read(photo, w, h, 8);
            details += read.Count(t => Protocol.TryParse(t)?.Type == Protocol.TypeHeader);
            got += read.Count(texts.Contains); wrong += read.Count(t => !texts.Contains(t)); all += n;
        }
        Check(100 * got >= least * all && wrong == 0 && details >= (n > 1 ? 7 : 3), $"{n} codes at once, {chunk} B each, {w}x{h}: {got}/{all} read, details code {details} times");
    }
    var noise = new byte[1280 * 720];
    new Random(1).NextBytes(noise);
    Check(MultiQrReader.Read(noise, 1280, 720, 8).Count == 0 && MultiQrReader.Read(new byte[1280 * 720], 1280, 720, 8).Count == 0, "Noise and black pictures give no codes");
}

Console.WriteLine(failures == 0 ? "\nTUM TESTLER GECTI" : $"\n{failures} TEST BASARISIZ");
return failures == 0 ? 0 : 1;
