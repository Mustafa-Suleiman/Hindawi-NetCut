using System.Drawing.Drawing2D;

namespace ArpShaper.UI;

/// <summary>
/// A soft, pastel palette shared by every custom control. The colours are
/// intentionally gentle, but the ink stays dark enough for readable contrast.
/// </summary>
internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(246, 243, 251);
    public static readonly Color Surface = Color.FromArgb(255, 253, 255);
    public static readonly Color SurfaceAlt = Color.FromArgb(241, 236, 249);
    public static readonly Color SurfaceHover = Color.FromArgb(233, 226, 245);
    public static readonly Color Border = Color.FromArgb(221, 212, 234);
    public static readonly Color GridLine = Color.FromArgb(238, 232, 246);

    public static readonly Color Text = Color.FromArgb(62, 53, 82);
    public static readonly Color Muted = Color.FromArgb(126, 116, 148);
    public static readonly Color Accent = Color.FromArgb(154, 134, 232);
    public static readonly Color AccentHover = Color.FromArgb(177, 160, 243);
    public static readonly Color AccentSoft = Color.FromArgb(236, 231, 251);
    public static readonly Color AccentInk = Color.FromArgb(45, 36, 66);
    public static readonly Color Green = Color.FromArgb(63, 157, 128);
    public static readonly Color GreenSoft = Color.FromArgb(224, 244, 235);
    public static readonly Color Red = Color.FromArgb(210, 100, 116);
    public static readonly Color RedSoft = Color.FromArgb(250, 226, 231);
    public static readonly Color Amber = Color.FromArgb(191, 137, 52);
    public static readonly Color AmberSoft = Color.FromArgb(250, 239, 216);

    // Soft inks used for device-type labels in the grid.
    public static readonly Color BlueInk = Color.FromArgb(91, 116, 178);
    public static readonly Color RoseInk = Color.FromArgb(174, 100, 136);
    public static readonly Color PeachInk = Color.FromArgb(181, 112, 80);
    public static readonly Color MintInk = Color.FromArgb(64, 141, 119);
    public static readonly Color TealInk = Color.FromArgb(76, 125, 152);
    public static readonly Color PlumInk = Color.FromArgb(125, 95, 166);
    public static readonly Color SandInk = Color.FromArgb(157, 124, 61);

    public static readonly Font Body = new("Segoe UI", 11f);
    public static readonly Font Small = new("Segoe UI", 9.75f);
    public static readonly Font SmallBold = new("Segoe UI Semibold", 9.5f);
    public static readonly Font Section = new("Segoe UI Semibold", 9.75f);
    public static readonly Font Title = new("Segoe UI Semibold", 13f);
    public static readonly Font Header = new("Segoe UI Semibold", 24f);
    public static readonly Font Total = new("Segoe UI Semibold", 32f);
    public static readonly Font Value = new("Segoe UI Semibold", 13.5f);
    public static readonly Font Mono = new("Consolas", 10f);
    public static readonly Font MonoSmall = new("Consolas", 9.5f);

    public static GraphicsPath RoundRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float d = radius * 2f;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static GraphicsPath RoundRect(Rectangle bounds, int radius) =>
        RoundRect((RectangleF)bounds, radius);
}
