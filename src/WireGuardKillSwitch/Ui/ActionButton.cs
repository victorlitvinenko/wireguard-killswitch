using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace WireGuardKillSwitch.Ui;

/// <summary>Большая кнопка: залитая (основное действие) или с рамкой (выключение защиты).</summary>
internal sealed class ActionButton : Control, IButtonControl
{
    private bool filled = true;
    private Color? accentColor;
    private Color? surfaceColor;
    private int cornerRadius = 8;
    private bool hovered;
    private bool pressed;

    public ActionButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Filled
    {
        get => filled;
        set
        {
            if (filled == value) return;
            filled = value;
            Invalidate();
        }
    }

    /// <summary>Пользовательский акцентный цвет кнопки; null — стандартный цвет темы.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? AccentColor
    {
        get => accentColor;
        set
        {
            if (accentColor == value) return;
            accentColor = value;
            Invalidate();
        }
    }

    /// <summary>Фон кнопки в режиме с рамкой; null — <see cref="Theme.Surface"/>.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? SurfaceColor
    {
        get => surfaceColor;
        set
        {
            if (surfaceColor == value) return;
            surfaceColor = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius
    {
        get => cornerRadius;
        set
        {
            if (cornerRadius == value) return;
            cornerRadius = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult { get; set; }

    public void NotifyDefault(bool value)
    {
    }

    public void PerformClick()
    {
        if (CanSelect && Enabled)
        {
            OnClick(EventArgs.Empty);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Фон целиком рисуется в OnPaint внутри двойного буфера.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var scale = DeviceDpi / 96f;
        graphics.Clear(Parent?.BackColor ?? Theme.Window);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var accent = accentColor ?? (filled ? Theme.Primary : Theme.Navy);
        if (!Enabled) accent = Theme.Disabled;
        else if (pressed) accent = Theme.Mix(accent, Color.Black, 0.2f);
        else if (hovered) accent = Theme.Mix(accent, Color.Black, 0.1f);

        var borderWidth = 1.5f * scale;
        var bounds = new RectangleF(borderWidth / 2, borderWidth / 2, Width - borderWidth - 1, Height - borderWidth - 1);
        using var path = Theme.RoundedRect(bounds, cornerRadius * scale);

        var surface = surfaceColor ?? Theme.Surface;
        Color textColor;
        if (filled)
        {
            using var brush = new SolidBrush(accent);
            graphics.FillPath(brush, path);
            textColor = Color.White;
        }
        else
        {
            var background = Enabled && (hovered || pressed) ? Theme.Mix(surface, accent, 0.08f) : surface;
            using var brush = new SolidBrush(background);
            graphics.FillPath(brush, path);
            using var pen = new Pen(accent, borderWidth);
            graphics.DrawPath(pen, path);
            textColor = accent;
        }

        TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        if (Focused && ShowFocusCues)
        {
            var inset = (int)(5 * scale);
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -inset, -inset),
                textColor, filled ? accent : surface);
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            Focus();
            pressed = true;
            Invalidate();
        }
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        if (pressed)
        {
            pressed = false;
            Invalidate();
        }
        base.OnMouseUp(mevent);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            pressed = true;
            Invalidate();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter && pressed)
        {
            pressed = false;
            Invalidate();
            PerformClick();
            e.Handled = true;
        }
        base.OnKeyUp(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        pressed = false;
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        if (!Enabled)
        {
            hovered = false;
            pressed = false;
        }
        Invalidate();
        base.OnEnabledChanged(e);
    }
}
