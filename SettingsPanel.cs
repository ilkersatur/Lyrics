namespace Lyrics;

/// <summary>Tepsi simgesine sol tıklayınca saatin üstünde açılan ayar paneli.</summary>
internal sealed class SettingsPanel : Form
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_LOCK = 1, HOTKEY_SHOW = 2;

    private readonly TrayApp _app;
    private readonly Settings _s;

    private readonly Label _nowTitle = new(), _nowStatus = new();
    private readonly ToggleSwitch _show = new(), _lock = new(), _hidePaused = new(), _trackInfo = new(), _songColors = new(), _autostart = new();
    private readonly FlatSlider _opacity = new(), _bgOpacity = new(), _font = new(), _offset = new();
    private readonly Label _opacityVal = new(), _bgVal = new(), _fontVal = new(), _offsetVal = new();
    private readonly Dictionary<Design, FlatButton> _designButtons = new();
    private readonly Label _designHint = new();
    private int _fullHeight;
    private bool _syncing;

    public DateTime LastHidden { get; private set; } = DateTime.MinValue;

    public SettingsPanel(TrayApp app, Settings settings)
    {
        _app = app;
        _s = settings;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;

        BuildLayout();
        WireEvents();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    private void BuildLayout()
    {
        int width = S(350), m = S(16), y = S(14), inner = width - 2 * m;

        Controls.Add(new Label { Text = "Lyrics", Font = new Font("Segoe UI Semibold", 12f), AutoSize = true, Location = new Point(m, y - S(2)) });
        _show.Size = new Size(S(46), S(24));
        _show.Location = new Point(width - m - _show.Width, y);
        Controls.Add(_show);
        y += S(34);

        _nowTitle.AutoSize = false;
        _nowTitle.AutoEllipsis = true;
        _nowTitle.Font = new Font("Segoe UI Semibold", 9f);
        _nowTitle.ForeColor = Theme.Accent;
        _nowTitle.Location = new Point(m, y);
        _nowTitle.Size = new Size(inner, S(20));
        Controls.Add(_nowTitle);
        y += S(20);

        _nowStatus.AutoSize = false;
        _nowStatus.AutoEllipsis = true;
        _nowStatus.ForeColor = Theme.Dim;
        _nowStatus.Location = new Point(m, y);
        _nowStatus.Size = new Size(inner, S(20));
        Controls.Add(_nowStatus);
        y += S(28);

        AddSeparator(ref y, m, inner);

        // Hazır tasarımlar: 3 x 2 düğme
        Controls.Add(new Label { Text = "Tasarım", AutoSize = true, Location = new Point(m, y) });
        y += S(22);
        int cols = 3, gap = S(6);
        int bw0 = (inner - (cols - 1) * gap) / cols, bh0 = S(30);
        for (int i = 0; i < Designs.All.Length; i++)
        {
            var d = Designs.All[i];
            var btn = new FlatButton
            {
                Text = Designs.Name(d),
                Location = new Point(m + (i % cols) * (bw0 + gap), y + (i / cols) * (bh0 + gap)),
                Size = new Size(bw0, bh0),
            };
            btn.Click += (_, _) => _app.SetDesign(d);
            btn.MouseEnter += (_, _) => _designHint.Text = Designs.Describe(d);
            btn.MouseLeave += (_, _) => _designHint.Text = Designs.Describe(_s.Design);
            _designButtons[d] = btn;
            Controls.Add(btn);
        }
        y += ((Designs.All.Length + cols - 1) / cols) * (bh0 + gap);
        _designHint.AutoSize = false;
        _designHint.AutoEllipsis = true;
        _designHint.ForeColor = Theme.Dim;
        _designHint.Font = new Font("Segoe UI", 8f);
        _designHint.Location = new Point(m, y);
        _designHint.Size = new Size(inner, S(18));
        Controls.Add(_designHint);
        y += S(26);

        AddSeparator(ref y, m, inner);

        AddSliderRow("Opaklık", _opacity, _opacityVal, 20, 100, 5, ref y, m, width);
        AddSliderRow("Arka plan", _bgOpacity, _bgVal, 0, 100, 5, ref y, m, width);
        AddSliderRow("Yazı boyutu", _font, _fontVal, 12, 60, 1, ref y, m, width);
        AddSliderRow("Senkron ayarı", _offset, _offsetVal, -30, 30, 1, ref y, m, width);

        AddSeparator(ref y, m, inner);

        AddToggleRow(_lock, "Kilitle", "Tıklamalar arkaya geçer · Ctrl+Alt+L", ref y, m, width);
        AddToggleRow(_hidePaused, "Müzik durunca gizle", null, ref y, m, width);
        AddToggleRow(_trackInfo, "Şarkı adını göster", null, ref y, m, width);
        AddToggleRow(_songColors, "Şarkıya göre renk", "Renk albüm kapağından alınır", ref y, m, width);
        AddToggleRow(_autostart, "Windows ile başlat", null, ref y, m, width);

        AddSeparator(ref y, m, inner);

        int bw = (inner - S(8)) / 2;
        var reset = new FlatButton { Text = "Konumu sıfırla", Location = new Point(m, y), Size = new Size(bw, S(30)) };
        reset.Click += (_, _) => _app.ResetPosition();
        var retry = new FlatButton { Text = "Sözleri yeniden ara", Location = new Point(m + bw + S(8), y), Size = new Size(bw, S(30)) };
        retry.Click += (_, _) => _app.RetryLyrics();
        Controls.Add(reset);
        Controls.Add(retry);
        y += S(40);

        Controls.Add(new Label
        {
            Text = "Pencerede: sürükle = taşı · tekerlek = yazı · Ctrl+tekerlek = opaklık",
            AutoSize = true,
            Font = new Font("Segoe UI", 8f),
            ForeColor = Color.FromArgb(140, 140, 140),
            Location = new Point(m, y),
        });
        y += S(26);

        _fullHeight = y;
        ClientSize = new Size(width, y);
    }

    private void AddSeparator(ref int y, int m, int inner)
    {
        Controls.Add(new Panel { BackColor = Color.FromArgb(58, 58, 58), Location = new Point(m, y), Size = new Size(inner, 1) });
        y += S(12);
    }

    private void AddSliderRow(string title, FlatSlider slider, Label value, int min, int max, int wheel, ref int y, int m, int width)
    {
        Controls.Add(new Label { Text = title, AutoSize = true, Location = new Point(m, y) });
        value.AutoSize = false;
        value.TextAlign = ContentAlignment.TopRight;
        value.ForeColor = Theme.Dim;
        value.Location = new Point(width - m - S(70), y);
        value.Size = new Size(S(70), S(20));
        Controls.Add(value);
        y += S(20);

        slider.Minimum = min;
        slider.Maximum = max;
        slider.WheelStep = wheel;
        slider.Location = new Point(m - S(6), y);
        slider.Size = new Size(width - 2 * m + S(12), S(28));
        Controls.Add(slider);
        y += S(34);
    }

    private void AddToggleRow(ToggleSwitch sw, string title, string? hint, ref int y, int m, int width)
    {
        int rowH = hint == null ? S(32) : S(44);
        var lbl = new Label { Text = title, AutoSize = true, Location = new Point(m, y + S(hint == null ? 6 : 2)), Cursor = Cursors.Hand };
        lbl.Click += (_, _) => sw.Checked = !sw.Checked;
        Controls.Add(lbl);
        if (hint != null)
            Controls.Add(new Label { Text = hint, AutoSize = true, Font = new Font("Segoe UI", 8f), ForeColor = Theme.Dim, Location = new Point(m, y + S(22)) });

        sw.Size = new Size(S(40), S(20));
        sw.Location = new Point(width - m - sw.Width, y + (rowH - sw.Height) / 2 - S(2));
        Controls.Add(sw);
        y += rowH;
    }

    private void WireEvents()
    {
        _show.CheckedChanged += (_, _) => { if (!_syncing) _app.SetVisible(_show.Checked); };
        _lock.CheckedChanged += (_, _) => { if (!_syncing) _app.SetLocked(_lock.Checked); };
        _hidePaused.CheckedChanged += (_, _) => { if (_syncing) return; _s.HideWhenPaused = _hidePaused.Checked; _app.SettingsChanged(); };
        _trackInfo.CheckedChanged += (_, _) => { if (_syncing) return; _s.ShowTrackInfo = _trackInfo.Checked; _app.SettingsChanged(); };
        _songColors.CheckedChanged += (_, _) => { if (_syncing) return; _s.SongColors = _songColors.Checked; _app.ApplyAccent(); _app.SettingsChanged(); };
        _autostart.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            Autostart.Set(_autostart.Checked);
            RefreshState();
        };

        _opacity.ValueChanged += (_, _) => { if (_syncing) return; _s.Opacity = _opacity.Value / 100.0; UpdateValueLabels(); _app.SettingsChanged(); };
        _bgOpacity.ValueChanged += (_, _) => { if (_syncing) return; _s.BackgroundOpacity = _bgOpacity.Value / 100.0; UpdateValueLabels(); _app.SettingsChanged(); };
        _font.ValueChanged += (_, _) => { if (_syncing) return; _s.FontSize = _font.Value; UpdateValueLabels(); _app.SettingsChanged(); };
        _offset.ValueChanged += (_, _) => { if (_syncing) return; _s.OffsetMs = _offset.Value * 100; UpdateValueLabels(); _app.SettingsChanged(); };
    }

    public void RefreshState()
    {
        _syncing = true;
        try
        {
            _show.SetSilently(_s.Visible);
            _lock.SetSilently(_s.Locked);
            _hidePaused.SetSilently(_s.HideWhenPaused);
            _trackInfo.SetSilently(_s.ShowTrackInfo);
            _songColors.SetSilently(_s.SongColors);
            _autostart.SetSilently(Autostart.IsEnabled());
            _opacity.SetSilently((int)Math.Round(_s.Opacity * 100));
            _bgOpacity.SetSilently((int)Math.Round(_s.BackgroundOpacity * 100));
            _font.SetSilently(_s.FontSize);
            _offset.SetSilently(_s.OffsetMs / 100);
            foreach (var (d, btn) in _designButtons) btn.Selected = d == _s.Design;
            _designHint.Text = Designs.Describe(_s.Design);
        }
        finally { _syncing = false; }
        UpdateValueLabels();
        RefreshNowPlaying();
    }

    private void UpdateValueLabels()
    {
        _opacityVal.Text = $"%{(int)Math.Round(_s.Opacity * 100)}";
        _bgVal.Text = $"%{(int)Math.Round(_s.BackgroundOpacity * 100)}";
        _fontVal.Text = $"{_s.FontSize} pt";
        double off = _s.OffsetMs / 1000.0;
        _offsetVal.Text = off == 0 ? "0 sn" : $"{(off > 0 ? "+" : "")}{off:0.0} sn";
    }

    public void RefreshNowPlaying()
    {
        var (title, status) = _app.NowPlaying();
        _nowTitle.Text = title;
        _nowStatus.Text = status;
    }

    public void ShowNearTray()
    {
        RefreshState();
        var screen = Screen.FromPoint(Cursor.Position);
        var wa = screen.WorkingArea;
        var b = screen.Bounds;
        int gap = S(12);

        // Küçük ekranlarda panel ekrana sığmazsa kaydırılabilir olsun
        int maxH = wa.Height - 2 * gap;
        AutoScroll = _fullHeight > maxH;
        ClientSize = new Size(ClientSize.Width, Math.Min(_fullHeight, maxH));

        int x = wa.Right - Width - gap;
        int y = wa.Bottom - Height - gap;
        if (wa.Top > b.Top) y = wa.Top + gap;
        if (wa.Left > b.Left) x = wa.Left + gap;
        Location = new Point(x, y);
        Show();
        Activate();
        _show.Focus();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HidePanel();
    }

    private void HidePanel()
    {
        if (!Visible) return;
        Hide();
        LastHidden = DateTime.Now;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) HidePanel();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePanel();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
        int dark = 1;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));

        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
        Native.RegisterHotKey(Handle, HOTKEY_LOCK, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.L);
        Native.RegisterHotKey(Handle, HOTKEY_SHOW, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.K);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Native.UnregisterHotKey(Handle, HOTKEY_LOCK);
        Native.UnregisterHotKey(Handle, HOTKEY_SHOW);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HOTKEY_LOCK) _app.SetLocked(!_s.Locked);
            else if (id == HOTKEY_SHOW) _app.SetVisible(!_s.Visible);
            return;
        }
        base.WndProc(ref m);
    }
}
