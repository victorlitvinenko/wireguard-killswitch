using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace WireGuardKillSwitch.Ui;

/// <summary>Баннер с уведомлением о доступной новой версии и кнопкой перехода на страницу релизов.</summary>
internal sealed class UpdateBanner : RoundedPanel
{
    private const int PaddingHorizontal = 12;
    private const int IconBoxSize = 38;
    private const int IconBoxRadius = 8;
    private const int IconGlyphSize = 19;
    private const int TextLeftGap = 12;
    private const int TextRightGap = 10;
    private const int TextLineGap = 2;
    private const int ButtonHeight = 34;
    private const int ButtonMinWidth = 96;
    private const int ButtonHorizontalPadding = 30;

    private readonly ActionButton downloadButton;
    private readonly Font titleFont;
    private readonly Font subtitleFont;
    private readonly Font buttonFont;

    private string version = string.Empty;

    public UpdateBanner()
    {
        FillColor = Theme.UpdateFill;
        BorderColor = Theme.UpdateBorder;
        Radius = 10;

        titleFont = Theme.UiFont(10.5f, FontStyle.Bold);
        subtitleFont = Theme.UiFont(9.5f);
        buttonFont = Theme.SemiboldFont(10f);

        downloadButton = new ActionButton
        {
            Filled = false,
            AccentColor = Theme.Primary,
            SurfaceColor = Theme.UpdateButtonFill,
            CornerRadius = 7,
            Font = buttonFont,
            Text = "Скачать",
        };
        downloadButton.Click += (_, e) => DownloadClick?.Invoke(this, e);
        Controls.Add(downloadButton);
        LayoutButton();
    }

    public event EventHandler? DownloadClick;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Version
    {
        get => version;
        set
        {
            if (version == value) return;
            version = value;
            Invalidate();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayoutButton();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        LayoutButton();
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        LayoutButton();
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        LayoutButton();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutButton();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var graphics = e.Graphics;
        var scale = DpiScale;

        // Квадратная подложка под значком загрузки.
        var padX = PaddingHorizontal * scale;
        var boxSize = IconBoxSize * scale;
        var boxBounds = new RectangleF(padX, (Height - boxSize) / 2f, boxSize, boxSize);

        var previous = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var iconBoxPath = Theme.RoundedRect(boxBounds, IconBoxRadius * scale))
        using (var iconBoxBrush = new SolidBrush(Theme.UpdateIconFill))
        {
            graphics.FillPath(iconBoxBrush, iconBoxPath);
        }
        graphics.SmoothingMode = previous;

        var glyphSize = IconGlyphSize * scale;
        var glyphBounds = new RectangleF(
            boxBounds.X + (boxBounds.Width - glyphSize) / 2f,
            boxBounds.Y + (boxBounds.Height - glyphSize) / 2f,
            glyphSize,
            glyphSize);
        Theme.DrawDownloadIcon(graphics, glyphBounds, Theme.Primary, 1.85f * scale);

        // Заголовок и подпись с номером версии.
        var textLeft = (int)Math.Round(boxBounds.Right + TextLeftGap * scale);
        var textRight = downloadButton.Left - (int)Math.Round(TextRightGap * scale);
        var textWidth = Math.Max(0, textRight - textLeft);
        if (textWidth <= 0) return;

        const string title = "Доступно обновление";
        var subtitle = string.IsNullOrEmpty(version) ? string.Empty : $"Версия {version}";

        const TextFormatFlags measureFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        const TextFormatFlags drawFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        var unlimited = new Size(int.MaxValue, int.MaxValue);
        var titleHeight = TextRenderer.MeasureText(graphics, title, titleFont, unlimited, measureFlags).Height;
        var subtitleHeight = string.IsNullOrEmpty(subtitle)
            ? 0
            : TextRenderer.MeasureText(graphics, subtitle, subtitleFont, unlimited, measureFlags).Height;
        var gap = subtitleHeight > 0 ? (int)Math.Round(TextLineGap * scale) : 0;
        var totalHeight = titleHeight + gap + subtitleHeight;
        var top = (Height - totalHeight) / 2;

        TextRenderer.DrawText(graphics, title, titleFont,
            new Rectangle(textLeft, top, textWidth, titleHeight), Theme.Text, drawFlags);

        if (subtitleHeight > 0)
        {
            TextRenderer.DrawText(graphics, subtitle, subtitleFont,
                new Rectangle(textLeft, top + titleHeight + gap, textWidth, subtitleHeight), Theme.Caption, drawFlags);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            titleFont.Dispose();
            subtitleFont.Dispose();
            buttonFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private void LayoutButton()
    {
        var scale = DpiScale;
        var buttonHeight = (int)Math.Round(ButtonHeight * scale);
        var textWidth = MeasureButtonTextWidth();
        var buttonWidth = Math.Max(
            (int)Math.Round(ButtonMinWidth * scale),
            textWidth + (int)Math.Round(ButtonHorizontalPadding * scale));
        var rightPadding = (int)Math.Round(PaddingHorizontal * scale);
        var target = new Rectangle(
            Math.Max(0, Width - rightPadding - buttonWidth),
            Math.Max(0, (Height - buttonHeight) / 2),
            buttonWidth,
            buttonHeight);

        if (downloadButton.Bounds != target)
        {
            downloadButton.Bounds = target;
            Invalidate();
        }
    }

    private int MeasureButtonTextWidth()
    {
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        var unlimited = new Size(int.MaxValue, int.MaxValue);
        if (IsHandleCreated)
        {
            using var graphics = CreateGraphics();
            return TextRenderer.MeasureText(graphics, downloadButton.Text, downloadButton.Font, unlimited, flags).Width;
        }
        return TextRenderer.MeasureText(downloadButton.Text, downloadButton.Font, unlimited, flags).Width;
    }
}
