using System.Text.Json;

namespace Lyrics;

/// <summary>%APPDATA%\Lyrics\settings.json içinde saklanan ayarlar.</summary>
internal sealed class Settings
{
    // Söz penceresinin konumu ve boyutu (W = 0 ise varsayılan konum kullanılır)
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }

    /// <summary>Pencerenin genel opaklığı (yazılar dahil), 0.2 – 1.</summary>
    public double Opacity { get; set; } = 0.95;

    /// <summary>Arka plan kutusunun opaklığı, 0 (tamamen şeffaf) – 1.</summary>
    public double BackgroundOpacity { get; set; } = 0.45;

    /// <summary>Etkin satırın yazı boyutu (punto).</summary>
    public int FontSize { get; set; } = 22;

    /// <summary>Senkron düzeltmesi: pozitif = sözler daha erken gelir.</summary>
    public int OffsetMs { get; set; } = 0;

    /// <summary>Kilitliyken pencere tıklamaları arkaya geçirir, sürüklenemez.</summary>
    public bool Locked { get; set; } = false;

    /// <summary>Kullanıcı sözleri göstermek istiyor mu (ana anahtar).</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Spotify durunca / kapanınca pencereyi gizle.</summary>
    public bool HideWhenPaused { get; set; } = true;

    public bool ShowTrackInfo { get; set; } = true;

    /// <summary>Vurgu rengi albüm kapağından alınsın (kapalıysa sabit mor).</summary>
    public bool SongColors { get; set; } = true;

    private static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lyrics");

    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { /* bozuk dosya: varsayılanlar */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* kaydedilemedi: sessizce geç */ }
    }
}
