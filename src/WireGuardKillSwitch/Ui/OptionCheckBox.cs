using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace WireGuardKillSwitch.Ui;

/// <summary>Флажок настройки с заголовком и поясняющей подписью.</summary>
internal sealed class OptionCheckBox : Control
{
    private const int BoxSize = 18;
    private const int TextGap = 10;
    private const int LineGap = 2;
    private const int VerticalPadding = 2;

    private readonly Font descriptionFont;
    private bool isChecked;
    private string description = string.Empty;
    private bool hovered;
    private bool pressed;

    public OptionCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        descriptionFont = Theme.UiFont(8.8f);
    }

    public event EventHandler? CheckedChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => isChecked;
        set
        {
            if (isChecked == value) return;
            isChecked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Description
    {
        get => description;
        set
        {
            if (description == value) return;
            description = value;
            UpdateHeight();
            Invalidate();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateHeight();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateHeight();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        UpdateHeight();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateHeight();
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        UpdateHeight();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateHeight();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Фон целиком рисуется в OnPaint внутри двойного буфера.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var scale = DeviceDpi / 96f;
        var parentBackground = Parent?.BackColor ?? Theme.Window;
        graphics.Clear(parentBackground);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var boxSize = BoxSize * scale;
        var padY = (int)Math.Round(VerticalPadding * scale);
        var textLeft = (int)Math.Round((BoxSize + TextGap + 1) * scale);
        var textWidth = Math.Max(1, Width - textLeft - (int)Math.Round(2 * scale));

        const TextFormatFlags textFlags = TextFormatFlags.Left | TextFormatFlags.Top |
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;

        var titleSize = MeasureBlock(graphics, Text, Font, textWidth);
        var boxTop = padY + Math.Max(0f, (titleSize.Height - boxSize) / 2f);
        var borderWidth = 1.5f * scale;
        var boxBounds = new RectangleF(
            Math.Max(1f, borderWidth / 2f),
            boxTop + borderWidth / 2f,
            boxSize - borderWidth,
            boxSize - borderWidth);

        using (var path = Theme.RoundedRect(boxBounds, 4.5f * scale))
        {
            if (isChecked)
            {
                var fill = Enabled ? Theme.Primary : Theme.Disabled;
                if (Enabled && pressed) fill = Theme.Mix(fill, Color.Black, 0.2f);
                else if (Enabled && hovered) fill = Theme.Mix(fill, Color.Black, 0.1f);

                using var brush = new SolidBrush(fill);
                graphics.FillPath(brush, path);

                PointF P(float x, float y) => new(
                    boxBounds.X + boxBounds.Width * x,
                    boxBounds.Y + boxBounds.Height * y);

                using var pen = new Pen(Color.White, 2.1f * scale)
                {
                    LineJoin = LineJoin.Round,
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                graphics.DrawLines(pen, [P(0.22f, 0.52f), P(0.42f, 0.72f), P(0.78f, 0.30f)]);
            }
            else
            {
                var fill = Enabled
                    ? (pressed ? Theme.NeutralFill : Theme.Surface)
                    : Theme.NeutralFill;
                var border = Enabled
                    ? (hovered || pressed ? Theme.Primary : Theme.Border)
                    : Theme.Border;

                using var brush = new SolidBrush(fill);
                graphics.FillPath(brush, path);
                using var pen = new Pen(border, borderWidth);
                graphics.DrawPath(pen, path);
            }
        }

        graphics.SmoothingMode = SmoothingMode.Default;

        var titleColor = Enabled ? Theme.Text : Theme.Caption;
        var titleRect = new Rectangle(textLeft, padY, textWidth, titleSize.Height);
        TextRenderer.DrawText(graphics, Text, Font, titleRect, titleColor, textFlags);

        if (!string.IsNullOrEmpty(description))
        {
            var descTop = padY + titleSize.Height + (int)Math.Round(LineGap * scale);
            var descSize = MeasureBlock(graphics, description, descriptionFont, textWidth);
            var descRect = new Rectangle(textLeft, descTop, textWidth, descSize.Height);
            var descColor = Enabled ? Theme.Caption : Theme.Muted;
            TextRenderer.DrawText(graphics, description, descriptionFont, descRect, descColor, textFlags);
        }

        if (Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(titleRect, 2, 1), titleColor, parentBackground);
        }
    }

    protected override void OnClick(EventArgs e)
    {
        if (Enabled)
        {
            Checked = !Checked;
        }
        base.OnClick(e);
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
        if (mevent.Button == MouseButtons.Left && Enabled)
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
        if (e.KeyCode == Keys.Space && Enabled)
        {
            pressed = true;
            Invalidate();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && pressed)
        {
            pressed = false;
            Invalidate();
            if (Enabled) Checked = !Checked;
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            descriptionFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private void UpdateHeight()
    {
        var scale = DeviceDpi / 96f;
        var boxSize = (int)Math.Ceiling(BoxSize * scale);
        var padY = (int)Math.Round(VerticalPadding * scale);
        var textLeft = (int)Math.Round((BoxSize + TextGap + 1) * scale);
        var textWidth = Math.Max(1, Width - textLeft - (int)Math.Round(2 * scale));

        Size titleSize;
        Size descSize;
        if (IsHandleCreated)
        {
            using var graphics = CreateGraphics();
            titleSize = MeasureBlock(graphics, Text, Font, textWidth);
            descSize = string.IsNullOrEmpty(description)
                ? Size.Empty
                : MeasureBlock(graphics, description, descriptionFont, textWidth);
        }
        else
        {
            titleSize = MeasureBlock(null, Text, Font, textWidth);
            descSize = string.IsNullOrEmpty(description)
                ? Size.Empty
                : MeasureBlock(null, description, descriptionFont, textWidth);
        }

        var contentHeight = Math.Max(boxSize, titleSize.Height);
        if (descSize.Height > 0)
        {
            contentHeight = titleSize.Height + (int)Math.Round(LineGap * scale) + descSize.Height;
            contentHeight = Math.Max(boxSize, contentHeight);
        }

        var targetHeight = padY * 2 + contentHeight;
        if (Height != targetHeight)
        {
            Height = targetHeight;
        }
    }

    private static Size MeasureBlock(Graphics? graphics, string text, Font font, int maxWidth)
    {
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top |
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        var proposed = new Size(maxWidth, int.MaxValue);
        var sample = string.IsNullOrEmpty(text) ? "A" : text;
        return graphics is not null
            ? TextRenderer.MeasureText(graphics, sample, font, proposed, flags)
            : TextRenderer.MeasureText(sample, font, proposed, flags);
    }
}
