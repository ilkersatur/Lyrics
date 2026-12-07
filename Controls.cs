using System.Drawing.Drawing2D;

namespace Lyrics;

internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(32, 32, 32);
    public static readonly Color Text = Color.FromArgb(240, 240, 240);
    public static readonly Color Dim = Color.FromArgb(160, 160, 160);
    public static readonly Color Accent = Color.FromArgb(180, 140, 255);
    public static readonly Color Control = Color.FromArgb(55, 55, 55);
    public static readonly Color ControlHover = Color.FromArgb(68, 68, 68);
    public static readonly Color Border = Color.FromArgb(80, 80, 80);

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>Windows 11 tarzı açma/kapama anahtarı.</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;
    private bool _hover;

    public event EventHandler? CheckedChanged;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSilently(bool v) { _checked = v; Invalidate(); }

    protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); Checked = !Checked; }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter) Checked = !Checked;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);

        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using var path = Theme.Rounded(r, r.Height / 2);
        if (_checked)
        {
            using var b = new SolidBrush(_hover ? ControlPaint.Light(Theme.Accent, 0.15f) : Theme.Accent);
            g.FillPath(b, path);
        }
        else
        {
            using var b = new SolidBrush(_hover ? Theme.ControlHover : Theme.Control);
            using var p = new Pen(Theme.Dim, 1f);
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }

        float knob = r.Height * (_checked ? 0.62f : 0.5f);
        float cy = r.Y + r.Height / 2;
        float cx = _checked ? r.Right - r.Height / 2 : r.X + r.Height / 2;
        using var kb = new SolidBrush(_checked ? Color.FromArgb(20, 20, 20) : Theme.Dim);
        g.FillEllipse(kb, cx - knob / 2, cy - knob / 2, knob, knob);
    }
}

/// <summary>Düz, karanlık temalı kaydırıcı.</summary>
internal sealed class FlatSlider : Control
{
    private int _value;
    private bool _dragging;

    public event EventHandler? ValueChanged;

    public int Minimum { get; set; } = 0;
    public int Maximum { get; set; } = 100;
    public int WheelStep { get; set; } = 1;

    public FlatSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSilently(int v)
    {
        if (_dragging) return;
        _value = Math.Clamp(v, Minimum, Maximum);
        Invalidate();
    }

    private int Pad => Height / 2;
    private float Fraction => Maximum == Minimum ? 0 : (_value - Minimum) / (float)(Maximum - Minimum);

    private void SetFromX(int x)
    {
        int w = Math.Max(1, Width - 2 * Pad);
        Value = Minimum + (int)Math.Round((x - Pad) * (Maximum - Minimum) / (double)w);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _dragging = true;
        Capture = true;
        SetFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_dragging) SetFromX(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragging = false; Capture = false; }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Value += e.Delta > 0 ? WheelStep : -WheelStep;
        if (e is HandledMouseEventArgs h) h.Handled = true;
    }

    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left: case Keys.Down: Value -= 1; break;
            case Keys.Right: case Keys.Up: Value += 1; break;
            case Keys.Home: Value = Minimum; break;
            case Keys.End: Value = Maximum; break;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);

        float pad = Pad, cy = Height / 2f;
        float trackH = Math.Max(4f, Height / 7f);
        float x = pad + (Width - 2 * pad) * Fraction;

        using (var trackPen = new Pen(Color.FromArgb(90, 90, 90), trackH) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(trackPen, pad, cy, Width - pad, cy);
        if (x > pad)
            using (var fillPen = new Pen(Theme.Accent, trackH) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(fillPen, pad, cy, x, cy);

        float rOuter = Height * 0.32f, rInner = Height * (_dragging || Focused ? 0.18f : 0.14f);
        using (var outer = new SolidBrush(Color.FromArgb(69, 69, 69)))
            g.FillEllipse(outer, x - rOuter, cy - rOuter, rOuter * 2, rOuter * 2);
        using (var inner = new SolidBrush(Theme.Accent))
            g.FillEllipse(inner, x - rInner, cy - rInner, rInner * 2, rInner * 2);
    }
}

/// <summary>Düz metin düğmesi.</summary>
internal sealed class FlatButton : Control
{
    private bool _hover;
    private bool _selected;

    /// <summary>Seçili düğme vurgu rengiyle gösterilir (tasarım seçici).</summary>
    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 5);
        using var b = new SolidBrush(_selected ? Theme.Accent : _hover ? Theme.ControlHover : Theme.Control);
        using var p = new Pen(_selected ? Theme.Accent : Theme.Border);
        g.FillPath(b, path);
        g.DrawPath(p, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, _selected ? Color.FromArgb(20, 20, 20) : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
