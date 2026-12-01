namespace WireGuardKillSwitch.Ui;

/// <summary>
/// Строка сведений: подпись слева, вертикальный разделитель, значение и необязательный
/// элемент справа (например, «● Активен»).
/// </summary>
internal sealed class InfoRow : RoundedPanel
{
    private const int CaptionLeft = 16;
    private const int SeparatorLeft = 104;
    private const int ValueLeft = 122;
    private const int RightPadding = 14;

    private readonly string caption;
    private readonly TableLayoutPanel layout;

    public InfoRow(string caption)
    {
        this.caption = caption;
        FillColor = Theme.Surface;
        BorderColor = Theme.Border;
        Radius = 8;

        layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = Theme.Surface,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        UpdateMetrics();
    }

    public void SetContent(Control value, Control? trailing = null)
    {
        // Привязка только к левому и правому краю центрирует элемент по вертикали в ячейке.
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        value.Margin = Padding.Empty;
        layout.Controls.Add(value, 0, 0);
        if (trailing is not null)
        {
            trailing.Anchor = AnchorStyles.Right;
            trailing.Margin = new Padding(8, 0, 0, 0);
            layout.Controls.Add(trailing, 1, 0);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateMetrics();
    }

    // Автомасштабирование формы масштабирует и отступы; пересчитываем их от DPI, чтобы не умножать дважды.
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        UpdateMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateMetrics();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var scale = DpiScale;

        var captionBounds = new Rectangle((int)(CaptionLeft * scale), 0,
            (int)((SeparatorLeft - CaptionLeft - 4) * scale), Height);
        TextRenderer.DrawText(e.Graphics, caption, Font, captionBounds, Theme.Caption,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        var x = (int)(SeparatorLeft * scale);
        var inset = (int)(12 * scale);
        using var pen = new Pen(Theme.Border, Math.Max(1f, scale));
        e.Graphics.DrawLine(pen, x, inset, x, Height - inset);
    }

    private void UpdateMetrics()
    {
        var scale = DpiScale;
        var vertical = (int)Math.Ceiling(2 * scale) + 1;
        Padding = new Padding((int)(ValueLeft * scale), vertical, (int)(RightPadding * scale), vertical);
        Invalidate();
    }
}
