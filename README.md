# Lyrics 🎵

Spotify'da çalan şarkının sözlerini ekranda, her şeyin üstünde duran yarı saydam bir pencerede gösteren
Windows uygulaması. Spotify arka planda ya da simge durumunda olsa da çalışır.

## Ne yapar?

- Spotify'da müzik başlayınca şarkıyı algılar, sözleri bulur ve **satır satır, şarkıyla birlikte akıtır**
  (etkin satır büyük ve parlak, öncekiler/sonrakiler soluk)
- Sözler [LRCLIB](https://lrclib.net)'ten (ücretsiz, açık, zaman damgalı söz veritabanı) alınır ve
  `%LOCALAPPDATA%\Lyrics\cache` altında önbelleğe yazılır
- Zaman damgası olmayan şarkılarda sözler şarkının süresine göre tahmini olarak akar
- Müzik durunca pencere kendiliğinden gizlenir (kapatılabilir)

## Hazır tasarımlar

Ayar panelinden ya da sağ tık → Tasarım menüsünden seçilir. Hepsi şarkının albüm kapağı rengine uyar.

| Tasarım | Görünüm |
|---|---|
| Klasik | Ortada akan satırlar, koyu kutu |
| Karaoke | Etkin satır ve sıradaki satır; söylenen kısım soldan sağa renklenir |
| Minimal | Kutu yok, sadece etkin ve sıradaki satır, kalın gölge |
| Neon | Şarkı renginde parlayan yazı ve çerçeve |
| Cam | Kapak renginde degrade zemin, sola yaslı satırlar |
| Altyazı | Film altyazısı gibi alt kısımda tek satır, yazının arkasında kutu |

## Söz penceresi

| İşlem | Nasıl |
|---|---|
| Taşı | Pencereyi sürükle |
| Boyutlandır | Kenarlardan / köşelerden çek |
| Yazı boyutu | Fare tekerleği |
| Opaklık | Ctrl + fare tekerleği |
| Menü | Sağ tık |
| Kilitle (tıklamalar arkaya geçer) | `Ctrl+Alt+L` |
| Göster / gizle | `Ctrl+Alt+K` |

Konum, boyut ve görünüm ayarları `%APPDATA%\Lyrics\settings.json` dosyasında saklanır.

## Tepsi simgesi

- **Sol tık:** ayar paneli — şu an çalan şarkı, opaklık, arka plan, yazı boyutu, senkron ayarı (±3 sn),
  kilitle, müzik durunca gizle, şarkı adını göster, Windows ile başlat, konumu sıfırla, sözleri yeniden ara
- **Sağ tık:** hızlı menü

## Kurulum

Gereksinim: .NET 8 SDK, Windows 10 1809 veya üzeri

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

Uygulamayı `%LOCALAPPDATA%\Programs\Lyrics` klasörüne kurar, Windows açılışına ekler, masaüstüne ve
Başlat menüsüne kısayol koyar. Kaldırmak için `install.ps1 -Uninstall`.

## Nasıl çalışır?

- Çalan şarkı ve konum, Windows'un medya oturumu API'sinden (`Windows.Media.Control`) okunur —
  Spotify'ın görev çubuğundaki medya kontrolüyle aynı kaynak
- Pencere, piksel başına saydamlık için katmanlı pencere (`UpdateLayeredWindow`) olarak çizilir
