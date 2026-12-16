using System.Drawing.Drawing2D;

namespace ArpShaper.UI;

/// <summary>
/// Small pastel vector icons for the device grid. Each category gets a soft
/// rounded tile and a simple hand-drawn glyph, so the UI stays light and
/// readable without shipping bitmap assets.
/// </summary>
internal static class DeviceIcons
{
    public static Color TileColor(DeviceCategory category) => category switch
    {
        DeviceCategory.Phone or DeviceCategory.Tablet or DeviceCategory.Wearable
            => Color.FromArgb(242, 232, 249),
        DeviceCategory.Computer or DeviceCategory.Chromebook
            => Color.FromArgb(229, 236, 251),
        DeviceCategory.Television or DeviceCategory.Streaming
            => Color.FromArgb(253, 235, 223),
        DeviceCategory.Console
            => Color.FromArgb(226, 243, 237),
        DeviceCategory.Printer or DeviceCategory.Nas
            => Color.FromArgb(250, 242, 218),
        DeviceCategory.Router or DeviceCategory.Camera
            => Color.FromArgb(251, 229, 236),
        DeviceCategory.Speaker or DeviceCategory.SmartHome
            => Color.FromArgb(224, 240, 244),
        _ => Color.FromArgb(239, 234, 246),
    };

    public static Color InkColor(DeviceCategory category) => category switch
    {
        DeviceCategory.Phone or DeviceCategory.Tablet or DeviceCategory.Wearable => Theme.PlumInk,
        DeviceCategory.Computer or DeviceCategory.Chromebook => Theme.BlueInk,
        DeviceCategory.Television or DeviceCategory.Streaming => Theme.PeachInk,
        DeviceCategory.Console => Theme.MintInk,
        DeviceCategory.Printer or DeviceCategory.Nas => Theme.SandInk,
        DeviceCategory.Router or DeviceCategory.Camera => Theme.RoseInk,
        DeviceCategory.Speaker or DeviceCategory.SmartHome => Theme.TealInk,
        _ => Theme.Muted,
    };

    public static void Paint(Graphics graphics, Rectangle cellBounds, DeviceCategory category)
    {
        int size = Math.Min(36, Math.Min(cellBounds.Width - 6, cellBounds.Height - 10));
        if (size < 16) return;

        var tile = new Rectangle(
            cellBounds.X + (cellBounds.Width - size) / 2,
            cellBounds.Y + (cellBounds.Height - size) / 2,
            size,
            size);

        var previous = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var path = Theme.RoundRect(tile, size * 0.32f))
        using (var fill = new SolidBrush(TileColor(category)))
            graphics.FillPath(fill, path);

        float inset = size * 0.21f;
        var r = new RectangleF(tile.X + inset, tile.Y + inset, size - inset * 2, size - inset * 2);
        Color ink = InkColor(category);

        using var pen = new Pen(ink, Math.Max(1.5f, size * 0.058f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        using var brush = new SolidBrush(ink);

        switch (category)
        {
            case DeviceCategory.Phone:
                DrawPhone(graphics, pen, brush, r);
                break;
            case DeviceCategory.Tablet:
                DrawTablet(graphics, pen, brush, r);
                break;
            case DeviceCategory.Wearable:
                DrawWearable(graphics, pen, r);
                break;
            case DeviceCategory.Computer:
                DrawComputer(graphics, pen, r);
                break;
            case DeviceCategory.Chromebook:
                DrawLaptop(graphics, pen, r);
                break;
            case DeviceCategory.Television:
                DrawTelevision(graphics, pen, r);
                break;
            case DeviceCategory.Streaming:
                DrawStreaming(graphics, pen, brush, r);
                break;
            case DeviceCategory.Console:
                DrawConsole(graphics, pen, brush, r);
                break;
            case DeviceCategory.Printer:
                DrawPrinter(graphics, pen, r);
                break;
            case DeviceCategory.Camera:
                DrawCamera(graphics, pen, brush, r);
                break;
            case DeviceCategory.Speaker:
                DrawSpeaker(graphics, pen, brush, r);
                break;
            case DeviceCategory.Router:
                DrawRouter(graphics, pen, brush, r);
                break;
            case DeviceCategory.Nas:
                DrawNas(graphics, pen, brush, r);
                break;
            case DeviceCategory.SmartHome:
                DrawSmartHome(graphics, pen, r);
                break;
            default:
                DrawUnknown(graphics, brush, r);
                break;
        }

        graphics.SmoothingMode = previous;
    }

    private static void DrawPhone(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var body = Theme.RoundRect(R(r, .28f, .04f, .44f, .92f), r.Width * .12f);
        g.DrawPath(pen, body);
        g.FillEllipse(brush, R(r, .465f, .82f, .07f, .08f));
    }

    private static void DrawTablet(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var body = Theme.RoundRect(R(r, .2f, .06f, .6f, .88f), r.Width * .1f);
        g.DrawPath(pen, body);
        g.FillEllipse(brush, R(r, .465f, .815f, .07f, .07f));
    }

    private static void DrawWearable(Graphics g, Pen pen, RectangleF r)
    {
        g.DrawLine(pen, P(r, .38f, .05f), P(r, .38f, .22f));
        g.DrawLine(pen, P(r, .62f, .05f), P(r, .62f, .22f));
        g.DrawLine(pen, P(r, .38f, .78f), P(r, .38f, .95f));
        g.DrawLine(pen, P(r, .62f, .78f), P(r, .62f, .95f));
        g.DrawEllipse(pen, R(r, .24f, .2f, .52f, .6f));
        g.DrawLine(pen, P(r, .5f, .5f), P(r, .5f, .38f));
        g.DrawLine(pen, P(r, .5f, .5f), P(r, .6f, .56f));
    }

    private static void DrawComputer(Graphics g, Pen pen, RectangleF r)
    {
        using var screen = Theme.RoundRect(R(r, .06f, .1f, .88f, .58f), r.Width * .08f);
        g.DrawPath(pen, screen);
        g.DrawLine(pen, P(r, .5f, .68f), P(r, .5f, .84f));
        g.DrawLine(pen, P(r, .28f, .88f), P(r, .72f, .88f));
    }

    private static void DrawLaptop(Graphics g, Pen pen, RectangleF r)
    {
        using var screen = Theme.RoundRect(R(r, .18f, .1f, .64f, .5f), r.Width * .07f);
        g.DrawPath(pen, screen);
        g.DrawLines(pen, new[]
        {
            P(r, .24f, .68f),
            P(r, .08f, .88f),
            P(r, .92f, .88f),
            P(r, .76f, .68f),
        });
    }

    private static void DrawTelevision(Graphics g, Pen pen, RectangleF r)
    {
        using var screen = Theme.RoundRect(R(r, .04f, .14f, .92f, .56f), r.Width * .08f);
        g.DrawPath(pen, screen);
        g.DrawLine(pen, P(r, .5f, .7f), P(r, .5f, .86f));
        g.DrawLine(pen, P(r, .28f, .89f), P(r, .72f, .89f));
    }

    private static void DrawStreaming(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var box = Theme.RoundRect(R(r, .06f, .2f, .88f, .6f), r.Width * .16f);
        g.DrawPath(pen, box);
        g.FillPolygon(brush, new[]
        {
            P(r, .42f, .35f),
            P(r, .42f, .65f),
            P(r, .67f, .5f),
        });
    }

    private static void DrawConsole(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var body = Theme.RoundRect(R(r, .04f, .28f, .92f, .5f), r.Height * .26f);
        g.DrawPath(pen, body);
        g.DrawLine(pen, P(r, .2f, .45f), P(r, .2f, .61f));
        g.DrawLine(pen, P(r, .13f, .53f), P(r, .27f, .53f));
        g.FillEllipse(brush, R(r, .68f, .43f, .1f, .1f));
        g.FillEllipse(brush, R(r, .8f, .55f, .1f, .1f));
    }

    private static void DrawPrinter(Graphics g, Pen pen, RectangleF r)
    {
        g.DrawRectangle(pen, X(r, .3f), Y(r, .06f), W(r, .4f), H(r, .28f));
        using var body = Theme.RoundRect(R(r, .08f, .34f, .84f, .48f), r.Width * .1f);
        g.DrawPath(pen, body);
        g.DrawRectangle(pen, X(r, .28f), Y(r, .58f), W(r, .44f), H(r, .26f));
        g.DrawLine(pen, P(r, .66f, .42f), P(r, .78f, .42f));
    }

    private static void DrawCamera(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        g.DrawRectangle(pen, X(r, .3f), Y(r, .08f), W(r, .32f), H(r, .16f));
        using var body = Theme.RoundRect(R(r, .06f, .24f, .88f, .62f), r.Width * .14f);
        g.DrawPath(pen, body);
        g.DrawEllipse(pen, R(r, .33f, .36f, .34f, .38f));
        g.FillEllipse(brush, R(r, .44f, .48f, .12f, .14f));
    }

    private static void DrawSpeaker(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var body = Theme.RoundRect(R(r, .25f, .04f, .5f, .92f), r.Width * .18f);
        g.DrawPath(pen, body);
        g.DrawEllipse(pen, R(r, .34f, .16f, .32f, .34f));
        g.FillEllipse(brush, R(r, .43f, .68f, .14f, .16f));
    }

    private static void DrawRouter(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        g.DrawLine(pen, P(r, .28f, .54f), P(r, .2f, .16f));
        g.DrawLine(pen, P(r, .72f, .54f), P(r, .8f, .16f));
        using var body = Theme.RoundRect(R(r, .12f, .54f, .76f, .32f), r.Width * .1f);
        g.DrawPath(pen, body);
        g.DrawLine(pen, P(r, .26f, .66f), P(r, .42f, .66f));
        g.DrawLine(pen, P(r, .26f, .74f), P(r, .36f, .74f));
        g.FillEllipse(brush, R(r, .65f, .65f, .09f, .09f));
    }

    private static void DrawNas(Graphics g, Pen pen, Brush brush, RectangleF r)
    {
        using var top = Theme.RoundRect(R(r, .12f, .1f, .76f, .34f), r.Width * .09f);
        using var bottom = Theme.RoundRect(R(r, .12f, .54f, .76f, .34f), r.Width * .09f);
        g.DrawPath(pen, top);
        g.DrawPath(pen, bottom);
        g.DrawLine(pen, P(r, .26f, .27f), P(r, .48f, .27f));
        g.DrawLine(pen, P(r, .26f, .71f), P(r, .48f, .71f));
        g.FillEllipse(brush, R(r, .68f, .225f, .09f, .1f));
        g.FillEllipse(brush, R(r, .68f, .665f, .09f, .1f));
    }

    private static void DrawSmartHome(Graphics g, Pen pen, RectangleF r)
    {
        g.DrawEllipse(pen, R(r, .24f, .04f, .52f, .58f));
        g.DrawLine(pen, P(r, .39f, .58f), P(r, .41f, .76f));
        g.DrawLine(pen, P(r, .61f, .58f), P(r, .59f, .76f));
        g.DrawLine(pen, P(r, .4f, .84f), P(r, .6f, .84f));
        g.DrawLine(pen, P(r, .42f, .94f), P(r, .58f, .94f));
    }

    private static void DrawUnknown(Graphics g, Brush brush, RectangleF r)
    {
        g.FillEllipse(brush, R(r, .22f, .42f, .13f, .16f));
        g.FillEllipse(brush, R(r, .435f, .42f, .13f, .16f));
        g.FillEllipse(brush, R(r, .65f, .42f, .13f, .16f));
    }

    private static RectangleF R(RectangleF r, float x, float y, float w, float h) =>
        new(r.X + r.Width * x, r.Y + r.Height * y, r.Width * w, r.Height * h);

    private static PointF P(RectangleF r, float x, float y) =>
        new(r.X + r.Width * x, r.Y + r.Height * y);

    private static float X(RectangleF r, float x) => r.X + r.Width * x;
    private static float Y(RectangleF r, float y) => r.Y + r.Height * y;
    private static float W(RectangleF r, float w) => r.Width * w;
    private static float H(RectangleF r, float h) => r.Height * h;
}
