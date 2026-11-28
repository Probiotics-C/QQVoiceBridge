using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QQVoiceBridge;

internal static class Theme
{
    /// <summary>设计单位 → 实际像素的缩放系数（96dpi 时为 1）。</summary>
    public static float Scale = 1f;

    public static int S(int v) => (int)Math.Round(v * Scale);
    public static readonly Color Bg = Color.FromArgb(18, 20, 26);
    public static readonly Color Card = Color.FromArgb(27, 30, 38);
    public static readonly Color CardAlt = Color.FromArgb(35, 39, 51);
    public static readonly Color Border = Color.FromArgb(46, 52, 68);
    public static readonly Color Text = Color.FromArgb(232, 235, 242);
    public static readonly Color Sub = Color.FromArgb(154, 163, 178);
    public static readonly Color Accent = Color.FromArgb(76, 141, 255);
    public static readonly Color AccentDark = Color.FromArgb(52, 108, 208);
    public static readonly Color Ok = Color.FromArgb(52, 199, 89);
    public static readonly Color Warn = Color.FromArgb(255, 176, 32);
    public static readonly Color Err = Color.FromArgb(255, 95, 87);

    public static Font Ui(float size = 9f, FontStyle style = FontStyle.Regular) => new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
}

internal static class Gfx
{
    public static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>带标题的圆角卡片容器。</summary>
internal sealed class Card : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title { get; set; } = "";

    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Gfx.RoundRect(rect, 8))
        using (var b = new SolidBrush(Theme.Card))
        {
            g.FillPath(b, path);
            using var pen = new Pen(Theme.Border);
            g.DrawPath(pen, path);
        }

        if (!string.IsNullOrEmpty(Title))
        {
            using var accent = new SolidBrush(Theme.Accent);
            g.FillRectangle(accent, Theme.S(12), Theme.S(12), Theme.S(3), Theme.S(14));
            using var f = Theme.Ui(9.5f, FontStyle.Bold);
            using var tb = new SolidBrush(Theme.Text);
            g.DrawString(Title, f, tb, Theme.S(21), Theme.S(11));
        }
        base.OnPaint(e);
    }
}

internal sealed class FlatButton : Button
{
    private bool _hover;
    private bool _primary;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Primary
    {
        get => _primary;
        set
        {
            _primary = value;
            BackColor = value ? Theme.Accent : Theme.CardAlt;
            ForeColor = value ? Color.White : Theme.Text;
        }
    }

    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Ui(9f);
        BackColor = Theme.CardAlt;
        ForeColor = Theme.Text;
        Cursor = Cursors.Hand;
        Height = 30;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color bg = Primary ? (_hover ? Theme.Accent : Theme.AccentDark) : (_hover ? Color.FromArgb(48, 54, 70) : Theme.CardAlt);
        if (!Enabled) bg = Color.FromArgb(38, 41, 50);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Gfx.RoundRect(rect, 6))
        using (var b = new SolidBrush(bg))
        {
            g.FillPath(b, path);
            if (!Primary)
            {
                using var pen = new Pen(Theme.Border);
                g.DrawPath(pen, path);
            }
        }
        TextRenderer.DrawText(g, Text, Font, rect, Enabled ? ForeColor : Theme.Sub,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>dBFS 电平条。</summary>
internal sealed class Meter : Control
{
    private float _level;      // 0..1 线性
    private float _peakHold;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Caption { get; set; } = "";

    public Meter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 42;
        DoubleBuffered = true;
    }

    public void SetLevel(float linear)
    {
        _level = linear < 0 ? 0 : linear > 1 ? 1 : linear;
        if (_level > _peakHold) _peakHold = _level;
        Invalidate();
    }

    public void Reset()
    {
        _level = 0;
        _peakHold = 0;
        Invalidate();
    }

    private static double ToDb(float v) => v <= 1e-6 ? -60 : Math.Max(-60, 20 * Math.Log10(v));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var f = Theme.Ui(8.5f);
        using var sub = new SolidBrush(Theme.Sub);
        g.DrawString(Caption, f, sub, 0, 0);

        int top = Theme.S(20);
        int h = Height - top - Theme.S(2);
        var barRect = new Rectangle(0, top, Width - Theme.S(52), h);
        using (var path = Gfx.RoundRect(barRect, 4))
        using (var b = new SolidBrush(Color.FromArgb(30, 33, 43)))
        {
            g.FillPath(b, path);
            var old = g.Clip;
            g.SetClip(path);
            double db = ToDb(_level);
            float frac = (float)((db + 60.0) / 60.0);
            if (frac > 0.001f)
            {
                var levelRect = new Rectangle(barRect.X, barRect.Y, (int)(barRect.Width * frac), barRect.Height);
                using var lg = new LinearGradientBrush(
                    new Rectangle(barRect.X, barRect.Y, Math.Max(1, barRect.Width), barRect.Height),
                    Theme.Ok, Theme.Err, LinearGradientMode.Horizontal);
                g.FillRectangle(lg, levelRect);
            }
            double pdb = ToDb(_peakHold);
            float pfrac = (float)((pdb + 60.0) / 60.0);
            if (pfrac > 0.001f)
            {
                using var pb = new SolidBrush(Theme.Text);
                g.FillRectangle(pb, barRect.X + (int)(barRect.Width * pfrac) - 2, barRect.Y, 2, barRect.Height);
            }
            g.Clip = old;
        }

        string txt = _level <= 1e-6 ? "—" : $"{ToDb(_level):0.0}";
        using var tf = Theme.Ui(9f, FontStyle.Bold);
        using var tb = new SolidBrush(Theme.Text);
        g.DrawString(txt, tf, tb, Width - Theme.S(44), top + 1);
    }
}

/// <summary>自绘单选按钮（深色主题下比系统控件可靠）。</summary>
internal sealed class RadioChoice : Control
{
    private bool _checked;
    private bool _hover;

    public string Group { get; set; } = "";

    /// <summary>为 true 时画成方形复选框，且单击直接切换（不做互斥）。</summary>
    public bool Square { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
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

    public event EventHandler CheckedChanged;

    public RadioChoice()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9f);
        Height = Theme.S(22);
        Cursor = Cursors.Hand;
    }

    protected override void OnClick(EventArgs e)
    {
        if (Square) Checked = !Checked;
        else SelectThis();
        base.OnClick(e);
    }

    public void SelectThis()
    {
        if (Parent != null)
        {
            foreach (Control c in Parent.Controls)
            {
                if (c is RadioChoice r && r != this && r.Group == Group) r.Checked = false;
            }
        }
        Checked = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int d = Theme.S(14);
        int cy = (Height - d) / 2;
        var circle = new Rectangle(Theme.S(2), cy, d, d);

        if (Square)
        {
            using var squarePath = Gfx.RoundRect(circle, Theme.S(3));
            using var fill = new SolidBrush(_checked ? Theme.Accent : Color.FromArgb(30, 33, 43));
            g.FillPath(fill, squarePath);
            using var pen2 = new Pen(_checked || _hover ? Theme.Accent : Theme.Sub, Theme.Scale > 1 ? 1.6f : 1.3f);
            g.DrawPath(pen2, squarePath);
            if (_checked)
            {
                using var tick = new Pen(Color.White, Theme.Scale > 1 ? 2.2f : 1.8f);
                int cx = circle.X + circle.Width / 2;
                g.DrawLines(tick, new[]
                {
                    new Point(cx - Theme.S(4), circle.Y + Theme.S(7)),
                    new Point(cx - Theme.S(1), circle.Y + Theme.S(10)),
                    new Point(cx + Theme.S(4), circle.Y + Theme.S(4))
                });
            }
        }
        else
        {
            using (var pen = new Pen(_checked || _hover ? Theme.Accent : Theme.Sub, Theme.Scale > 1 ? 1.6f : 1.3f))
                g.DrawEllipse(pen, circle);

            if (_checked)
            {
                int inset = Theme.S(4);
                var dot = new Rectangle(circle.X + inset, circle.Y + inset, circle.Width - inset * 2, circle.Height - inset * 2);
                using var b = new SolidBrush(Theme.Accent);
                g.FillEllipse(b, dot);
            }
        }

        var textRect = new Rectangle(circle.Right + Theme.S(8), 0, Math.Max(0, Width - circle.Right - Theme.S(8)), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, _checked ? Theme.Text : Color.FromArgb(205, 212, 226),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>彩色状态指示灯 + 文字。</summary>
internal sealed class StatusLight : Control
{
    private Color _color = Theme.Sub;
    private string _value = "";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Label { get; set; } = "";

    public StatusLight()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 20;
    }

    public void Set(Color c, string value)
    {
        _color = c;
        _value = value;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(_color);
        g.FillEllipse(b, 0, (Height - Theme.S(9)) / 2, Theme.S(9), Theme.S(9));
        using var f = Theme.Ui(9f);
        using var tb = new SolidBrush(Theme.Sub);
        g.DrawString(Label, f, tb, Theme.S(15), (Height - Theme.S(17)) / 2);
        int w = TextRenderer.MeasureText(Label, f).Width;
        using var vb = new SolidBrush(Theme.Text);
        g.DrawString(_value, f, vb, Theme.S(15) + w + Theme.S(6), (Height - Theme.S(17)) / 2);
    }
}
