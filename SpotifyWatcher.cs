using System.Diagnostics;
using Windows.Media.Control;

namespace Lyrics;

internal sealed record TrackInfo(string Title, string Artist, string Album, double DurationSec)
{
    public string Key => $"{Artist}\u001f{Title}";
}

/// <summary>
/// Windows medya oturumlarından (Spotify'ın görev çubuğu medya kontrolü) çalan şarkıyı ve konumu okur.
/// Spotify arka planda / simge durumunda olsa da çalışır.
/// </summary>
internal sealed class SpotifyWatcher : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private bool _busy;

    // Yerel saat: Spotify konumu seyrek bildirir, aradaki süreyi kendimiz sayarız.
    private TimeSpan _anchorPos;
    private long _anchorTicks = Stopwatch.GetTimestamp();
    private DateTimeOffset _lastTimelineUpdate;

    // Kapak rengi: Spotify kapağı başlıktan biraz sonra günceller; iki kez okuyoruz.
    private long _trackChangedTicks = Stopwatch.GetTimestamp();
    private int _artReads;

    public TrackInfo? Track { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool HasSession { get; private set; }

    /// <summary>Albüm kapağından çıkarılan vurgu rengi (yoksa null).</summary>
    public Color? ArtColor { get; private set; }

    public event EventHandler? TrackChanged;
    public event EventHandler? StateChanged;
    public event EventHandler? ArtChanged;

    public TimeSpan Position => IsPlaying ? _anchorPos + Stopwatch.GetElapsedTime(_anchorTicks) : _anchorPos;

    public async Task StartAsync()
    {
        try { _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch { _manager = null; }

        _timer.Tick += async (_, _) => await PollAsync();
        _timer.Start();
        await PollAsync();
    }

    private void SetAnchor(TimeSpan pos)
    {
        _anchorPos = pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
        _anchorTicks = Stopwatch.GetTimestamp();
    }

    private GlobalSystemMediaTransportControlsSession? FindSpotify()
    {
        if (_manager == null) return null;
        foreach (var s in _manager.GetSessions())
        {
            if (s.SourceAppUserModelId?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true)
                return s;
        }
        return null;
    }

    private async Task PollAsync()
    {
        if (_busy || _manager == null) return;
        _busy = true;
        try
        {
            var session = FindSpotify();
            if (session == null)
            {
                if (HasSession || Track != null || IsPlaying)
                {
                    HasSession = false;
                    IsPlaying = false;
                    Track = null;
                    SetAnchor(TimeSpan.Zero);
                    TrackChanged?.Invoke(this, EventArgs.Empty);
                    StateChanged?.Invoke(this, EventArgs.Empty);
                }
                return;
            }

            bool sessionAppeared = !HasSession;
            HasSession = true;

            var props = await session.TryGetMediaPropertiesAsync();
            var timeline = session.GetTimelineProperties();
            var playback = session.GetPlaybackInfo();

            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            double duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;

            var info = new TrackInfo(props?.Title ?? "", props?.Artist ?? "", props?.AlbumTitle ?? "", duration);
            bool hasTitle = !string.IsNullOrWhiteSpace(info.Title);
            bool trackChanged = hasTitle
                ? Track == null || Track.Key != info.Key
                : Track != null;

            if (trackChanged)
            {
                Track = hasTitle ? info : null;
                _lastTimelineUpdate = default;
                SetAnchor(TimeSpan.Zero);
                _trackChangedTicks = Stopwatch.GetTimestamp();
                _artReads = 0;
                if (ArtColor != null)
                {
                    ArtColor = null;
                    ArtChanged?.Invoke(this, EventArgs.Empty);
                }
            }

            // Kapak rengini oku: değişimden 0,7 sn sonra, emin olmak için 3 sn sonra bir kez daha.
            if (Track != null && props?.Thumbnail != null && _artReads < 2)
            {
                double since = Stopwatch.GetElapsedTime(_trackChangedTicks).TotalSeconds;
                if ((_artReads == 0 && since > 0.7) || (_artReads == 1 && since > 3))
                {
                    _artReads++;
                    var color = await ReadArtColorAsync(props.Thumbnail);
                    if (color != ArtColor)
                    {
                        ArtColor = color;
                        ArtChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
            else if (Track != null && Track.DurationSec <= 0 && duration > 0)
            {
                Track = info; // süre bilgisi sonradan geldi
            }

            // Spotify konumu bildirdiyse saati ona eşitle.
            if (timeline.EndTime > TimeSpan.Zero && timeline.LastUpdatedTime != _lastTimelineUpdate)
            {
                _lastTimelineUpdate = timeline.LastUpdatedTime;
                var pos = timeline.Position;
                if (playing && timeline.LastUpdatedTime.Year > 2000)
                    pos += DateTimeOffset.Now - timeline.LastUpdatedTime;

                // Küçük titremeleri yok say; ileri/geri sarmaları yakala.
                var current = IsPlaying == playing ? Position : _anchorPos;
                if (trackChanged || Math.Abs((pos - current).TotalMilliseconds) > 350)
                    SetAnchor(pos);
            }

            if (playing != IsPlaying)
            {
                var current = Position; // eski duruma göre hesapla
                IsPlaying = playing;
                SetAnchor(current);
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (sessionAppeared)
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }

            if (trackChanged) TrackChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Spotify kapanırken vb. oturum geçici olarak hata verebilir; bir sonraki turda tekrar denenir.
        }
        finally
        {
            _busy = false;
        }
    }

    private static async Task<Color?> ReadArtColorAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumb)
    {
        try
        {
            using var ras = await thumb.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            using var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            ms.Position = 0;
            using var bmp = new Bitmap(ms);
            return SongColors.FromArtwork(bmp);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => _timer.Dispose();
}
