using System.ComponentModel;

namespace WireGuardKillSwitch.Ui;

/// <summary>Значок щита в блоке состояния.</summary>
internal sealed class ShieldIcon : Control
{
    private Color color = Theme.NeutralAccent;
    private ShieldMark mark;

    public ShieldIcon()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Color
    {
        get => color;
        set
        {
            color = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ShieldMark Mark
    {
        get => mark;
        set
        {
            mark = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var lineWidth = 3f * DeviceDpi / 96f;
        var bounds = RectangleF.Inflate(ClientRectangle, -lineWidth, -lineWidth);
        Theme.DrawShield(e.Graphics, bounds, color, mark, lineWidth);
    }
}
