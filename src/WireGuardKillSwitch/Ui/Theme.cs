using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WireGuardKillSwitch.Ui;

internal enum ShieldMark
{
    None,
    Check,
    Alert,
}

/// <summary>Цвета, шрифты и общие процедуры рисования.</summary>
internal static class Theme
{
    public static readonly Color Window = Color.FromArgb(0xF7, 0xF8, 0xFB);
    public static readonly Color Surface = Color.FromArgb(0xFC, 0xFC, 0xFE);
    public static readonly Color Border = Color.FromArgb(0xDD, 0xE0, 0xE8);
    public static readonly Color Text = Color.FromArgb(0x14, 0x16, 0x1F);
    public static readonly Color Caption = Color.FromArgb(0x5A, 0x5F, 0x6E);
    public static readonly Color Muted = Color.FromArgb(0x8A, 0x8F, 0x9E);

    public static readonly Color NeutralFill = Color.FromArgb(0xEC, 0xED, 0xF2);
    public static readonly Color NeutralAccent = Color.FromArgb(0x4B, 0x50, 0x63);
    public static readonly Color SuccessFill = Color.FromArgb(0xE4, 0xF4, 0xE4);
    public static readonly Color Success = Color.FromArgb(0x15, 0x80, 0x2B);
    public static readonly Color WarningFill = Color.FromArgb(0xFD, 0xF0, 0xDF);
    public static readonly Color Warning = Color.FromArgb(0xB4, 0x53, 0x09);

    public static readonly Color Primary = Color.FromArgb(0x43, 0x40, 0xC0);
    public static readonly Color Navy = Color.FromArgb(0x1E, 0x28, 0x7A);
    public static readonly Color Disabled = Color.FromArgb(0xA9, 0xAD, 0xBC);

    public static readonly Color UpdateFill = Color.FromArgb(0xEF, 0xEC, 0xFD);
    public static readonly Color UpdateBorder = Color.FromArgb(0xD2, 0xC6, 0xF7);
    public static readonly Color UpdateIconFill = Color.FromArgb(0xDF, 0xD8, 0xFC);
    public static readonly Color UpdateButtonFill = Color.FromArgb(0xF6, 0xF4, 0xFE);

    private static readonly Lazy<Icon> LazyAppIcon = new(CreateAppIcon);
    private static readonly Lazy<EmbeddedFonts> LazyFonts = new(LoadEmbeddedFonts);

    public static Icon AppIcon => LazyAppIcon.Value;

    public static Font UiFont(float size, FontStyle style = FontStyle.Regular) =>
        LazyFonts.Value.Inter is { } family
            ? new Font(family, size, style)
            : new Font("Segoe UI", size, style);

    public static Font SemiboldFont(float size)
    {
        if (LazyFonts.Value.InterSemibold is { } semibold)
        {
            return new Font(semibold, size);
        }
        if (LazyFonts.Value.Inter is { } inter)
        {
            return new Font(inter, size, FontStyle.Bold);
        }
        return HasFont("Segoe UI Semibold")
            ? new Font("Segoe UI Semibold", size)
            : new Font("Segoe UI", size, FontStyle.Bold);
    }

    public static Font MonoFont(float size) =>
        LazyFonts.Value.JetBrainsMono is { } mono
            ? new Font(mono, size)
            : new Font(HasFont("Cascadia Mono") ? "Cascadia Mono" : "Consolas", size);

    public static Color Mix(Color color, Color other, float amount) => Color.FromArgb(
        color.A,
        (int)(color.R + (other.R - color.R) * amount),
        (int)(color.G + (other.G - color.G) * amount),
        (int)(color.B + (other.B - color.B) * amount));

    public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Рисует щит, вписанный в прямоугольник, с галочкой или восклицательным знаком внутри.</summary>
    public static void DrawShield(Graphics graphics, RectangleF bounds, Color color, ShieldMark mark, float lineWidth)
    {
        // Щит выше, чем шире: подгоняем пропорции 0.85 : 1 внутри прямоугольника.
        var height = Math.Min(bounds.Height, bounds.Width / 0.85f);
        var width = height * 0.85f;
        var r = new RectangleF(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2, width, height);
        PointF P(float x, float y) => new(r.X + r.Width * x, r.Y + r.Height * y);

        using var path = new GraphicsPath();
        path.AddLine(P(0.5f, 0.03f), P(0.95f, 0.18f));
        path.AddLine(P(0.95f, 0.18f), P(0.95f, 0.47f));
        path.AddBezier(P(0.95f, 0.47f), P(0.95f, 0.74f), P(0.76f, 0.89f), P(0.5f, 0.97f));
        path.AddBezier(P(0.5f, 0.97f), P(0.24f, 0.89f), P(0.05f, 0.74f), P(0.05f, 0.47f));
        path.AddLine(P(0.05f, 0.47f), P(0.05f, 0.18f));
        path.CloseFigure();

        var previous = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, lineWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawPath(pen, path);

        switch (mark)
        {
            case ShieldMark.Check:
                graphics.DrawLines(pen, new[] { P(0.3f, 0.5f), P(0.45f, 0.65f), P(0.72f, 0.37f) });
                break;
            case ShieldMark.Alert:
                graphics.DrawLine(pen, P(0.5f, 0.3f), P(0.5f, 0.56f));
                var dot = P(0.5f, 0.71f);
                var size = lineWidth * 1.3f;
                using (var brush = new SolidBrush(color))
                {
                    graphics.FillEllipse(brush, dot.X - size / 2, dot.Y - size / 2, size, size);
                }
                break;
        }
        graphics.SmoothingMode = previous;
    }

    /// <summary>Рисует значок загрузки (стрелка вниз над лотком), вписанный в прямоугольник.</summary>
    public static void DrawDownloadIcon(Graphics graphics, RectangleF bounds, Color color, float lineWidth)
    {
        var size = Math.Min(bounds.Width, bounds.Height);
        var r = new RectangleF(
            bounds.X + (bounds.Width - size) / 2,
            bounds.Y + (bounds.Height - size) / 2,
            size,
            size);
        PointF P(float x, float y) => new(r.X + r.Width * x, r.Y + r.Height * y);

        var previous = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, lineWidth)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };

        // Стрелка вниз.
        graphics.DrawLine(pen, P(0.50f, 0.14f), P(0.50f, 0.63f));
        graphics.DrawLines(pen, [P(0.29f, 0.44f), P(0.50f, 0.64f), P(0.71f, 0.44f)]);

        // Лоток со скруглёнными нижними углами.
        var left = r.X + r.Width * 0.16f;
        var right = r.X + r.Width * 0.84f;
        var trayTop = r.Y + r.Height * 0.66f;
        var trayBottom = r.Y + r.Height * 0.86f;
        var corner = size * 0.08f;

        using var tray = new GraphicsPath();
        tray.AddLine(left, trayTop, left, trayBottom - corner);
        tray.AddArc(left, trayBottom - corner * 2, corner * 2, corner * 2, 180, -90);
        tray.AddLine(left + corner, trayBottom, right - corner, trayBottom);
        tray.AddArc(right - corner * 2, trayBottom - corner * 2, corner * 2, corner * 2, 90, -90);
        tray.AddLine(right, trayBottom - corner, right, trayTop);
        graphics.DrawPath(pen, tray);

        graphics.SmoothingMode = previous;
    }

    private static bool HasFont(string name) =>
        FontFamily.Families.Any(family => string.Equals(family.Name, name, StringComparison.OrdinalIgnoreCase));

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, out uint pcFonts);

    private static EmbeddedFonts LoadEmbeddedFonts()
    {
        var collection = new PrivateFontCollection();
        var assembly = Assembly.GetExecutingAssembly();
        string[] resources =
        [
            "Fonts.Inter-Regular.ttf",
            "Fonts.Inter-SemiBold.ttf",
            "Fonts.Inter-Bold.ttf",
            "Fonts.JetBrainsMono-Regular.ttf",
        ];

        foreach (var name in resources)
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var data = buffer.ToArray();

            // Буфер живёт до завершения процесса вместе со статической PrivateFontCollection.
            var ptr = Marshal.AllocCoTaskMem(data.Length);
            Marshal.Copy(data, 0, ptr, data.Length);
            collection.AddMemoryFont(ptr, data.Length);
            AddFontMemResourceEx(ptr, (uint)data.Length, IntPtr.Zero, out _);
        }

        FontFamily? Find(string familyName) =>
            collection.Families.FirstOrDefault(f => string.Equals(f.Name, familyName, StringComparison.OrdinalIgnoreCase));

        return new EmbeddedFonts(collection, Find("Inter"), Find("Inter SemiBold"), Find("JetBrains Mono"));
    }

    private sealed record EmbeddedFonts(
        PrivateFontCollection Collection,
        FontFamily? Inter,
        FontFamily? InterSemibold,
        FontFamily? JetBrainsMono);

    private static Icon CreateAppIcon()
    {
        const int size = 64;
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var path = RoundedRect(new RectangleF(2, 2, size - 4, size - 4), 14);
            using var brush = new SolidBrush(Primary);
            graphics.FillPath(brush, path);
            DrawShield(graphics, new RectangleF(15, 12, size - 30, size - 24), Color.White, ShieldMark.Check, 5f);
        }
        // Значок живёт столько же, сколько программа, поэтому дескриптор не освобождается.
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
