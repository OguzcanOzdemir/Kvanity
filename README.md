# Kvanity – QR ile Ağsız Veri Transferi

Aralarında **hiçbir ağ bağlantısı olmayan** iki Windows bilgisayar arasında küçük metin ve
dosyaları **ekranda akan QR kodları + web kamerası** ile aktaran tek dosyalık (.exe) uygulama.

İki bilgisayarda da aynı `Kvanity.exe` çalışır: biri **GÖNDER**, diğeri **AL** sekmesinde.

## Kurulum

Kurulum yok. `release/Kvanity.exe` dosyasını iki bilgisayara kopyalayıp çalıştırın.

* Windows 10 / 11 (içinde hazır gelen .NET Framework 4.7.2+ yeterli; ek bir şey kurmaya gerek yok)
* Alıcı bilgisayarda bir web kamerası (dahili veya USB)
* Tüm kütüphaneler exe'nin içine gömülüdür (~1.3 MB)

## Kullanım

**Gönderen bilgisayar**
1. `GÖNDER` sekmesinde metni yazın ya da “Dosya gönder”i seçip dosyayı seçin (veya sürükleyip bırakın).
2. `▶ GÖNDERMEYE BAŞLA`ya basın. Ekranda QR kodlar sırayla değişmeye başlar.
3. Daha büyük görüntü için `Tam ekran (F11)` kullanın (Esc ile çıkılır).
4. Alıcıda “TAMAMLANDI” görünene kadar açık bırakın. Kareler döngüyle tekrar edilir.

**Alan bilgisayar**
1. `AL` sekmesinde kamerayı ve çözünürlüğü seçip `▶ KAMERAYI BAŞLAT`a basın.
2. Kamerayı gönderen ekrana tutun (QR kod görüntünün büyük kısmını kaplasın, parlama olmasın).
3. İlerleme çubuğu dolar; bittiğinde ses çalar ve “✔ TAMAMLANDI – veri doğrulandı” yazar.
4. Metni `Panoya kopyala` ile alın ya da `Kaydet…` ile dosyaya yazın.

## Veri bütünlüğü (kayıp / bozulma kontrolü)

| Katman | Ne yapar |
|---|---|
| QR Reed-Solomon hata düzeltme (L/M/Q/H) | Kısmi bulanıklık, parlama, piksel hatalarını düzeltir |
| Kare başına **CRC32** | Yanlış okunan kareyi tamamen reddeder |
| Oturum kimliği (rastgele 32 bit) | Önceki/başka bir gönderimin kareleri karışmaz |
| Kare numarası + toplam kare sayısı | Kareler herhangi bir sırayla gelebilir, tekrarlar yok sayılır |
| **Döngüsel gönderim** | Kaçırılan kareler bir sonraki turda yakalanır |
| Her turda değişen QR deseni (varyant + karıştırma) | Okuyucunun nadiren çözemediği bir desen kalıcı engel olmaz |
| Tüm veri üzerinde **SHA-256** | Birleştirilen veri, gönderilenle bit-bit aynı değilse kabul edilmez ve yeniden toplanır |
| Deflate sıkıştırma | Metinlerde kare sayısını ciddi ölçüde azaltır |

Alıcı ekranında **eksik kare listesi** görünür (ör. `3,7,10-12`). Çok uzun aktarımlarda bu liste,
gönderendeki “Sadece şu kareleri gönder” kutusuna yazılarak yalnızca eksikler tekrar gösterilebilir.

## Ayarlar ve ipuçları

* **Kare yoğunluğu**: Kare başına bayt. Kamera kötüyse / uzaktaysa düşük, iyi kamerada yüksek seçin.
* **Hız**: Saniyedeki QR sayısı. Alıcıdaki “Okunan QR/sn” değerinin biraz altında tutmak en verimlisidir (genelde 3–8).
* **Hata düzeltme**: Varsayılan M. Parlama/yansıma çoksa Q veya H.
* Yaklaşık hız: Orta yoğunluk + 4 kare/sn ≈ 1 KB/sn (metinlerde sıkıştırma ile daha fazla).
* Ekran parlaklığını artırın, odayı aşırı karanlık yapmayın, kamerayı ekrana dik tutun.

## Teknik

* C# / WinForms, .NET Framework 4.7.2 (`src/Kvanity`)
* QR üretimi ve çözümü: [ZXing.Net](https://github.com/micjahn/ZXing.Net), kamera: [FlashCap](https://github.com/kekyo/FlashCap) (DirectShow)
* Kare formatı ve protokol: `src/Kvanity/Protocol.cs`
* Testler: `tests/ProtocolTests` (gerçek QR üretip ZXing ile çözerek kayıp/bozulma senaryolarını dener)

Derleme: `dotnet build src/Kvanity/Kvanity.csproj -c Release` → `src/Kvanity/bin/Release/net472/Kvanity.exe`
(ya da `./build.sh`). GitHub Actions her push'ta Windows üzerinde derleyip exe'yi artifact olarak yükler.
