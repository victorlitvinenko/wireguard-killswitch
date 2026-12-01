using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace WireGuardKillSwitch.Ui;

/// <summary>Панель со скруглёнными углами, заливкой и необязательной рамкой.</summary>
internal class RoundedPanel : Panel
{
    private Color fillColor = Theme.Surface;
    private Color borderColor = Color.Empty;

    public RoundedPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = fillColor;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor
    {
        get => fillColor;
        set
        {
            fillColor = value;
            BackColor = value;
            Invalidate(true);
        }
    }

    /// <summary>Цвет рамки; <see cref="Color.Empty"/> — без рамки.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor
    {
        get => borderColor;
        set
        {
            borderColor = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Radius { get; set; } = 10;

    protected float DpiScale => DeviceDpi / 96f;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.Clear(Parent?.BackColor ?? Theme.Window);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundedRect(bounds, Radius * DpiScale);
        using (var brush = new SolidBrush(fillColor))
        {
            graphics.FillPath(brush, path);
        }
        if (borderColor != Color.Empty)
        {
            using var pen = new Pen(borderColor, Math.Max(1f, DpiScale));
            graphics.DrawPath(pen, path);
        }
        graphics.SmoothingMode = SmoothingMode.Default;
    }
}
