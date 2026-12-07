using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace Lyrics;

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "Lyrics";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string s && s.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\" {Program.AutostartArg}");
        else key.DeleteValue(RunValue, false);
    }
}

/// <summary>Tepside yaşayan uygulama: Spotify'ı izler, sözleri bulur, pencereyi yönetir.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly Settings _s;
    private readonly SpotifyWatcher _sp = new();
    private readonly LyricsProvider _provider = new();
    private readonly OverlayWindow _overlay;
    private readonly SettingsPanel _panel;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _visTimer = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 600 };

    private CancellationTokenSource? _cts;
    private DateTime _lastPlaying = DateTime.MinValue;
    private string _lyricsState = "";
    private Icon? _icon;
    private Color _iconAccent = Theme.Accent;

    public bool IsExiting { get; private set; }

    public TrayApp(bool showPanelOnStart)
    {
        _s = Settings.Load();

        _overlay = new OverlayWindow(_s, _sp);
        _ = _overlay.Handle;
        _overlay.BoundsCommitted += (_, _) => _s.Save();
        _overlay.AppearanceChanged += (_, _) => { QueueSave(); if (_panel!.Visible) _panel.RefreshState(); };

        _panel = new SettingsPanel(this, _s);
        _ = _panel.Handle;

        _menu = BuildMenu();
        _overlay.Menu = _menu;

        _tray = new NotifyIcon { Visible = true, ContextMenuStrip = _menu, Text = "Lyrics" };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); };
        UpdateIcon();

        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _s.Save(); };

        _sp.TrackChanged += async (_, _) => { ApplyAccent(); await LoadLyricsAsync(); };
        _sp.ArtChanged += (_, _) => ApplyAccent();
        _sp.StateChanged += (_, _) => UpdateVisibility();
        _visTimer.Tick += (_, _) =>
        {
            UpdateVisibility();
            UpdateTooltip();
            if (_panel.Visible) _panel.RefreshNowPlaying();
        };
        _visTimer.Start();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _overlay.SetLyrics(null, "Spotify'da bir şey çalmıyor");
        _lyricsState = "Spotify bekleniyor";
        _ = _sp.StartAsync();

        if (showPanelOnStart) ShowPanelFromAnyThread();
    }

    // ---------- Sözler ----------

    private async Task LoadLyricsAsync()
    {
        _cts?.Cancel();
        var track = _sp.Track;
        if (track == null)
        {
            _overlay.SetLyrics(null, "Spotify'da bir şey çalmıyor");
            _lyricsState = _sp.HasSession ? "Şarkı bilgisi yok" : "Spotify kapalı";
            return;
        }

        _overlay.SetLyrics(null, "Sözler aranıyor…");
        _lyricsState = "Sözler aranıyor…";
        var cts = _cts = new CancellationTokenSource();

        try
        {
            var result = await _provider.GetAsync(track, cts.Token);
            if (cts.IsCancellationRequested || _sp.Track?.Key != track.Key) return;

            if (result.Error != null)
            {
                _overlay.SetLyrics(null, "Sözlere ulaşılamadı (internet?)");
                _lyricsState = "Bağlantı hatası — \"Sözleri yeniden ara\"yı deneyin";
            }
            else if (result.Instrumental)
            {
                _overlay.SetLyrics(null, "♪  Enstrümantal  ♪");
                _lyricsState = "Enstrümantal";
            }
            else if (result.NotFound)
            {
                _overlay.SetLyrics(null, "Bu şarkının sözleri bulunamadı");
                _lyricsState = "Söz bulunamadı";
            }
            else
            {
                _overlay.SetLyrics(result, null);
                _lyricsState = result.Synced != null
                    ? $"Zamanlı sözler · {result.Synced.Count} satır"
                    : $"Zamanlamasız sözler · {result.Plain!.Length} satır";
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_panel.Visible) _panel.RefreshNowPlaying();
        }
    }

    /// <summary>Vurgu rengini şarkıya göre (kapak rengi, yoksa şarkı adından) ya da sabit mor olarak ayarla.</summary>
    public void ApplyAccent()
    {
        Color accent = Theme.Accent;
        if (_s.SongColors && _sp.Track is { } t)
            accent = _sp.ArtColor ?? SongColors.FromKey(t.Key);

        _overlay.SetAccent(accent);
        if (accent != _iconAccent)
        {
            _iconAccent = accent;
            UpdateIcon();
        }
    }

    public void RetryLyrics()
    {
        if (_sp.Track is { } t) _provider.Forget(t);
        _ = LoadLyricsAsync();
    }

    public (string Title, string Status) NowPlaying()
    {
        if (_sp.Track is not { } t)
            return (_sp.HasSession ? "Spotify açık, çalan bir şey yok" : "Spotify kapalı", "Müzik çalmaya başlayınca sözler görünür");
        string title = string.IsNullOrWhiteSpace(t.Artist) ? t.Title : $"{t.Title} — {t.Artist}";
        string state = (_sp.IsPlaying ? "▶ " : "❚❚ ") + _lyricsState;
        return (title, state);
    }

    // ---------- Görünürlük ----------

    private void UpdateVisibility()
    {
        bool playing = _sp.IsPlaying && _sp.Track != null;
        if (playing) _lastPlaying = DateTime.Now;

        bool show = _s.Visible &&
                    (!_s.HideWhenPaused || playing || (DateTime.Now - _lastPlaying).TotalSeconds < 3);

        if (show && !_overlay.Visible) _overlay.Show();
        else if (!show && _overlay.Visible) _overlay.Hide();
    }

    public void SetVisible(bool visible)
    {
        _s.Visible = visible;
        _s.Save();
        UpdateVisibility();
        RefreshUi();
    }

    public void SetLocked(bool locked)
    {
        _s.Locked = locked;
        _s.Save();
        _overlay.ApplyLock();
        RefreshUi();
        if (locked && _s.Visible)
            _tray.ShowBalloonTip(1500, "Lyrics kilitlendi", "Tıklamalar arkaya geçiyor. Açmak için Ctrl+Alt+L veya tepsi menüsü.", ToolTipIcon.None);
    }

    public void ResetPosition()
    {
        _overlay.ResetPosition();
        _s.Save();
    }

    public void SetDesign(Design design)
    {
        _s.Design = design;
        SettingsChanged();
        RefreshUi();
    }

    /// <summary>Panelde opaklık, yazı boyutu vb. değişti.</summary>
    public void SettingsChanged()
    {
        _overlay.Redraw(true);
        UpdateVisibility();
        QueueSave();
    }

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void RefreshUi()
    {
        if (_panel.Visible) _panel.RefreshState();
    }

    // ---------- Panel / menü ----------

    public void ShowPanelFromAnyThread()
    {
        if (_panel.IsDisposed || !_panel.IsHandleCreated) return;
        _panel.BeginInvoke(() => { if (!_panel.Visible) _panel.ShowNearTray(); else _panel.Activate(); });
    }

    private void TogglePanel()
    {
        if (_panel.Visible || (DateTime.Now - _panel.LastHidden).TotalMilliseconds < 250)
        {
            _panel.Hide();
            return;
        }
        _panel.ShowNearTray();
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), ForeColor = Theme.Text };

        var show = new ToolStripMenuItem("Sözleri göster", null, (_, _) => SetVisible(!_s.Visible));
        var lockItem = new ToolStripMenuItem("Kilitle (tıklamalar arkaya geçsin)", null, (_, _) => SetLocked(!_s.Locked)) { ShortcutKeyDisplayString = "Ctrl+Alt+L" };
        var settings = new ToolStripMenuItem("Ayarlar…", null, (_, _) => _panel.ShowNearTray()) { Font = new Font(SystemFonts.MenuFont ?? Control.DefaultFont, FontStyle.Bold) };

        var opacity = new ToolStripMenuItem("Opaklık");
        foreach (int p in new[] { 100, 85, 70, 50, 30 })
        {
            int v = p;
            opacity.DropDownItems.Add(new ToolStripMenuItem($"%{v}", null, (_, _) => { _s.Opacity = v / 100.0; SettingsChanged(); RefreshUi(); }) { Tag = v });
        }
        var bg = new ToolStripMenuItem("Arka plan");
        foreach (var (label, v) in new[] { ("Koyu", 75), ("Yarı saydam", 45), ("Hafif", 20), ("Yok (sadece yazı)", 0) })
        {
            int val = v;
            bg.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => { _s.BackgroundOpacity = val / 100.0; SettingsChanged(); RefreshUi(); }) { Tag = val });
        }

        var design = new ToolStripMenuItem("Tasarım");
        foreach (var d in Designs.All)
        {
            var dd = d;
            design.DropDownItems.Add(new ToolStripMenuItem(Designs.Name(dd), null, (_, _) => SetDesign(dd))
            {
                Tag = dd,
                ToolTipText = Designs.Describe(dd),
            });
        }

        var retry = new ToolStripMenuItem("Sözleri yeniden ara", null, (_, _) => RetryLyrics());
        var reset = new ToolStripMenuItem("Konumu sıfırla", null, (_, _) => ResetPosition());
        var autostart = new ToolStripMenuItem("Windows ile başlat", null, (_, _) => Autostart.Set(!Autostart.IsEnabled()));

        menu.Items.AddRange(new ToolStripItem[]
        {
            settings, new ToolStripSeparator(),
            show, lockItem, design, opacity, bg, new ToolStripSeparator(),
            retry, reset, autostart, new ToolStripSeparator(),
            new ToolStripMenuItem("Çıkış", null, (_, _) => ExitThread()),
        });

        menu.Opening += (_, _) =>
        {
            show.Checked = _s.Visible;
            lockItem.Checked = _s.Locked;
            autostart.Checked = Autostart.IsEnabled();
            retry.Enabled = _sp.Track != null;
            int op = (int)Math.Round(_s.Opacity * 100), bgv = (int)Math.Round(_s.BackgroundOpacity * 100);
            foreach (ToolStripMenuItem i in opacity.DropDownItems) i.Checked = (int)i.Tag! == op;
            foreach (ToolStripMenuItem i in bg.DropDownItems) i.Checked = (int)i.Tag! == bgv;
            foreach (ToolStripMenuItem i in design.DropDownItems) i.Checked = (Design)i.Tag! == _s.Design;
        };
        return menu;
    }

    private void UpdateTooltip()
    {
        string text = _sp.Track is { } t ? $"Lyrics — {t.Title}" : "Lyrics";
        if (text.Length > 127) text = text[..124] + "...";
        if (_tray.Text != text) _tray.Text = text;
    }

    // ---------- Simge ----------

    private void UpdateIcon()
    {
        var old = _icon;
        _icon = CreateTrayIcon(IsLightTaskbar() ? Color.FromArgb(30, 30, 30) : Color.White, _iconAccent);
        _tray.Icon = _icon;
        if (old != null)
        {
            Native.DestroyIcon(old.Handle);
            old.Dispose();
        }
    }

    private static bool IsLightTaskbar()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
    }

    /// <summary>Üç söz satırı; ortadaki vurgulu.</summary>
    private static Icon CreateTrayIcon(Color color, Color accent)
    {
        int s = Math.Max(16, SystemInformation.SmallIconSize.Width);
        using var bmp = new Bitmap(s, s);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float pw = Math.Max(1.6f, s / 9f);
            using var dim = new Pen(Color.FromArgb(140, color), pw) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var main = new Pen(accent, pw * 1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(dim, s * 0.25f, s * 0.22f, s * 0.75f, s * 0.22f);
            g.DrawLine(main, s * 0.12f, s * 0.50f, s * 0.88f, s * 0.50f);
            g.DrawLine(dim, s * 0.20f, s * 0.78f, s * 0.80f, s * 0.78f);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) UpdateIcon();
    }

    protected override void ExitThreadCore()
    {
        IsExiting = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _cts?.Cancel();
        _visTimer.Dispose();
        _saveTimer.Dispose();
        _s.Save();
        _sp.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _overlay.Dispose();
        _panel.Dispose();
        base.ExitThreadCore();
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(43, 43, 43);
        private static readonly Color Hover = Color.FromArgb(65, 65, 65);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Color.FromArgb(70, 70, 70);
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color SeparatorDark => Color.FromArgb(70, 70, 70);
        public override Color SeparatorLight => Bg;
        public override Color CheckBackground => Hover;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
    }
}
