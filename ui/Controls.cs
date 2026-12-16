using System.Drawing.Drawing2D;
using System.Globalization;
using ArpShaper;

namespace ArpShaper.UI;

/// <summary>Rounded dark panel used for every card in the window.</summary>
internal class Card : Panel
{
    public int Radius { get; set; } = 14;
    public Color FillColor { get; set; } = Theme.Surface;
    public Color StrokeColor { get; set; } = Theme.Border;

    public Card()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Background;
        Padding = new Padding(18);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (Width < 3 || Height < 3) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);

        using var path = Theme.RoundRect(bounds, Radius);
        using var fill = new SolidBrush(FillColor);
        e.Graphics.FillPath(fill, path);

        using var stroke = new Pen(StrokeColor);
        e.Graphics.DrawPath(stroke, path);
    }
}

/// <summary>Flat rounded button with hover/pressed states.</summary>
internal sealed class PillButton : Button
{
    private bool _hover;
    private bool _pressed;

    public Color FillColor
    {
        get => _fill;
        set { _fill = value; Invalidate(); }
    }

    public Color HoverColor
    {
        get => _hoverColor;
        set { _hoverColor = value; Invalidate(); }
    }

    public Color TextColor
    {
        get => _textColor;
        set { _textColor = value; Invalidate(); }
    }

    public Color ParentBackground
    {
        get => _parentBackground;
        set { _parentBackground = value; Invalidate(); }
    }

    private Color _fill = Theme.Accent;
    private Color _hoverColor = Theme.AccentHover;
    private Color _textColor = Theme.AccentInk;
    private Color _parentBackground = Theme.Surface;

    public PillButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);

        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Font = Theme.Body;
        Height = 34;
        TabStop = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(ParentBackground);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.RoundRect(bounds, Math.Min(10, Height / 2));

        Color fill = !Enabled
            ? Theme.SurfaceAlt
            : _pressed
                ? ControlPaint.Dark(FillColor, 0.08f)
                : _hover
                    ? HoverColor
                    : FillColor;

        using (var brush = new SolidBrush(fill))
            e.Graphics.FillPath(brush, path);

        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Color.FromArgb(110, TextColor));
            var inner = Rectangle.Inflate(bounds, -3, -3);
            using var focusPath = Theme.RoundRect(inner, Math.Max(4, Math.Min(10, Height / 2) - 3));
            e.Graphics.DrawPath(focus, focusPath);
        }

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            bounds,
            Enabled ? TextColor : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _pressed = true;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }
}

/// <summary>Small rounded status pill (IDLE / SHAPING / IDENTIFYING / ADMIN REQUIRED).</summary>
internal sealed class Badge : Control
{
    private string _label = "";

    public Color FillColor { get; private set; } = Theme.SurfaceAlt;
    public Color TextColor { get; private set; } = Theme.Muted;
    public Color ParentBackground { get; set; } = Theme.Background;

    public Badge()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);

        Font = Theme.Section;
        Height = 24;
        Width = 70;
    }

    public void SetState(string label, Color fill, Color foreground)
    {
        _label = label;
        FillColor = fill;
        TextColor = foreground;
        Width = Math.Max(54, TextRenderer.MeasureText(
            _label,
            Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 22);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(ParentBackground);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.RoundRect(bounds, Height / 2f);
        using var fill = new SolidBrush(FillColor);
        e.Graphics.FillPath(fill, path);

        TextRenderer.DrawText(
            e.Graphics,
            _label,
            Font,
            bounds,
            TextColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// <summary>Live throughput graph, up to 90 one-second samples.</summary>
internal sealed class Sparkline : Control
{
    private const int MaxPoints = 90;
    private readonly List<double> _values = new();

    public Color LineColor { get; set; } = Theme.Accent;

    public Sparkline()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    public void Push(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) value = 0;
        _values.Add(value);
        while (_values.Count > MaxPoints) _values.RemoveAt(0);
        Invalidate();
    }

    public void Clear()
    {
        _values.Clear();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (Width < 10 || Height < 10) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var grid = new Pen(Theme.GridLine))
        {
            for (int i = 1; i <= 3; i++)
            {
                int y = Height * i / 4;
                e.Graphics.DrawLine(grid, 0, y, Width, y);
            }
        }

        if (_values.Count < 2) return;

        double max = Math.Max(1.0, _values.Max() * 1.2);
        var points = new PointF[_values.Count];
        for (int i = 0; i < _values.Count; i++)
        {
            float x = Width * i / (float)(_values.Count - 1);
            float y = Height - 3 - (float)(_values[i] / max) * (Height - 8);
            points[i] = new PointF(x, y);
        }

        using var area = new GraphicsPath();
        area.AddLines(points);
        area.AddLine(Width, Height, 0, Height);
        area.CloseFigure();

        using (var gradient = new LinearGradientBrush(
                   new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                   Color.FromArgb(95, LineColor),
                   Color.FromArgb(4, LineColor),
                   LinearGradientMode.Vertical))
        {
            e.Graphics.FillPath(gradient, area);
        }

        using var line = new GraphicsPath();
        line.AddLines(points);
        using var pen = new Pen(LineColor, 2f) { LineJoin = LineJoin.Round };
        e.Graphics.DrawPath(pen, line);
    }
}

/// <summary>
/// Compact ranked list for game-region latency. Bars show relative distance
/// from this PC, while the text keeps the actual best-of-five milliseconds.
/// </summary>
internal sealed class PingBoard : Control
{
    private readonly Dictionary<string, GamePingResult> _results = new();
    private GamePreset? _preset;
    private string _message = "Run a test to rank game regions.";

    public PingBoard()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);

        BackColor = Theme.Surface;
        Font = Theme.Small;
    }

    public void SetMessage(string message)
    {
        _preset = null;
        _results.Clear();
        _message = message;
        Invalidate();
    }

    public void BeginTest(GamePreset preset)
    {
        _preset = preset;
        _results.Clear();
        _message = "";
        Invalidate();
    }

    public void Apply(GamePingResult result)
    {
        _results[result.Region.Id] = result;
        Invalidate();
    }

    public void SetResults(GamePreset preset, IReadOnlyList<GamePingResult> results)
    {
        _preset = preset;
        _results.Clear();
        foreach (GamePingResult result in results)
            _results[result.Region.Id] = result;
        _message = "";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (_preset is null)
        {
            TextRenderer.DrawText(
                e.Graphics,
                _message,
                Font,
                ClientRectangle,
                Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            return;
        }

        int count = _preset.Regions.Count;
        if (count == 0 || Height < 10) return;

        double best = _results.Values
            .Where(r => r.MinMs is not null)
            .Select(r => r.MinMs!.Value)
            .DefaultIfEmpty(0)
            .Min();
        double worst = _results.Values
            .Where(r => r.MinMs is not null)
            .Select(r => r.MinMs!.Value)
            .DefaultIfEmpty(0)
            .Max();
        double scale = Math.Max(60, worst);

        float rowHeight = Height / (float)count;
        for (int i = 0; i < count; i++)
        {
            GameRegion region = _preset.Regions[i];
            float top = i * rowHeight;
            bool isBest = _results.TryGetValue(region.Id, out GamePingResult? result) &&
                          result.MinMs is double value &&
                          Math.Abs(value - best) < 0.01;

            if ((i & 1) == 1)
            {
                using var stripe = new SolidBrush(Color.FromArgb(250, 247, 255));
                e.Graphics.FillRectangle(stripe, 0, top, Width, rowHeight);
            }

            if (isBest)
            {
                using var dot = new SolidBrush(Theme.Accent);
                e.Graphics.FillEllipse(dot, 2f, top + rowHeight / 2f - 2.5f, 5f, 5f);
            }

            float labelWidth = Math.Max(58f, Width * 0.34f);
            var labelBounds = new Rectangle(
                11,
                (int)top,
                Math.Max(24, (int)labelWidth - 14),
                (int)Math.Ceiling(rowHeight));

            TextRenderer.DrawText(
                e.Graphics,
                region.Label,
                isBest ? Theme.SmallBold : Theme.Small,
                labelBounds,
                isBest ? Theme.Text : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine);

            var valueBounds = new Rectangle(
                Width - 68,
                (int)top,
                64,
                (int)Math.Ceiling(rowHeight));

            if (_results.TryGetValue(region.Id, out GamePingResult? measured))
            {
                if (measured.MinMs is not double milliseconds)
                {
                    TextRenderer.DrawText(
                        e.Graphics,
                        "no reply",
                        Theme.Small,
                        valueBounds,
                        Theme.Red,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.SingleLine);
                    continue;
                }

                Color ink = QualityColor(measured.Quality);
                TextRenderer.DrawText(
                    e.Graphics,
                    $"{milliseconds:0} ms",
                    isBest ? Theme.SmallBold : Theme.Small,
                    valueBounds,
                    ink,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine);

                float barLeft = labelWidth + 4;
                float barRight = Width - 76;
                float barWidth = Math.Max(8, barRight - barLeft);
                var track = new RectangleF(barLeft, top + rowHeight / 2f - 2.5f, barWidth, 5f);
                using (var path = Theme.RoundRect(track, 2.5f))
                using (var trackBrush = new SolidBrush(Theme.GridLine))
                    e.Graphics.FillPath(trackBrush, path);

                float filled = (float)Math.Clamp(milliseconds / scale, 0.06, 1.0);
                var fill = new RectangleF(track.X, track.Y, Math.Max(4, track.Width * filled), track.Height);
                using (var path = Theme.RoundRect(fill, 2.5f))
                using (var fillBrush = new SolidBrush(ink))
                    e.Graphics.FillPath(fillBrush, path);
            }
            else
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    "testing ...",
                    Theme.Small,
                    valueBounds,
                    Theme.Border,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine);
            }
        }
    }

    private static Color QualityColor(string quality) => quality switch
    {
        "Excellent" => Theme.MintInk,
        "Good" => Theme.TealInk,
        "Fair" => Theme.SandInk,
        "Poor" => Theme.Red,
        _ => Theme.Muted,
    };
}

/// <summary>Owner-drawn dark dropdown; the native ComboBox chrome is always light.</summary>
internal sealed class DarkComboBox : Control
{
    private readonly List<object> _items = new();
    private int _selectedIndex = -1;
    private bool _hover;
    private bool _open;

    public event EventHandler? SelectedIndexChanged;

    public DarkComboBox()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable, true);

        BackColor = Theme.Surface;
        Font = Theme.Body;
        Height = 32;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public int Count => _items.Count;

    public object? SelectedItem =>
        _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = _items.Count == 0 ? -1 : Math.Clamp(value, -1, _items.Count - 1);
            if (clamped == _selectedIndex) return;
            _selectedIndex = clamped;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ClearItems()
    {
        _items.Clear();
        _selectedIndex = -1;
        Invalidate();
    }

    public void AddItem(object item)
    {
        _items.Add(item);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.RoundRect(bounds, 8);

        Color fill = !Enabled
            ? Theme.Surface
            : _open || _hover
                ? Theme.SurfaceHover
                : Theme.SurfaceAlt;

        using (var brush = new SolidBrush(fill))
            e.Graphics.FillPath(brush, path);

        using (var pen = new Pen(_open || Focused ? Theme.Accent : Theme.Border))
            e.Graphics.DrawPath(pen, path);

        var textBounds = new Rectangle(10, 0, Width - 36, Height);
        TextRenderer.DrawText(
            e.Graphics,
            SelectedItem?.ToString() ?? "",
            Font,
            textBounds,
            Enabled ? Theme.Text : Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        float cx = Width - 17;
        float cy = Height / 2f;
        using var chevron = new Pen(Enabled ? Theme.Muted : Theme.Border, 1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        e.Graphics.DrawLines(chevron, new[]
        {
            new PointF(cx - 4, cy - 2),
            new PointF(cx, cy + 2),
            new PointF(cx + 4, cy - 2),
        });
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
            ShowMenu();
        base.OnMouseDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter or Keys.Down)
        {
            e.Handled = true;
            ShowMenu();
        }
        else if (e.KeyCode == Keys.Up && _items.Count > 0)
        {
            e.Handled = true;
            SelectedIndex = Math.Max(0, _selectedIndex - 1);
        }

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    private void ShowMenu()
    {
        if (!Enabled || _items.Count == 0) return;

        int width = Math.Max(Width, 220);
        var menu = new ContextMenuStrip
        {
            BackColor = Theme.SurfaceAlt,
            ForeColor = Theme.Text,
            ShowImageMargin = false,
            Font = Theme.Body,
            Padding = new Padding(3),
            Renderer = new DarkMenuRenderer(),
            MinimumSize = new Size(width, 0),
            DropShadowEnabled = true,
        };

        menu.Closed += (_, _) =>
        {
            _open = false;
            Invalidate();
        };

        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(_items[i]?.ToString() ?? "")
            {
                AutoSize = false,
                Height = 30,
                Width = width - 8,
                Padding = new Padding(8, 0, 8, 0),
            };
            item.Click += (_, _) => SelectedIndex = index;
            menu.Items.Add(item);
        }

        _open = true;
        Invalidate();
        menu.Show(this, new Point(0, Height + 4));
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) => RoundedEdges = false;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Theme.SurfaceAlt);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Theme.Border);
            var bounds = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            e.Graphics.DrawRectangle(pen, bounds);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted;
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.SurfaceAlt;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.SurfaceHover;
        public override Color MenuItemSelected => Theme.SurfaceHover;
        public override Color MenuItemSelectedGradientBegin => Theme.SurfaceHover;
        public override Color MenuItemSelectedGradientEnd => Theme.SurfaceHover;
        public override Color ImageMarginGradientBegin => Theme.SurfaceAlt;
        public override Color ImageMarginGradientMiddle => Theme.SurfaceAlt;
        public override Color ImageMarginGradientEnd => Theme.SurfaceAlt;
    }
}

/// <summary>Dark numeric input with custom spin arrows and no native control chrome.</summary>
internal sealed class RateBox : Control
{
    private readonly TextBox _edit = new();
    private decimal _value;
    private decimal _minimum = 0.1m;
    private decimal _maximum = 100_000m;
    private decimal _increment = 0.5m;
    private int _decimals = 1;
    private int _hotZone;

    public RateBox()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable, true);

        BackColor = Theme.Surface;
        Height = 32;

        _edit.BorderStyle = BorderStyle.None;
        _edit.BackColor = Theme.SurfaceAlt;
        _edit.ForeColor = Theme.Text;
        _edit.Font = Theme.Value;
        _edit.TextAlign = HorizontalAlignment.Right;
        _edit.KeyDown += OnEditKeyDown;
        _edit.LostFocus += (_, _) => Commit();
        _edit.MouseWheel += (_, e) => Bump(e.Delta > 0 ? 1 : -1);
        _edit.GotFocus += (_, _) => Invalidate();
        Controls.Add(_edit);

        Value = 1m;
    }

    public decimal Value
    {
        get => _value;
        set
        {
            _value = Clamp(value);
            _edit.Text = Format(_value);
            Invalidate();
        }
    }

    public decimal Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            Value = _value;
        }
    }

    public decimal Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value;
            Value = _value;
        }
    }

    public decimal Increment
    {
        get => _increment;
        set => _increment = value <= 0 ? 0.5m : value;
    }

    public int DecimalPlaces
    {
        get => _decimals;
        set
        {
            _decimals = Math.Clamp(value, 0, 4);
            Value = _value;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.RoundRect(bounds, 8);

        using (var fill = new SolidBrush(Enabled ? Theme.SurfaceAlt : Theme.Surface))
            e.Graphics.FillPath(fill, path);

        Color border = !Enabled
            ? Theme.Border
            : _edit.Focused
                ? Theme.Accent
                : Theme.Border;
        using (var pen = new Pen(border))
            e.Graphics.DrawPath(pen, path);

        float x = Width - 12;
        float half = Height / 2f;
        using var arrow = new Pen(
            !Enabled ? Theme.Border : _hotZone != 0 ? Theme.Text : Theme.Muted,
            1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };

        // Top chevron points up (increase), bottom one points down (decrease).
        e.Graphics.DrawLines(arrow, new[]
        {
            new PointF(x - 4, half - 4),
            new PointF(x, half - 8),
            new PointF(x + 4, half - 4),
        });
        e.Graphics.DrawLines(arrow, new[]
        {
            new PointF(x - 4, half + 4),
            new PointF(x, half + 8),
            new PointF(x + 4, half + 4),
        });
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutEdit();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        _edit.Focus();
        base.OnGotFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _edit.Enabled = Enabled;
        _edit.BackColor = Enabled ? Theme.SurfaceAlt : Theme.Surface;
        _edit.ForeColor = Enabled ? Theme.Text : Theme.Muted;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int zone = e.X >= Width - 24 ? (e.Y < Height / 2 ? 1 : -1) : 0;
        if (zone != _hotZone)
        {
            _hotZone = zone;
            Cursor = zone == 0 ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hotZone = 0;
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (e.X >= Width - 24)
            {
                _edit.Focus();
                Bump(e.Y < Height / 2 ? 1 : -1);
                return;
            }

            _edit.Focus();
            _edit.SelectAll();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Focused || _edit.Focused)
        {
            Bump(e.Delta > 0 ? 1 : -1);
            return;
        }

        base.OnMouseWheel(e);
    }

    private void LayoutEdit()
    {
        int height = _edit.PreferredHeight;
        _edit.SetBounds(10, Math.Max(1, (Height - height) / 2 - 1), Math.Max(20, Width - 42), height);
    }

    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            Commit();
            _edit.SelectAll();
        }
        else if (e.KeyCode == Keys.Up)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            Bump(1);
        }
        else if (e.KeyCode == Keys.Down)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            Bump(-1);
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            _edit.Text = Format(_value);
            _edit.SelectAll();
        }
    }

    private void Bump(int direction)
    {
        if (!Enabled) return;
        Commit();
        _value = Clamp(_value + direction * _increment);
        _edit.Text = Format(_value);
        Invalidate();
    }

    private void Commit()
    {
        if (decimal.TryParse(
                _edit.Text,
                NumberStyles.Number,
                CultureInfo.CurrentCulture,
                out decimal parsed))
        {
            _value = Clamp(parsed);
        }

        _edit.Text = Format(_value);
        Invalidate();
    }

    private decimal Clamp(decimal value)
    {
        if (value > _maximum) value = _maximum;
        if (value < _minimum) value = _minimum;
        return Math.Round(value, _decimals, MidpointRounding.AwayFromZero);
    }

    private string Format(decimal value) =>
        value.ToString("F" + _decimals, CultureInfo.CurrentCulture);
}
