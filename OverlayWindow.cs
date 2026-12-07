using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Lyrics;

/// <summary>
/// Her şeyin üstünde duran, yarı saydam söz penceresi.
/// Piksel başına saydamlık için katmanlı pencere (UpdateLayeredWindow) kullanır.
/// - Sürükle: taşı · Kenarlar: boyutlandır · Sağ tık: menü
/// - Tekerlek: yazı boyutu · Ctrl+Tekerlek: opaklık
/// - Kilitliyken tıklamalar arkadaki pencereye geçer.
/// </summary>
internal sealed class OverlayWindow : Form
{
    private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
                      WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;

    private readonly Settings _s;
    private readonly SpotifyWatcher _sp;
    private readonly System.Windows.Forms.Timer _frame = new() { Interval = 16 };
    private readonly FontFamily _family = new("Segoe UI");

    private LyricsResult? _lyrics;
    private string? _status;
    private float _scroll = -1;
    private int _lastTarget = int.MinValue;
    private long _lastTick = Stopwatch.GetTimestamp();
    private bool _dirty = true;
    private bool _hover;

    // Şarkıya göre vurgu rengi; yeni renge yumuşakça geçilir.
    private Color _accent = Theme.Accent;
    private Color _accentTarget = Theme.Accent;
    private float _accentR = Theme.Accent.R, _accentG = Theme.Accent.G, _accentB = Theme.Accent.B;

    public ContextMenuStrip? Menu { get; set; }

    /// <summary>Kullanıcı taşıma/boyutlandırmayı bitirdi.</summary>
    public event EventHandler? BoundsCommitted;

    /// <summary>Tekerlekle yazı boyutu / opaklık değişti.</summary>
    public event EventHandler? AppearanceChanged;

    public OverlayWindow(Settings settings, SpotifyWatcher spotify)
    {
        _s = settings;
        _sp = spotify;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = new Size(260, 90);
        Text = "Lyrics";

        Bounds = InitialBounds();
        _frame.Tick += OnFrame;
        _frame.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            if (_s?.Locked == true) cp.ExStyle |= WS_EX_TRANSPARENT;
            return cp;
        }
    }

    private float UiScale => DeviceDpi / 96f;
    private int S(float px) => (int)Math.Round(px * UiScale);

    // ---------- Durum ----------

    public void SetLyrics(LyricsResult? lyrics, string? status)
    {
        _lyrics = lyrics;
        _status = status;
        _scroll = -1;
        _lastTarget = int.MinValue;
        _dirty = true;
    }

    public void SetAccent(Color c)
    {
        _accentTarget = c;
        _dirty = true;
    }

    public void Redraw(bool now)
    {
        _dirty = true;
        if (now) Render();
    }

    public void ApplyLock()
    {
        if (!IsHandleCreated) return;
        int ex = Native.GetWindowLong(Handle, -20);
        ex = _s.Locked ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        Native.SetWindowLong(Handle, -20, ex);
        Redraw(true);
    }

    public void ResetPosition()
    {
        _s.W = 0;
        Bounds = InitialBounds();
        BoundsCommitted?.Invoke(this, EventArgs.Empty);
        Redraw(true);
    }

    private Rectangle InitialBounds()
    {
        if (_s.W > 0 && _s.H > 0)
        {
            var r = new Rectangle(_s.X, _s.Y, _s.W, _s.H);
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(r)))
                return r;
        }
        var wa = Screen.PrimaryScreen!.WorkingArea;
        float k = (Screen.PrimaryScreen is { } p ? DpiOf(p) : 96) / 96f;
        int w = (int)(760 * k), h = (int)(230 * k);
        return new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Bottom - h - (int)(70 * k), w, h);
    }

    private static int DpiOf(Screen s)
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return (int)g.DpiX;
    }

    // ---------- Pencere mesajları ----------

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0084: // WM_NCHITTEST
                if (_s.Locked) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT
                {
                    long lp = m.LParam.ToInt64();
                    var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                    int g = S(10);
                    bool l = p.X < g, r = p.X >= Width - g, t = p.Y < g, b = p.Y >= Height - g;
                    int hit = t && l ? 13 : t && r ? 14 : b && l ? 16 : b && r ? 17 : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 2;
                    m.Result = (IntPtr)hit;
                }
                return;

            case 0x0021: // WM_MOUSEACTIVATE → odak çalma
                m.Result = (IntPtr)3; // MA_NOACTIVATE
                return;

            case 0x00A4: // WM_NCRBUTTONDOWN (sistem menüsünü engelle)
            case 0x007B: // WM_CONTEXTMENU
                return;

            case 0x00A5: // WM_NCRBUTTONUP
                Menu?.Show(Cursor.Position);
                return;

            case 0x00A3: // WM_NCLBUTTONDBLCLK (büyütmeyi engelle)
                return;

            case 0x020A: // WM_MOUSEWHEEL
            {
                long wp = m.WParam.ToInt64();
                int delta = (short)((wp >> 16) & 0xFFFF);
                bool ctrl = (wp & 0x0008) != 0;
                int dir = delta > 0 ? 1 : -1;
                if (ctrl) _s.Opacity = Math.Round(Math.Clamp(_s.Opacity + dir * 0.05, 0.2, 1.0), 2);
                else _s.FontSize = Math.Clamp(_s.FontSize + dir, 12, 60);
                Redraw(true);
                AppearanceChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            case 0x0232: // WM_EXITSIZEMOVE
                _s.X = Left; _s.Y = Top; _s.W = Width; _s.H = Height;
                BoundsCommitted?.Invoke(this, EventArgs.Empty);
                break;
        }
        base.WndProc(ref m);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Visible) Redraw(true);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Redraw(true);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Redraw(true);
    }

    // ---------- Animasyon ----------

    private int TargetIndex()
    {
        if (_status != null || _lyrics == null) return 0;

        if (_lyrics.Synced is { Count: > 0 } lines)
        {
            var pos = _sp.Position + TimeSpan.FromMilliseconds(_s.OffsetMs);
            int lo = 0, hi = lines.Count - 1, idx = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (lines[mid].Time <= pos) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return idx;
        }

        if (_lyrics.Plain is { Length: > 0 } plain)
        {
            double dur = _sp.Track?.DurationSec ?? 0;
            if (dur <= 0) return 0;
            double f = (_sp.Position.TotalSeconds + _s.OffsetMs / 1000.0) / dur;
            return Math.Clamp((int)(f * plain.Length), 0, plain.Length - 1);
        }
        return 0;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Stopwatch.GetElapsedTime(_lastTick, now).TotalSeconds;
        _lastTick = now;
        if (!Visible) return;

        bool hover = !_s.Locked && Bounds.Contains(Cursor.Position);
        if (hover != _hover) { _hover = hover; _dirty = true; }

        // Karaoke dolgusu her karede ilerler
        if (_s.Design == Design.Karaoke && _sp.IsPlaying && _status == null && _lyrics?.Synced != null)
            _dirty = true;

        int target = TargetIndex();
        if (target != _lastTarget)
        {
            if (Math.Abs(target - _scroll) > 4) _scroll = target; // ileri/geri sarma: atla
            _lastTarget = target;
            _dirty = true;
        }

        if (_accent != _accentTarget)
        {
            float k = (float)Math.Min(1.0, dt * 3.0);
            _accentR += (_accentTarget.R - _accentR) * k;
            _accentG += (_accentTarget.G - _accentG) * k;
            _accentB += (_accentTarget.B - _accentB) * k;
            if (Math.Abs(_accentTarget.R - _accentR) + Math.Abs(_accentTarget.G - _accentG) + Math.Abs(_accentTarget.B - _accentB) < 1.5f)
            {
                _accentR = _accentTarget.R; _accentG = _accentTarget.G; _accentB = _accentTarget.B;
            }
            _accent = Color.FromArgb((int)Math.Round(_accentR), (int)Math.Round(_accentG), (int)Math.Round(_accentB));
            if (Math.Abs(_accentTarget.R - _accentR) + Math.Abs(_accentTarget.G - _accentG) + Math.Abs(_accentTarget.B - _accentB) < 1.5f)
                _accent = _accentTarget;
            _dirty = true;
        }

        float diff = target - _scroll;
        if (Math.Abs(diff) > 0.001f)
        {
            _scroll += diff * (float)Math.Min(1.0, dt * 8.0);
            if (Math.Abs(target - _scroll) < 0.002f) _scroll = target;
            _dirty = true;
        }

        if (_dirty) Render();
    }

    // ---------- Çizim ----------

    private enum Align { Center, Left }

    /// <summary>Bir tasarımın satırları nasıl çizdiği.</summary>
    private sealed class LineStyle
    {
        public int Before = 99, After = 99;   // etkin satırın üstünde / altında kaç satır görünsün
        public Align Align = Align.Center;
        public float CenterY = 0.5f;           // etkin satırın alandaki dikey yeri (0 = üst, 1 = alt)
        public float DimScale = 0.74f;         // etkin olmayan satırların boyut oranı
        public float LineGap = 1.6f;
        public Color Active = Color.White, Dim = Color.Gray;
        public float Shadow = 0.55f;
        public bool Glow;
        public bool Karaoke;
        public Color KaraokeFill;
        public bool TextBox;                   // satırın arkasına kutu (altyazı)
        public Color BoxColor;
    }

    private LineStyle StyleFor(Design d)
    {
        var hi = SongColors.Lerp(Color.White, _accent, 0.6f);
        var dim = SongColors.Lerp(Color.FromArgb(175, 175, 180), _accent, 0.18f);
        return d switch
        {
            Design.Karaoke => new LineStyle
            {
                Before = 0, After = 1, CenterY = 0.42f, LineGap = 1.5f, DimScale = 0.7f,
                Active = Color.FromArgb(235, 235, 240), Dim = dim,
                Karaoke = true, KaraokeFill = SongColors.Lerp(_accent, Color.White, 0.15f),
            },
            Design.Minimal => new LineStyle
            {
                Before = 0, After = 1, CenterY = 0.45f, DimScale = 0.68f,
                Active = SongColors.Lerp(Color.White, _accent, 0.35f), Dim = Color.FromArgb(215, 215, 220),
                Shadow = 0.95f,
            },
            Design.Neon => new LineStyle
            {
                Active = SongColors.Lerp(_accent, Color.White, 0.35f),
                Dim = SongColors.Lerp(Color.FromArgb(60, 60, 70), _accent, 0.55f),
                Glow = true, Shadow = 0.3f,
            },
            Design.Cam => new LineStyle
            {
                Align = Align.Left, Active = Color.White, Dim = Color.FromArgb(200, 200, 210), Shadow = 0.35f,
            },
            Design.Altyazi => new LineStyle
            {
                Before = 0, After = 0, CenterY = 0.74f, DimScale = 0.9f,
                Active = Color.White, Dim = Color.White, Shadow = 0.2f,
                TextBox = true, BoxColor = Color.FromArgb((int)(70 + 160 * _s.BackgroundOpacity), 0, 0, 0),
            },
            _ => new LineStyle { Active = hi, Dim = dim },
        };
    }

    private void Render()
    {
        if (!IsHandleCreated || !Visible) return;
        _dirty = false;

        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            float sc = UiScale;
            var design = _s.Design;
            DrawBackground(g, w, h, sc, design);

            var area = new RectangleF(18 * sc, 10 * sc, w - 36 * sc, h - 20 * sc);
            var style = StyleFor(design);
            bool left = style.Align == Align.Left;

            if (_s.ShowTrackInfo && _sp.Track is { } t)
            {
                string info = string.IsNullOrWhiteSpace(t.Artist) ? t.Title : $"{t.Title}  ·  {t.Artist}";
                float px = 9.5f * DeviceDpi / 72f;
                DrawText(g, "♪  " + info, area.X, area.Y + px * 0.75f, px, area.Width, Color.FromArgb(235, _accent),
                         design is Design.Minimal or Design.Altyazi ? 0.9f : 0.5f, alignLeft: true, bold: false,
                         glow: design == Design.Neon ? Color.FromArgb(120, _accent) : null);
                float used = px * 1.9f;
                area = new RectangleF(area.X, area.Y + used, area.Width, area.Height - used);
            }

            g.SetClip(area);
            float basePx = _s.FontSize * DeviceDpi / 72f;
            float x = left ? area.X : area.X + area.Width / 2;

            if (_status != null || _lyrics == null)
            {
                DrawText(g, _status ?? "", x, area.Y + area.Height * style.CenterY, basePx * 0.8f, area.Width,
                         Color.FromArgb(230, style.Active), style.Shadow, alignLeft: left,
                         glow: style.Glow ? Color.FromArgb(200, _accent) : null,
                         box: style.TextBox ? style.BoxColor : null);
            }
            else
            {
                string[] texts = _lyrics.Synced?.Select(l => l.Text).ToArray() ?? _lyrics.Plain ?? Array.Empty<string>();
                DrawLines(g, texts, area, basePx, style);

                if (_lyrics.Synced == null && _lyrics.Plain != null)
                {
                    float small = 8f * DeviceDpi / 72f;
                    g.ResetClip();
                    DrawText(g, "zamanlama yok · tahmini", w - 18 * sc, h - 10 * sc - small * 0.4f, small, w, Color.FromArgb(150, 200, 200, 200), 0.4f, alignRight: true, bold: false);
                }
            }
        }

        UpdateLayered(bmp);
    }

    private void DrawBackground(Graphics g, int w, int h, float sc, Design design)
    {
        // Kilitli değilken arka plan tamamen 0 olmasın: yoksa fare pencereyi tutamaz.
        int minA = _s.Locked ? 0 : 2;
        int bgA = design is Design.Minimal or Design.Altyazi
            ? minA // bu tasarımlarda kutu yok; "Arka plan" ayarı altyazı kutusunu etkiler
            : Math.Max((int)Math.Round(_s.BackgroundOpacity * 255), minA);
        if (_hover) bgA = Math.Max(bgA, 110);

        var rect = new RectangleF(0, 0, w - 1, h - 1);
        using var path = Theme.Rounded(rect, 14 * sc);

        if (design == Design.Cam)
        {
            var top = SongColors.Lerp(Color.FromArgb(10, 10, 14), _accent, 0.45f);
            var bottom = SongColors.Lerp(Color.FromArgb(10, 10, 14), _accent, 0.12f);
            using var grad = new LinearGradientBrush(rect, Color.FromArgb(bgA, top), Color.FromArgb(bgA, bottom), LinearGradientMode.Vertical);
            g.FillPath(grad, path);
            if (bgA > 20)
            {
                using var shine = new Pen(Color.FromArgb(Math.Min(70, bgA / 2), 255, 255, 255), 1f);
                g.DrawLine(shine, 14 * sc, 1, w - 14 * sc, 1);
            }
        }
        else
        {
            var baseColor = design == Design.Neon
                ? SongColors.Lerp(Color.FromArgb(8, 6, 14), _accent, 0.08f)
                : SongColors.Lerp(Color.FromArgb(14, 14, 18), _accent, 0.16f);
            using var bg = new SolidBrush(Color.FromArgb(bgA, baseColor));
            g.FillPath(bg, path);
        }

        if (design == Design.Neon)
        {
            int a = (int)(60 + 150 * _s.BackgroundOpacity);
            using var neon = new Pen(Color.FromArgb(a, _accent), 1.6f * sc);
            using var inner = Theme.Rounded(RectangleF.Inflate(rect, -1.5f * sc, -1.5f * sc), 13 * sc);
            g.DrawPath(neon, inner);
        }

        if (_hover)
        {
            using var pen = new Pen(Color.FromArgb(150, _accent), 1f);
            g.DrawPath(pen, path);
            DrawGrip(g, w, h, sc);
        }
    }

    /// <summary>Karaoke için etkin satırın ne kadarının söylendiği (0-1); zamanlama yoksa -1.</summary>
    private float LineProgress()
    {
        if (_lyrics?.Synced is not { Count: > 0 } lines || _lastTarget < 0 || _lastTarget >= lines.Count) return -1;
        var pos = _sp.Position + TimeSpan.FromMilliseconds(_s.OffsetMs);
        var start = lines[_lastTarget].Time;
        var end = _lastTarget + 1 < lines.Count ? lines[_lastTarget + 1].Time : start + TimeSpan.FromSeconds(4);
        double dur = Math.Min((end - start).TotalSeconds * 0.92, 7.0);
        if (dur <= 0.2) return 1;
        return (float)Math.Clamp((pos - start).TotalSeconds / dur, 0, 1);
    }

    private void DrawLines(Graphics g, string[] texts, RectangleF area, float basePx, LineStyle st)
    {
        if (texts.Length == 0) return;
        float lineH = basePx * st.LineGap;
        float cy = area.Y + area.Height * st.CenterY;
        bool left = st.Align == Align.Left;
        float x = left ? area.X : area.X + area.Width / 2;
        int half = (int)Math.Ceiling(area.Height / lineH) + 1;
        int center = (int)Math.Round(_scroll);
        float karaoke = st.Karaoke ? LineProgress() : -1;

        for (int k = center - half; k <= center + half; k++)
        {
            if (k < 0 || k >= texts.Length) continue;
            float rel = k - _scroll;
            float d = Math.Abs(rel);
            float emph = Math.Max(0f, 1f - d);

            float alpha = Math.Clamp(1f - d * 0.33f, 0.14f, 1f);

            // Tasarımın izin verdiğinden uzak satırlar hızla kaybolsun
            float extra = d - (rel < 0 ? st.Before : st.After);
            if (extra > 0) alpha *= Math.Clamp(1f - extra * 1.6f, 0f, 1f);

            float y = cy + rel * lineH;
            float edge = Math.Min(y - area.Top, area.Bottom - y) / (lineH * 0.9f);
            alpha *= Math.Clamp(edge, 0f, 1f);
            if (alpha <= 0.01f) continue;

            float size = basePx * (st.DimScale + (1f - st.DimScale) * emph);
            var color = Color.FromArgb((int)(alpha * 255), SongColors.Lerp(st.Dim, st.Active, emph));
            string text = string.IsNullOrWhiteSpace(texts[k]) ? "♪" : texts[k];
            bool current = k == _lastTarget && emph > 0.5f;

            DrawText(g, text, x, y, size, area.Width, color, st.Shadow * alpha, alignLeft: left, bold: emph > 0.5f,
                     glow: st.Glow && emph > 0.05f ? Color.FromArgb((int)(alpha * (0.35f + 0.65f * emph) * 255), _accent) : null,
                     progress: current ? karaoke : -1,
                     progressColor: Color.FromArgb((int)(alpha * 255), st.KaraokeFill),
                     box: st.TextBox ? Color.FromArgb((int)(st.BoxColor.A * alpha), st.BoxColor) : null);
        }
    }

    private void DrawText(Graphics g, string text, float x, float cy, float emPx, float maxW, Color fill, float shadow,
                          bool alignLeft = false, bool alignRight = false, bool bold = true,
                          Color? glow = null, float progress = -1, Color? progressColor = null, Color? box = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var path = new GraphicsPath();
        path.AddString(text, _family, (int)(bold ? FontStyle.Bold : FontStyle.Regular), emPx, PointF.Empty, StringFormat.GenericTypographic);
        var b = path.GetBounds();
        if (b.Width <= 0) return;

        // Altyazı kutusu için kenar payı bırak
        float boxPad = box is { A: > 0 } ? emPx * 0.4f : 0f;
        float avail = maxW - 2 * boxPad;
        float k = b.Width > avail ? avail / b.Width : 1f;
        using (var m = new Matrix())
        {
            m.Translate(alignLeft ? x + boxPad : alignRight ? x - boxPad : x, cy);
            m.Scale(k, k);
            float ox = alignLeft ? b.X : alignRight ? b.Right : b.X + b.Width / 2;
            m.Translate(-ox, -emPx * 0.68f);
            path.Transform(m);
        }

        if (box is { A: > 0 } bc)
        {
            var r = path.GetBounds();
            r.Inflate(emPx * k * 0.35f, emPx * k * 0.2f);
            using var bp = Theme.Rounded(r, emPx * k * 0.22f);
            using var bb = new SolidBrush(bc);
            g.FillPath(bb, bp);
        }

        if (glow is { A: > 0 } gc)
        {
            for (int i = 4; i >= 1; i--)
            {
                using var gp = new Pen(Color.FromArgb(Math.Clamp((int)(gc.A * 0.11f), 0, 255), gc), emPx * k * 0.075f * i)
                { LineJoin = LineJoin.Round };
                g.DrawPath(gp, path);
            }
        }

        if (shadow > 0)
        {
            using var pen = new Pen(Color.FromArgb((int)(Math.Clamp(shadow, 0, 1) * 200), 0, 0, 0), Math.Max(2f, emPx * k * 0.13f))
            { LineJoin = LineJoin.Round };
            g.DrawPath(pen, path);
        }

        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);

        // Karaoke: söylenen kısım soldan sağa renkle dolar
        if (progress > 0 && progressColor is { } pc)
        {
            var r = path.GetBounds();
            var state = g.Save();
            g.SetClip(new RectangleF(r.X - 2, r.Y - emPx, (r.Width + 4) * progress, r.Height + 2 * emPx), CombineMode.Intersect);
            using var pb = new SolidBrush(pc);
            g.FillPath(pb, path);
            g.Restore(state);
        }
    }

    private static void DrawGrip(Graphics g, int w, int h, float sc)
    {
        using var b = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
        float r = 1.6f * sc, step = 5 * sc;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j <= i; j++)
                g.FillEllipse(b, w - 8 * sc - j * step - r, h - 8 * sc - (i - j) * step - r, 2 * r, 2 * r);
    }

    private void UpdateLayered(Bitmap bmp)
    {
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(memDc, hBitmap);
        try
        {
            var size = new Native.SIZE(bmp.Width, bmp.Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(Left, Top);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Round(Math.Clamp(_s.Opacity, 0.1, 1.0) * 255),
                AlphaFormat = 1, // AC_SRC_ALPHA
            };
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frame.Dispose();
            _family.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int CX, CY; public SIZE(int cx, int cy) { CX = cx; CY = cy; } }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
}
