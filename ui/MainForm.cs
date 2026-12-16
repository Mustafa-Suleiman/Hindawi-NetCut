using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.NetworkInformation;
using ArpShaper;

namespace ArpShaper.UI;

public sealed class MainForm : Form
{
    private const string ColSelect = "Select";
    private const string ColIcon = "Icon";
    private const string ColAddress = "Address";
    private const string ColMac = "Mac";
    private const string ColName = "Name";
    private const string ColType = "Type";
    private const string ColDown = "Down";
    private const string ColUp = "Up";
    private const int IdentifySeconds = 30;

    private const int TypePriorityVendor = 1;
    private const int TypePriorityName = 2;
    private const int TypePriorityWeb = 3;
    private const int TypePriorityMdns = 4;
    private const int TypePriorityUpnp = 5;
    private const int TypePriorityPassive = 6;

    private static readonly IReadOnlyDictionary<uint, Host> NoHosts = new Dictionary<uint, Host>();

    private readonly DarkComboBox _adapterBox = new();
    private readonly PillButton _scanButton = new();
    private readonly Label _adapterInfo = new();
    private readonly LinkLabel _elevateLink = new();
    private readonly DataGridView _grid = new();
    private readonly Label _emptyHint = new();
    private readonly Label _deviceCount = new();
    private readonly PillButton _identifyButton = new();
    private readonly LinkLabel _selectAll = new();
    private readonly LinkLabel _selectNone = new();
    private readonly RateBox _downRate = new();
    private readonly RateBox _upRate = new();
    private readonly CheckBox _shapeToggle = new();
    private readonly PillButton _startButton = new();
    private readonly Label _runState = new();
    private readonly Label _totalValue = new();
    private readonly Label _queueValue = new();
    private readonly Label _droppedValue = new();
    private readonly Label _uptimeValue = new();
    private readonly Label _targetsValue = new();
    private readonly Badge _headerBadge = new();
    private readonly Badge _stateBadge = new();
    private readonly Sparkline _spark = new();
    private readonly RichTextBox _log = new();
    private readonly Label _statusLeft = new();
    private readonly Label _statusRight = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly ToolTip _tips = new();
    private readonly DeviceNameStore _names = new();

    private readonly PillButton _limitsTab = new();
    private readonly PillButton _pingTab = new();
    private readonly DarkComboBox _gameBox = new();
    private readonly PillButton _pingButton = new();
    private readonly PingBoard _pingBoard = new();
    private readonly Label _pingSummary = new();

    private readonly SemaphoreSlim _nameGate = new(8, 8);
    private readonly Dictionary<uint, string> _autoNames = new();
    private readonly Dictionary<uint, FriendlyDevice> _friendlyDevices = new();
    private readonly Dictionary<uint, string> _httpNames = new();
    private readonly Dictionary<uint, TypeEntry> _types = new();
    private readonly Dictionary<uint, PassiveFingerprint> _passiveSeen = new();

    private IReadOnlyList<AdapterInfo> _adapters = Array.Empty<AdapterInfo>();
    private IReadOnlyDictionary<uint, Host> _hosts = NoHosts;
    private AdapterInfo? _selectedAdapter;
    private Host? _gatewayHost;
    private CancellationTokenSource? _nameCts;
    private CancellationTokenSource? _pingCts;
    private GamePingService? _pingService;
    private ShapingSession? _session;
    private Control? _limitsCard;
    private Control? _gamePingCard;
    private bool _pinging;
    private bool _elevated;
    private bool _running;
    private bool _busy;
    private bool _scanning;
    private bool _populating;
    private bool _closing;
    private bool _suppressAdapterChange;
    private bool _renameTipShown;
    private bool _trafficCheckDone;
    private bool _observing;
    private int _observeCount;
    private IReadOnlyList<Host> _observeTargets = Array.Empty<Host>();
    private DateTime _identifyDeadline;
    private int _scanGeneration;

    public MainForm()
    {
        Text = $"Hindawi NetCut v{Version}";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1240, 820);
        Size = new Size(1440, 940);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        KeyPreview = true;
        DoubleBuffered = true;

        BuildUi();
        WireEvents();

        _timer.Tick += OnTick;
        Shown += OnShown;
        FormClosing += OnFormClosing;
        KeyDown += OnKeyDown;

        _tips.SetToolTip(_downRate, "Download limit per selected device, in Mbit/s.");
        _tips.SetToolTip(_upRate, "Upload limit per selected device, in Mbit/s.");
        _tips.SetToolTip(_scanButton, "ARP-sweep the selected adapter (F5).");
        _tips.SetToolTip(_startButton, "Start or stop shaping (Ctrl+Enter).");
        _tips.SetToolTip(_shapeToggle, "Uncheck to redirect traffic without applying a rate limit.");
        _tips.SetToolTip(
            _grid,
            "Check devices to shape them. Double-click a name to rename it. " +
            "“Identify types” watches selected devices for 30 seconds without limiting them.");
    }

    private static string Version
    {
        get
        {
            var v = typeof(MainForm).Assembly.GetName().Version;
            return v is null ? "1.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    // ------------------------------------------------------------------ layout

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(22, 10, 22, 10),
            Margin = Padding.Empty,
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildContent(), 0, 1);
        root.Controls.Add(BuildFooter(), 0, 2);
        Controls.Add(root);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 262));

        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 0, 0),
        };

        var title = MakeLabel("Hindawi NetCut", Theme.Header, Theme.Text);
        title.BackColor = Theme.Background;
        title.Margin = Padding.Empty;
        var subtitle = MakeLabel(
            "Shape bandwidth for any device on your LAN — no router access needed.",
            Theme.Body,
            Theme.Muted);
        subtitle.BackColor = Theme.Background;
        subtitle.Margin = new Padding(1, 4, 0, 0);
        left.Controls.Add(title);
        left.Controls.Add(subtitle);

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 22, 0, 0),
        };

        _headerBadge.ParentBackground = Theme.Background;
        _headerBadge.Margin = new Padding(0, 5, 10, 0);
        _headerBadge.SetState("STARTING", Theme.SurfaceAlt, Theme.Muted);

        var help = new PillButton
        {
            Text = "Setup help",
            Width = 108,
            Height = 34,
            FillColor = Theme.SurfaceAlt,
            HoverColor = Theme.SurfaceHover,
            TextColor = Theme.Text,
            ParentBackground = Theme.Background,
            Font = Theme.Small,
            Margin = Padding.Empty,
        };
        help.Click += (_, _) => OpenHelp();

        right.Controls.Add(_headerBadge);
        right.Controls.Add(help);

        header.Controls.Add(left, 0, 0);
        header.Controls.Add(right, 1, 0);
        return header;
    }

    private Control BuildContent()
    {
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 0, 10, 0),
        };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 176));

        var adapterCard = BuildAdapterCard();
        adapterCard.Margin = new Padding(0, 0, 0, 12);
        var devicesCard = BuildDevicesCard();
        devicesCard.Margin = new Padding(0, 0, 0, 12);
        var logCard = BuildLogCard();

        left.Controls.Add(adapterCard, 0, 0);
        left.Controls.Add(devicesCard, 0, 1);
        left.Controls.Add(logCard, 0, 2);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(10, 0, 0, 0),
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 356));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolDeck = BuildToolDeck();
        toolDeck.Margin = new Padding(0, 0, 0, 12);
        var liveCard = BuildLiveCard();

        right.Controls.Add(toolDeck, 0, 0);
        right.Controls.Add(liveCard, 0, 1);

        content.Controls.Add(left, 0, 0);
        content.Controls.Add(right, 1, 0);
        return content;
    }

    /// <summary>
    /// The upper-right area swaps between the bandwidth controls and the game
    /// ping tool. Keeping both in the same slot avoids shrinking the live graph.
    /// </summary>
    private Control BuildToolDeck()
    {
        var deck = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
        };
        deck.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        deck.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var tabs = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 0, 6),
        };

        foreach (var (tab, label) in new[]
                 {
                     (_limitsTab, "Bandwidth limits"),
                     (_pingTab, "Game ping"),
                 })
        {
            tab.Text = label;
            tab.Width = label == "Game ping" ? 108 : 152;
            tab.Height = 30;
            tab.Font = Theme.Small;
            tab.Margin = new Padding(0, 0, 8, 0);
            tab.ParentBackground = Theme.Background;
            tabs.Controls.Add(tab);
        }

        var host = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background,
            Margin = Padding.Empty,
        };

        _limitsCard = BuildLimitsCard();
        _limitsCard.Dock = DockStyle.Fill;
        _gamePingCard = BuildGamePingCard();
        _gamePingCard.Dock = DockStyle.Fill;
        _gamePingCard.Visible = false;

        host.Controls.Add(_limitsCard);
        host.Controls.Add(_gamePingCard);

        deck.Controls.Add(tabs, 0, 0);
        deck.Controls.Add(host, 0, 1);
        return deck;
    }

    private Control BuildGamePingCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
        };
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var head = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var title = MakeLabel("GAME PING", Theme.Section, Theme.Muted);
        var proxy = new Badge { ParentBackground = Theme.Surface, Margin = Padding.Empty };
        proxy.SetState("HTTPS PROXY", Theme.AccentSoft, Theme.PlumInk);
        proxy.Anchor = AnchorStyles.Right;
        head.Controls.Add(title, 0, 0);
        head.Controls.Add(proxy, 1, 0);

        var controls = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 4, 0, 0),
        };
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));

        _gameBox.Dock = DockStyle.Fill;
        _gameBox.Font = Theme.Small;
        _gameBox.Margin = new Padding(0, 0, 8, 0);
        _gameBox.ClearItems();
        foreach (GamePreset preset in GamePresets.All)
            _gameBox.AddItem(preset);
        if (_gameBox.Count > 0) _gameBox.SelectedIndex = 0;

        _pingButton.Text = "Run test";
        _pingButton.Dock = DockStyle.Fill;
        _pingButton.Font = Theme.SmallBold;
        _pingButton.FillColor = Theme.AccentSoft;
        _pingButton.HoverColor = Theme.SurfaceHover;
        _pingButton.TextColor = Theme.PlumInk;
        _pingButton.ParentBackground = Theme.Surface;
        _pingButton.Margin = Padding.Empty;
        _pingButton.Click += async (_, _) => await RunGamePingAsync();

        controls.Controls.Add(_gameBox, 0, 0);
        controls.Controls.Add(_pingButton, 1, 0);

        _pingSummary.Text = "Warm HTTPS round trips · proxy, not in-game ping";
        _pingSummary.Dock = DockStyle.Fill;
        _pingSummary.AutoEllipsis = true;
        _pingSummary.TextAlign = ContentAlignment.MiddleLeft;
        _pingSummary.Font = Theme.Small;
        _pingSummary.ForeColor = Theme.Muted;
        _pingSummary.BackColor = Theme.Surface;
        _pingSummary.Margin = Padding.Empty;

        _pingBoard.Dock = DockStyle.Fill;
        _pingBoard.Margin = new Padding(0, 2, 0, 0);
        _tips.SetToolTip(
            _pingBoard,
            "Each row is the best of 5 warm HTTPS round trips to the cloud region nearest a game server.\n" +
            "Browsers cannot send real game packets, so absolute values are a proxy; the ranking is reliable.");

        table.Controls.Add(head, 0, 0);
        table.Controls.Add(controls, 0, 1);
        table.Controls.Add(_pingSummary, 0, 2);
        table.Controls.Add(_pingBoard, 0, 3);

        card.Controls.Add(table);
        return card;
    }

    private void SelectToolTab(bool ping)
    {
        if (_limitsCard is null || _gamePingCard is null) return;

        _limitsCard.Visible = !ping;
        _gamePingCard.Visible = ping;

        _limitsTab.FillColor = ping ? Theme.SurfaceAlt : Theme.Accent;
        _limitsTab.HoverColor = ping ? Theme.SurfaceHover : Theme.AccentHover;
        _limitsTab.TextColor = ping ? Theme.Muted : Theme.AccentInk;
        _limitsTab.Invalidate();

        _pingTab.FillColor = ping ? Theme.Accent : Theme.SurfaceAlt;
        _pingTab.HoverColor = ping ? Theme.AccentHover : Theme.SurfaceHover;
        _pingTab.TextColor = ping ? Theme.AccentInk : Theme.Muted;
        _pingTab.Invalidate();
    }

    private Control BuildAdapterCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 10) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 3,
            Margin = Padding.Empty,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var title = MakeLabel("NETWORK ADAPTER", Theme.Section, Theme.Muted);
        table.Controls.Add(title, 0, 0);
        table.SetColumnSpan(title, 2);

        _adapterBox.Dock = DockStyle.Fill;
        _adapterBox.Margin = new Padding(0, 3, 10, 3);
        _adapterBox.Font = Theme.Body;

        _scanButton.Text = "Scan LAN";
        _scanButton.Dock = DockStyle.Fill;
        _scanButton.Margin = new Padding(0, 4, 0, 4);
        _scanButton.FillColor = Theme.SurfaceAlt;
        _scanButton.HoverColor = Theme.SurfaceHover;
        _scanButton.TextColor = Theme.Text;
        _scanButton.ParentBackground = Theme.Surface;
        _scanButton.Font = Theme.Small;

        table.Controls.Add(_adapterBox, 0, 1);
        table.Controls.Add(_scanButton, 1, 1);

        var infoRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 0),
        };
        infoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        infoRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _adapterInfo.Dock = DockStyle.Fill;
        _adapterInfo.AutoEllipsis = true;
        _adapterInfo.TextAlign = ContentAlignment.MiddleLeft;
        _adapterInfo.Font = Theme.Small;
        _adapterInfo.ForeColor = Theme.Muted;
        _adapterInfo.BackColor = Theme.Surface;
        _adapterInfo.Text = "Detecting adapter ...";
        _adapterInfo.Margin = Padding.Empty;

        _elevateLink.Text = "Restart as administrator";
        _elevateLink.AutoSize = true;
        _elevateLink.Anchor = AnchorStyles.Right;
        _elevateLink.LinkColor = Theme.Amber;
        _elevateLink.ActiveLinkColor = Theme.Amber;
        _elevateLink.VisitedLinkColor = Theme.Amber;
        _elevateLink.LinkBehavior = LinkBehavior.NeverUnderline;
        _elevateLink.Font = Theme.Small;
        _elevateLink.BackColor = Theme.Surface;
        _elevateLink.Margin = new Padding(8, 0, 0, 0);
        _elevateLink.Visible = false;

        infoRow.Controls.Add(_adapterInfo, 0, 0);
        infoRow.Controls.Add(_elevateLink, 1, 0);
        table.Controls.Add(infoRow, 0, 2);
        table.SetColumnSpan(infoRow, 2);

        card.Controls.Add(table);
        return card;
    }

    private Control BuildDevicesCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
        };
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var head = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 306));

        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
            Padding = new Padding(0, 5, 0, 0),
        };

        var title = MakeLabel("DEVICES ON YOUR NETWORK", Theme.Section, Theme.Muted);
        title.Margin = new Padding(0, 0, 8, 0);
        _deviceCount.Text = "No devices";
        _deviceCount.AutoSize = true;
        _deviceCount.Font = Theme.Small;
        _deviceCount.ForeColor = Theme.Muted;
        _deviceCount.BackColor = Theme.Surface;
        _deviceCount.Margin = Padding.Empty;
        left.Controls.Add(title);
        left.Controls.Add(_deviceCount);

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
            Padding = new Padding(0, 3, 0, 0),
        };

        _identifyButton.Text = "Identify types";
        _identifyButton.Width = 140;
        _identifyButton.Height = 28;
        _identifyButton.Font = Theme.SmallBold;
        _identifyButton.FillColor = Theme.AccentSoft;
        _identifyButton.HoverColor = Theme.SurfaceHover;
        _identifyButton.TextColor = Theme.PlumInk;
        _identifyButton.ParentBackground = Theme.Surface;
        _identifyButton.Margin = new Padding(0, 0, 10, 0);
        _tips.SetToolTip(
            _identifyButton,
            "Watch selected devices (or all listed devices) for 30 seconds without limiting them.\n" +
            "Open a website or app on the device so its User-Agent, TLS hostname or model can be typed.");

        ConfigureLink(_selectAll, "Select all");
        ConfigureLink(_selectNone, "Select none");
        _selectAll.Margin = new Padding(0, 4, 10, 0);
        _selectNone.Margin = new Padding(0, 4, 0, 0);
        right.Controls.Add(_identifyButton);
        right.Controls.Add(_selectAll);
        right.Controls.Add(_selectNone);

        head.Controls.Add(left, 0, 0);
        head.Controls.Add(right, 1, 0);

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = new Padding(0, 4, 0, 0) };
        ConfigureGrid();

        _emptyHint.Dock = DockStyle.Fill;
        _emptyHint.TextAlign = ContentAlignment.MiddleCenter;
        _emptyHint.Font = Theme.Body;
        _emptyHint.ForeColor = Theme.Muted;
        _emptyHint.BackColor = Theme.Surface;
        _emptyHint.Text = "Scan your LAN to list devices.";
        _emptyHint.Margin = Padding.Empty;

        gridHost.Controls.Add(_grid);
        gridHost.Controls.Add(_emptyHint);
        _emptyHint.BringToFront();

        table.Controls.Add(head, 0, 0);
        table.Controls.Add(gridHost, 0, 1);
        card.Controls.Add(table);
        return card;
    }

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.BackgroundColor = Theme.Surface;
        _grid.BorderStyle = BorderStyle.None;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AllowUserToResizeColumns = false;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.GridColor = Theme.GridLine;
        _grid.ColumnHeadersHeight = 38;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.RowTemplate.Height = 46;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.ScrollBars = ScrollBars.Vertical;
        _grid.Font = Theme.Body;
        _grid.Margin = Padding.Empty;

        _grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            SelectionBackColor = Theme.AccentSoft,
            SelectionForeColor = Theme.Text,
            Font = Theme.Body,
            Padding = new Padding(6, 0, 6, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
        };
        _grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(252, 249, 255),
            SelectionBackColor = Theme.AccentSoft,
        };
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.Muted,
            SelectionBackColor = Theme.Surface,
            SelectionForeColor = Theme.Muted,
            Font = Theme.SmallBold,
            Padding = new Padding(6, 0, 6, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
        };

        var select = new DataGridViewCheckBoxColumn
        {
            Name = ColSelect,
            HeaderText = "",
            Width = 44,
            MinimumWidth = 44,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            ReadOnly = false,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            FlatStyle = FlatStyle.Flat,
            Resizable = DataGridViewTriState.False,
        };
        select.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        select.DefaultCellStyle.Padding = Padding.Empty;

        var icon = new DataGridViewTextBoxColumn
        {
            Name = ColIcon,
            HeaderText = "",
            Width = 48,
            MinimumWidth = 48,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            Resizable = DataGridViewTriState.False,
        };
        icon.DefaultCellStyle.Padding = Padding.Empty;

        _grid.Columns.Add(select);
        _grid.Columns.Add(icon);
        _grid.Columns.Add(TextColumn(ColAddress, "IP ADDRESS", 21, mono: true));
        _grid.Columns.Add(TextColumn(ColMac, "MAC ADDRESS", 26, mono: true));

        var nameColumn = TextColumn(ColName, "DEVICE NAME", 25);
        nameColumn.ReadOnly = false;
        nameColumn.HeaderCell.ToolTipText =
            "Double-click a device name to give it a custom name. Names are remembered by MAC address.";
        _grid.Columns.Add(nameColumn);

        var typeColumn = TextColumn(ColType, "TYPE", 19);
        typeColumn.DefaultCellStyle.Font = Theme.Small;
        typeColumn.HeaderCell.ToolTipText =
            "A best-effort type from the MAC vendor, UPnP, mDNS, web banners, names and passively " +
            "observed traffic. Use Identify types to watch a device for 30 seconds.";
        _grid.Columns.Add(typeColumn);

        _grid.Columns.Add(RateColumn(ColDown, "↓ Mbit/s", 13));
        _grid.Columns.Add(RateColumn(ColUp, "↑ Mbit/s", 13));

        _grid.CellPainting += PaintCheckCell;
        _grid.CellPainting += PaintIconCell;
        _grid.CellDoubleClick += (_, e) =>
        {
            if (_running || _busy || e.RowIndex < 0) return;
            if (e.ColumnIndex != _grid.Columns[ColName].Index) return;

            var cell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            if (cell.ReadOnly) return;

            _grid.CurrentCell = cell;
            _grid.BeginEdit(selectAll: true);
        };
        _grid.CellBeginEdit += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != _grid.Columns[ColName].Index) return;
            if (_running || _observing || _busy || _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly)
                e.Cancel = true;
        };
        _grid.CellEndEdit += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != _grid.Columns[ColName].Index) return;
            if (_grid.Rows[e.RowIndex].Tag is not Host host) return;

            string value = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value?.ToString()?.Trim() ?? "";
            string automatic = AutomaticName(host);
            if (value.Length == 0 || value.Equals(automatic, StringComparison.OrdinalIgnoreCase))
            {
                if (_names.Remove(host.Mac))
                    Log($"Cleared the custom name for {host.Ip}.", Theme.Muted);
            }
            else if (_names.Set(host.Mac, value))
            {
                Log($"Named {host.Ip} “{value}”. This name is remembered by MAC address.", Theme.Muted);
            }

            UpdateRowName(_grid.Rows[e.RowIndex], host);
        };
        _grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is not TextBox textBox) return;
            textBox.BackColor = Theme.SurfaceAlt;
            textBox.ForeColor = Theme.Text;
            textBox.BorderStyle = BorderStyle.FixedSingle;
        };
        _grid.CellContentClick += (_, e) =>
        {
            if (e.ColumnIndex == _grid.Columns[ColSelect].Index && !_grid.ReadOnly)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (!_populating && e.ColumnIndex == _grid.Columns[ColSelect].Index)
                UpdateDeviceCount();
        };
    }

    private static DataGridViewTextBoxColumn TextColumn(string name, string header, float weight, bool mono = false) =>
        new()
        {
            Name = name,
            HeaderText = header,
            FillWeight = weight,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = mono ? Theme.MonoSmall : Theme.Body,
                Padding = mono ? new Padding(4, 0, 4, 0) : new Padding(6, 0, 6, 0),
                Alignment = DataGridViewContentAlignment.MiddleLeft,
            },
        };

    private static DataGridViewTextBoxColumn RateColumn(string name, string header, float weight)
    {
        var column = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            FillWeight = weight,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle
            {
                Font = Theme.MonoSmall,
                Padding = new Padding(0, 0, 12, 0),
                Alignment = DataGridViewContentAlignment.MiddleRight,
                ForeColor = Theme.Muted,
            },
        };
        column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        column.HeaderCell.Style.Padding = new Padding(0, 0, 6, 0);
        return column;
    }

    private Control BuildLimitsCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 8,
            Margin = Padding.Empty,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var title = MakeLabel("BANDWIDTH LIMITS", Theme.Section, Theme.Muted);
        table.Controls.Add(title, 0, 0);
        var hint = MakeLabel("per selected device", Theme.Small, Theme.Muted);
        hint.Anchor = AnchorStyles.Right;
        hint.AutoSize = true;
        table.Controls.Add(hint, 1, 0);

        table.Controls.Add(MakeRowLabel("Download"), 0, 1);
        table.Controls.Add(RateEditor(_downRate), 1, 1);
        table.Controls.Add(MakeRowLabel("Upload"), 0, 2);
        table.Controls.Add(RateEditor(_upRate), 1, 2);

        ConfigureRate(_downRate, 3.0m);
        ConfigureRate(_upRate, 0.8m);

        var divider = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Border, Margin = new Padding(0, 5, 0, 6) };
        table.Controls.Add(divider, 0, 3);
        table.SetColumnSpan(divider, 2);

        _shapeToggle.Text = "Rate limit traffic   (off = spoof only)";
        _shapeToggle.AutoSize = true;
        _shapeToggle.ForeColor = Theme.Text;
        _shapeToggle.BackColor = Theme.Surface;
        _shapeToggle.Font = Theme.Body;
        _shapeToggle.FlatStyle = FlatStyle.Flat;
        _shapeToggle.Checked = true;
        _shapeToggle.Margin = new Padding(0, 5, 0, 0);
        table.Controls.Add(_shapeToggle, 0, 4);
        table.SetColumnSpan(_shapeToggle, 2);

        var note = MakeLabel(
            "Packets are dropped while a device is over its limit — that is what slows TCP down.",
            Theme.Small,
            Theme.Muted);
        note.AutoSize = false;
        note.Dock = DockStyle.Fill;
        note.TextAlign = ContentAlignment.MiddleLeft;
        note.Margin = Padding.Empty;
        table.Controls.Add(note, 0, 5);
        table.SetColumnSpan(note, 2);

        _startButton.Text = "Start shaping";
        _startButton.Dock = DockStyle.Fill;
        _startButton.Font = Theme.Title;
        _startButton.ParentBackground = Theme.Surface;
        _startButton.Margin = new Padding(0, 4, 0, 0);
        table.Controls.Add(_startButton, 0, 6);
        table.SetColumnSpan(_startButton, 2);

        _runState.Text = "Ready. Select devices and press Start shaping.";
        _runState.Dock = DockStyle.Fill;
        _runState.AutoEllipsis = true;
        _runState.TextAlign = ContentAlignment.MiddleLeft;
        _runState.Font = Theme.Small;
        _runState.ForeColor = Theme.Muted;
        _runState.BackColor = Theme.Surface;
        _runState.Margin = Padding.Empty;
        table.Controls.Add(_runState, 0, 7);
        table.SetColumnSpan(_runState, 2);

        card.Controls.Add(table);
        return card;
    }

    private static Label MakeRowLabel(string text)
    {
        var label = MakeLabel(text, Theme.Body, Theme.Text);
        label.Anchor = AnchorStyles.Left;
        return label;
    }

    private static void ConfigureRate(RateBox input, decimal value)
    {
        input.DecimalPlaces = 1;
        input.Minimum = 0.1m;
        input.Maximum = 100000m;
        input.Increment = 0.5m;
        input.Value = value;
        input.Width = 96;
        input.Height = 32;
        input.Margin = new Padding(0, 4, 8, 4);
    }

    private static Control RateEditor(RateBox input)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
        };
        var unit = MakeLabel("Mbit/s", Theme.Small, Theme.Muted);
        unit.Margin = new Padding(0, 11, 0, 0);
        flow.Controls.Add(input);
        flow.Controls.Add(unit);
        return flow;
    }

    private Control BuildLiveCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
        };
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));

        var head = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title = MakeLabel("LIVE TRAFFIC", Theme.Section, Theme.Muted);
        _stateBadge.ParentBackground = Theme.Surface;
        _stateBadge.SetState("IDLE", Theme.SurfaceAlt, Theme.Muted);
        _stateBadge.Anchor = AnchorStyles.Right;
        head.Controls.Add(title, 0, 0);
        head.Controls.Add(_stateBadge, 1, 0);

        var total = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface,
            Margin = Padding.Empty,
            Padding = new Padding(0, 2, 0, 0),
        };
        _totalValue.Text = "0.00";
        _totalValue.AutoSize = true;
        _totalValue.Font = Theme.Total;
        _totalValue.ForeColor = Theme.Text;
        _totalValue.BackColor = Theme.Surface;
        _totalValue.Margin = new Padding(0, 0, 8, 0);
        var unit = MakeLabel("Mbit/s", Theme.Small, Theme.Muted);
        unit.Margin = new Padding(0, 26, 0, 0);
        total.Controls.Add(_totalValue);
        total.Controls.Add(unit);

        _spark.Dock = DockStyle.Fill;
        _spark.Margin = new Padding(0, 6, 0, 6);

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        for (int i = 0; i < 4; i++)
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        AddMetric(metrics, 0, "QUEUE", _queueValue);
        AddMetric(metrics, 1, "DROPPED", _droppedValue);
        AddMetric(metrics, 2, "UPTIME", _uptimeValue);
        AddMetric(metrics, 3, "TARGETS", _targetsValue);
        foreach (var label in new[] { _queueValue, _droppedValue, _uptimeValue, _targetsValue })
            label.Text = "0";
        _uptimeValue.Text = "00:00:00";

        table.Controls.Add(head, 0, 0);
        table.Controls.Add(total, 0, 1);
        table.Controls.Add(_spark, 0, 2);
        table.Controls.Add(metrics, 0, 3);

        card.Controls.Add(table);
        return card;
    }

    private static void AddMetric(TableLayoutPanel parent, int column, string caption, Label value)
    {
        var metric = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, column == 3 ? 0 : 10, 0),
        };
        metric.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        metric.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var label = MakeLabel(caption, Theme.Section, Theme.Muted);
        label.Dock = DockStyle.Fill;
        label.AutoSize = false;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.Margin = Padding.Empty;

        value.Dock = DockStyle.Fill;
        value.AutoSize = false;
        value.TextAlign = ContentAlignment.MiddleLeft;
        value.Font = Theme.Value;
        value.ForeColor = Theme.Text;
        value.BackColor = Theme.Surface;
        value.Margin = Padding.Empty;

        metric.Controls.Add(label, 0, 0);
        metric.Controls.Add(value, 0, 1);
        parent.Controls.Add(metric, column, 0);
    }

    private Control BuildLogCard()
    {
        var card = new Card { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12) };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
        };
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var head = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
        };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var title = MakeLabel("ACTIVITY", Theme.Section, Theme.Muted);
        var clear = new LinkLabel
        {
            Text = "Clear",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            LinkColor = Theme.Muted,
            ActiveLinkColor = Theme.Text,
            VisitedLinkColor = Theme.Muted,
            LinkBehavior = LinkBehavior.NeverUnderline,
            Font = Theme.Small,
            BackColor = Theme.Surface,
        };
        clear.LinkClicked += (_, _) => _log.Clear();
        head.Controls.Add(title, 0, 0);
        head.Controls.Add(clear, 1, 0);

        _log.Dock = DockStyle.Fill;
        _log.ReadOnly = true;
        _log.BorderStyle = BorderStyle.None;
        _log.BackColor = Theme.Surface;
        _log.ForeColor = Theme.Muted;
        _log.Font = Theme.MonoSmall;
        _log.DetectUrls = false;
        _log.HideSelection = false;
        _log.WordWrap = true;
        _log.ScrollBars = RichTextBoxScrollBars.Vertical;
        _log.Margin = new Padding(0, 2, 0, 0);
        _log.TabStop = false;

        table.Controls.Add(head, 0, 0);
        table.Controls.Add(_log, 0, 1);
        card.Controls.Add(table);
        return card;
    }

    private Control BuildFooter()
    {
        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Margin = Padding.Empty };

        _statusLeft.Text = "IPv4 only · traffic flows through this PC · closing restores ARP";
        _statusLeft.AutoSize = true;
        _statusLeft.Font = Theme.Small;
        _statusLeft.ForeColor = Theme.Muted;
        _statusLeft.BackColor = Theme.Background;
        _statusLeft.Location = new Point(2, 6);

        _statusRight.Text = $"Hindawi NetCut {Version}";
        _statusRight.AutoSize = true;
        _statusRight.Font = Theme.Small;
        _statusRight.ForeColor = Theme.Muted;
        _statusRight.BackColor = Theme.Background;
        _statusRight.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _statusRight.Location = new Point(footer.Width - _statusRight.Width, 6);

        footer.Controls.Add(_statusLeft);
        footer.Controls.Add(_statusRight);
        footer.Resize += (_, _) =>
            _statusRight.Location = new Point(footer.Width - _statusRight.Width, 6);
        return footer;
    }

    private static Label MakeLabel(string text, Font font, Color color) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font,
        ForeColor = color,
        BackColor = Theme.Surface,
        Margin = Padding.Empty,
    };

    private static void ConfigureLink(LinkLabel link, string text)
    {
        link.Text = text;
        link.AutoSize = true;
        link.LinkColor = Theme.Accent;
        link.ActiveLinkColor = Theme.AccentHover;
        link.VisitedLinkColor = Theme.Accent;
        link.LinkBehavior = LinkBehavior.NeverUnderline;
        link.Font = Theme.Small;
        link.BackColor = Theme.Surface;
    }

    // ----------------------------------------------------------------- events

    private void WireEvents()
    {
        _scanButton.Click += async (_, _) => await ScanAsync();
        _startButton.Click += (_, _) => StartOrStop();
        _adapterBox.SelectedIndexChanged += OnAdapterChanged;
        _shapeToggle.CheckedChanged += (_, _) => UpdateUiState();
        _selectAll.LinkClicked += (_, _) => SetAllSelected(true);
        _selectNone.LinkClicked += (_, _) => SetAllSelected(false);
        _identifyButton.Click += (_, _) => StartIdentify();
        _elevateLink.LinkClicked += (_, _) => RestartElevated();
        _limitsTab.Click += (_, _) => SelectToolTab(false);
        _pingTab.Click += (_, _) => SelectToolTab(true);

        SelectToolTab(false);
    }

    private void OnShown(object? sender, EventArgs e)
    {
        _elevated = Networks.IsElevated();
        ConfigureElevation();
        LoadAdapters();

        if (_elevated && _adapters.Count > 0)
            _ = ScanAsync();
    }

    private void ConfigureElevation()
    {
        if (_elevated)
        {
            _headerBadge.SetState("ADMINISTRATOR", Theme.GreenSoft, Theme.Green);
            _elevateLink.Visible = false;
            _statusLeft.Text = "IPv4 only · traffic flows through this PC · closing restores ARP";
            Log("Running with administrator rights.", Theme.Green);
        }
        else
        {
            _headerBadge.SetState("ADMIN REQUIRED", Theme.AmberSoft, Theme.Amber);
            _elevateLink.Visible = true;
            _statusLeft.Text = "Administrator access is required to scan and shape traffic.";
            Log("Administrator rights are required. Use “Restart as administrator”.", Theme.Amber);
        }

        UpdateUiState();
    }

    private void LoadAdapters()
    {
        try
        {
            _adapters = Networks.ListAdapters();
        }
        catch (Exception ex)
        {
            _adapters = Array.Empty<AdapterInfo>();
            Log("ERROR listing adapters: " + ex.Message, Theme.Red);
        }

        _suppressAdapterChange = true;
        _adapterBox.ClearItems();
        foreach (var adapter in _adapters)
            _adapterBox.AddItem(adapter);

        if (_adapters.Count > 0)
        {
            _adapterBox.SelectedIndex = 0;
            _selectedAdapter = _adapters[0];
        }
        else
        {
            _selectedAdapter = null;
        }
        _suppressAdapterChange = false;

        UpdateAdapterInfo();
        UpdateUiState();

        if (_adapters.Count == 0)
        {
            _scanButton.Enabled = false;
            ShowEmptyHint("No active IPv4 adapter found.\nConnect to a network, then restart the app.");
            SetRunState("No adapter available.", Theme.Amber);
            Log("No active IPv4 adapter with a default gateway was found.", Theme.Amber);
            return;
        }

        ShowEmptyHint(_elevated
            ? "Scan this adapter to list devices."
            : "Administrator access is required.\nUse “Restart as administrator” above.");
        Log($"Adapter: {_selectedAdapter!.Name} · {_selectedAdapter.LocalIp} · gateway {_selectedAdapter.Gateway}.");
    }

    private void OnAdapterChanged(object? sender, EventArgs e)
    {
        if (_suppressAdapterChange || _running) return;
        if (_adapterBox.SelectedItem is not AdapterInfo adapter) return;

        bool same = _selectedAdapter is not null &&
                    _selectedAdapter.LocalIp.Equals(adapter.LocalIp) &&
                    _selectedAdapter.Gateway.Equals(adapter.Gateway);

        _selectedAdapter = adapter;
        UpdateAdapterInfo();

        if (same) return;

        CancelNameLookup();
        _hosts = NoHosts;
        _gatewayHost = null;
        _populating = true;
        _grid.Rows.Clear();
        _populating = false;
        _grid.Visible = false;
        _spark.Clear();
        UpdateDeviceCount();
        ShowEmptyHint(_elevated ? "Scan this adapter to list devices." : "Restart as administrator to scan.");
        SetRunState("Adapter changed — scan to refresh.", Theme.Muted);
        UpdateUiState();
        Log($"Adapter set to {adapter.Name} ({adapter.LocalIp}).");
    }

    private void UpdateAdapterInfo()
    {
        if (_selectedAdapter is null)
        {
            _adapterInfo.Text = "No active IPv4 adapter";
            _tips.SetToolTip(_adapterBox, "");
            return;
        }

        _adapterInfo.Text = $"{_selectedAdapter.LocalIp} · gateway {_selectedAdapter.Gateway}";
        _tips.SetToolTip(
            _adapterBox,
            $"{_selectedAdapter.Nic.Description}\n" +
            $"{_selectedAdapter.LocalIp}/{_selectedAdapter.Mask} via {_selectedAdapter.Gateway}");
    }

    private async Task ScanAsync()
    {
        if (_busy || _running || _observing || !_elevated || _selectedAdapter is null) return;

        CancelNameLookup();
        _grid.EndEdit();

        var adapter = _selectedAdapter;
        _busy = true;
        _scanning = true;
        _hosts = NoHosts;
        _gatewayHost = null;
        _populating = true;
        _grid.Rows.Clear();
        _populating = false;
        _grid.Visible = false;
        UpdateDeviceCount();
        UpdateUiState();
        SetRunState("Scanning ...", Theme.Muted);
        _deviceCount.Text = "Scanning ...";
        ShowEmptyHint("Scanning your LAN via ARP ...");
        Log($"Scanning {adapter.Name} ({adapter.LocalIp}) ...");

        try
        {
            var hosts = await Task.Run(() =>
            {
                using var lan = Lan.OpenFor(adapter);
                return lan.Scan(TimeSpan.FromSeconds(2.5));
            });

            if (_closing || IsDisposed) return;
            PopulateHosts(hosts, adapter);
        }
        catch (Exception ex)
        {
            if (_closing || IsDisposed) return;
            _hosts = NoHosts;
            _gatewayHost = null;
            _deviceCount.Text = "No devices";
            ShowEmptyHint("Scan failed. See Activity for details.");
            SetRunState("Scan failed — see Activity", Theme.Red);
            Log("ERROR: " + ex.Message, Theme.Red);
            Log("Check that Npcap is installed in WinPcap API-compatible mode.", Theme.Muted);
        }
        finally
        {
            if (!IsDisposed)
            {
                _busy = false;
                _scanning = false;
                UpdateUiState();
            }
        }
    }

    private void PopulateHosts(IReadOnlyDictionary<uint, Host> hosts, AdapterInfo adapter)
    {
        _hosts = hosts;
        _autoNames.Clear();
        _friendlyDevices.Clear();
        _httpNames.Clear();
        _types.Clear();
        _passiveSeen.Clear();

        uint selfKey = Lan.Key(adapter.LocalIp);
        uint gatewayKey = Lan.Key(adapter.Gateway);
        _gatewayHost = hosts.TryGetValue(gatewayKey, out var gateway) ? gateway : null;

        _populating = true;
        int selectable = 0;

        try
        {
            _grid.Rows.Clear();

            foreach (var host in hosts.Values
                         .Where(h =>
                         {
                             uint key = Lan.Key(h.Ip);
                             return key != gatewayKey && key != selfKey;
                         })
                         .OrderBy(h => Lan.Key(h.Ip)))
            {
                int index = _grid.Rows.Add(
                    true,
                    "",
                    host.Ip.ToString(),
                    FormatMac(host.Mac),
                    "",
                    "",
                    "—",
                    "—");

                var row = _grid.Rows[index];
                row.Tag = host;

                string? vendor = DeviceNames.VendorFor(host.Mac);
                if (vendor is not null)
                {
                    DeviceTypeInfo vendorType = DeviceTypeGuesser.FromVendor(vendor, source: "MAC vendor");
                    if (vendorType.IsKnown)
                        _types[Lan.Key(host.Ip)] = new TypeEntry(vendorType, TypePriorityVendor);
                }

                UpdateRowName(row, host);
                selectable++;
            }
        }
        finally
        {
            _populating = false;
        }

        bool hasRows = _grid.Rows.Count > 0;
        _grid.Visible = hasRows;
        _emptyHint.Visible = !hasRows;
        if (!hasRows)
        {
            _emptyHint.Text = hosts.Count > 0
                ? "Only the gateway and this PC answered the ARP scan.\nNo other devices were found."
                : "No devices answered the ARP scan.";
        }

        UpdateDeviceCount();
        SetRunState(
            selectable > 0 ? "Ready. Press Start shaping." : "No other devices found.",
            selectable > 0 ? Theme.Muted : Theme.Amber);

        Log($"Scan complete: {selectable} device(s) to shape. Gateway and this PC are hidden.", Theme.Text);

        if (!_renameTipShown && selectable > 0)
        {
            _renameTipShown = true;
            Log("Tip: double-click a device name to give it a custom name. Names are remembered by MAC.", Theme.Muted);
        }

        if (_gatewayHost is null)
        {
            Log($"Warning: gateway {adapter.Gateway} did not answer ARP; start is disabled.", Theme.Amber);
            SetRunState("Gateway not found — scan again.", Theme.Amber);
        }

        StartNameLookup(hosts, selfKey, gatewayKey, adapter.LocalIp);
    }

    /// <summary>
    /// Best label available without a user override: fixed infrastructure labels,
    /// then UPnP, then DNS/NetBIOS/mDNS, then the MAC vendor.
    /// </summary>
    private string AutomaticName(Host host)
    {
        uint key = Lan.Key(host.Ip);

        if (_gatewayHost is not null && key == Lan.Key(_gatewayHost.Ip))
            return "Gateway";

        if (_selectedAdapter is not null && key == Lan.Key(_selectedAdapter.LocalIp))
            return "This PC";

        if (_friendlyDevices.TryGetValue(key, out FriendlyDevice? friendly) &&
            !string.IsNullOrWhiteSpace(friendly.DisplayName))
            return friendly.DisplayName;

        if (_autoNames.TryGetValue(key, out string? automatic) &&
            !string.IsNullOrWhiteSpace(automatic))
            return automatic;

        if (_httpNames.TryGetValue(key, out string? webName) &&
            !string.IsNullOrWhiteSpace(webName))
        {
            string? webVendor = DeviceNames.VendorFor(host.Mac);
            if (webVendor is not null &&
                !webName.Contains(webVendor, StringComparison.OrdinalIgnoreCase))
                return $"{webName} ({webVendor})";
            return webName;
        }

        if (_types.TryGetValue(key, out TypeEntry entry) && entry.Info.IsKnown)
            return entry.Info.Name;

        string? vendor = DeviceNames.VendorFor(host.Mac);
        if (vendor is not null)
            return $"{vendor} device";

        return DeviceNames.IsLocallyAdministered(host.Mac)
            ? "Private MAC device"
            : "Unknown device";
    }

    private void UpdateRowName(DataGridViewRow row, Host host)
    {
        uint key = Lan.Key(host.Ip);
        string? manual = _names.Get(host.Mac);
        string name = manual ?? AutomaticName(host);
        string type = TypeLabel(host);

        DataGridViewCell cell = row.Cells[ColName];
        if (!cell.IsInEditMode)
            cell.Value = name;
        cell.ToolTipText =
            $"{name}\n{DescribeName(host, manual)}\nType: {type}\n" +
            $"{host.Ip} · {FormatMac(host.Mac)}";

        DataGridViewCell typeCell = row.Cells[ColType];
        typeCell.Value = type;
        typeCell.Style.ForeColor = TypeColor(host, key);
        typeCell.ToolTipText = TypeTooltip(host);

        if (row.Index >= 0)
            _grid.InvalidateCell(row.Cells[ColIcon]);
    }

    /// <summary>Records a type hint, keeping the strongest source for each device.</summary>
    private void SetType(uint key, DeviceTypeInfo? info, int priority)
    {
        if (info is null || !info.IsKnown) return;

        if (_types.TryGetValue(key, out TypeEntry existing) && existing.Priority >= priority)
            return;

        _types[key] = new TypeEntry(info, priority);
        var row = FindRow(key);
        if (row?.Tag is Host host) UpdateRowName(row, host);
    }

    private string TypeLabel(Host host)
    {
        uint key = Lan.Key(host.Ip);
        if (_types.TryGetValue(key, out TypeEntry entry) && entry.Info.IsKnown)
            return entry.Info.Name;

        return "Unknown";
    }

    private string TypeTooltip(Host host)
    {
        uint key = Lan.Key(host.Ip);
        if (_types.TryGetValue(key, out TypeEntry entry) && entry.Info.IsKnown)
            return entry.Info.Tooltip;

        if (DeviceNames.IsLocallyAdministered(host.Mac))
            return "Type not identified yet. This device uses a random/private MAC address, so its vendor is hidden. " +
                   "Click “Identify types” and open a browser or app on the device to reveal its type from traffic.";

        return "Type not identified yet. Click “Identify types” to watch for traffic, " +
               "or double-click the name to label this device yourself.";
    }

    private Color TypeColor(Host host, uint key)
    {
        DeviceCategory category = _types.TryGetValue(key, out TypeEntry entry)
            ? entry.Info.Category
            : DeviceCategory.Unknown;

        return category switch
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
    }

    /// <summary>
    /// Uses the User-Agent, Host or TLS SNI observed while shaping to type a
    /// device that has a private MAC and no useful DNS/UPnP identity.
    /// </summary>
    private void ApplyPassiveFingerprints(
        IReadOnlyDictionary<uint, PassiveFingerprint>? fingerprints)
    {
        if (fingerprints is null || fingerprints.Count == 0) return;

        foreach (var pair in fingerprints)
        {
            if (_passiveSeen.TryGetValue(pair.Key, out PassiveFingerprint? previous) &&
                previous == pair.Value)
                continue;

            _passiveSeen[pair.Key] = pair.Value;

            DeviceTypeInfo type = DeviceTypeInfo.Unknown;
            if (!string.IsNullOrWhiteSpace(pair.Value.UserAgent))
            {
                type = DeviceTypeGuesser.FromUserAgent(
                    pair.Value.UserAgent,
                    "HTTP User-Agent");
            }

            if (!type.IsKnown && !string.IsNullOrWhiteSpace(pair.Value.Sni))
            {
                type = DeviceTypeGuesser.FromDomain(
                    pair.Value.Sni,
                    "TLS SNI");
            }

            if (!type.IsKnown && !string.IsNullOrWhiteSpace(pair.Value.Domain))
            {
                type = DeviceTypeGuesser.FromDomain(
                    pair.Value.Domain,
                    "HTTP Host");
            }

            if (type.IsKnown)
                SetType(pair.Key, type, TypePriorityPassive);
        }
    }

    private string DescribeName(Host host, string? manual)
    {
        if (manual is not null) return "Custom name (double-click to change)";

        uint key = Lan.Key(host.Ip);
        if (_gatewayHost is not null && key == Lan.Key(_gatewayHost.Ip))
            return "Network gateway";

        if (_selectedAdapter is not null && key == Lan.Key(_selectedAdapter.LocalIp))
            return "This computer";

        if (_friendlyDevices.TryGetValue(key, out FriendlyDevice? friendly))
            return $"Discovered by {friendly.Source} (double-click to rename)";

        if (_autoNames.ContainsKey(key))
            return "Discovered by DNS / NetBIOS / mDNS (double-click to rename)";

        if (_httpNames.ContainsKey(key))
            return "Identified from its web interface (double-click to rename)";

        if (DeviceNames.VendorFor(host.Mac) is string vendor)
            return $"{vendor} device, identified from the MAC vendor (double-click to rename)";

        if (DeviceNames.IsLocallyAdministered(host.Mac))
            return "Random/private MAC address, so the vendor is not public (double-click to rename)";

        return "Name not available (double-click to rename)";
    }

    private void StartNameLookup(
        IReadOnlyDictionary<uint, Host> hosts,
        uint selfKey,
        uint gatewayKey,
        IPAddress localIp)
    {
        CancelNameLookup();

        var lookups = hosts.Values
            .Where(h =>
            {
                uint key = Lan.Key(h.Ip);
                return key != selfKey && key != gatewayKey;
            })
            .ToList();

        if (hosts.Count == 0) return;

        var cts = new CancellationTokenSource();
        _nameCts = cts;
        int generation = _scanGeneration;

        Log("Resolving device names and types (DNS / NetBIOS / mDNS / UPnP / web) ...", Theme.Muted);

        if (lookups.Count > 0)
        {
            _ = ResolveNamesAsync(lookups, generation, cts.Token);
            _ = ResolveHttpNamesAsync(lookups, generation, cts.Token);
            _ = ResolveMdnsAsync(lookups, localIp, generation, cts.Token);
        }

        _ = ResolveFriendlyNamesAsync(hosts.Values.ToList(), localIp, generation, cts.Token);
    }

    private async Task ResolveHttpNamesAsync(
        IReadOnlyList<Host> hosts,
        int generation,
        CancellationToken token)
    {
        try
        {
            // Give DNS/NetBIOS/mDNS a head start so devices that already have a
            // real name do not need an HTTP request.
            await Task.Delay(TimeSpan.FromMilliseconds(1200), token);
            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed || _closing)
                return;

            // Probe devices that only have a weak type (MAC vendor or a name) so
            // a web banner can upgrade them, e.g. an OpenWrt router named "LG-7200".
            var pending = hosts
                .Where(h =>
                {
                    uint key = Lan.Key(h.Ip);
                    return !_types.TryGetValue(key, out TypeEntry existing) ||
                           existing.Priority <= TypePriorityName;
                })
                .ToList();

            if (pending.Count == 0) return;

            var found = await HttpDeviceProbe.FindDevicesAsync(
                pending.Select(h => h.Ip).ToList(), token);

            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed || _closing)
                return;

            int applied = 0;
            int typed = 0;
            foreach (var pair in found)
            {
                var row = FindRow(pair.Key);
                if (row?.Tag is not Host host) continue;

                HttpProbeResult result = pair.Value;

                DeviceTypeInfo webType = DeviceTypeInfo.Unknown;
                if (result.Name is not null)
                    webType = DeviceTypeGuesser.FromName(result.Name, "web interface");
                if (!webType.IsKnown && result.Title is not null)
                    webType = DeviceTypeGuesser.FromName(result.Title, "web page title");
                if (!webType.IsKnown && result.Server is not null)
                    webType = DeviceTypeGuesser.FromServer(result.Server, "HTTP server");
                if (!webType.IsKnown && result.Realm is not null)
                    webType = DeviceTypeGuesser.FromName(result.Realm, "web realm");

                if (webType.IsKnown)
                {
                    SetType(pair.Key, webType, TypePriorityWeb);
                    typed++;
                }

                if (result.Name is not null && _names.Get(host.Mac) is null)
                {
                    _httpNames[pair.Key] = result.Name;
                    applied++;
                }

                UpdateRowName(row, host);
            }

            if (applied > 0 || typed > 0)
                Log(
                    $"Web interface identified {Math.Max(applied, typed)} device(s).",
                    Theme.Muted);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this probe.
        }
        catch
        {
            // Web fingerprinting is optional; the other name sources still run.
        }
    }

    private async Task ResolveMdnsAsync(
        IReadOnlyList<Host> hosts,
        IPAddress localIp,
        int generation,
        CancellationToken token)
    {
        try
        {
            var found = await MdnsDiscovery.DiscoverAsync(
                localIp, hosts.Select(h => h.Ip).ToList(), token);

            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed || _closing)
                return;

            int applied = 0;
            foreach (var pair in found)
            {
                var row = FindRow(pair.Key);
                if (row?.Tag is not Host host) continue;

                MdnsDevice device = pair.Value;

                if (_names.Get(host.Mac) is null &&
                    device.Name is not null &&
                    !_friendlyDevices.ContainsKey(pair.Key) &&
                    !_autoNames.ContainsKey(pair.Key))
                {
                    _autoNames[pair.Key] = device.Name;
                    applied++;
                }

                DeviceTypeInfo mdnsType = DeviceTypeGuesser.FromMdns(
                    device.Services,
                    device.InstanceName ?? device.Name,
                    device.Model,
                    device.Txt,
                    "mDNS/Bonjour");
                if (mdnsType.IsKnown)
                {
                    SetType(pair.Key, mdnsType, TypePriorityMdns);
                    applied++;
                }

                UpdateRowName(row, host);
            }

            if (applied > 0)
                Log($"mDNS/Bonjour identified {found.Count} device(s).", Theme.Muted);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this discovery.
        }
        catch
        {
            // mDNS is optional; DNS, UPnP and web probes still run.
        }
    }

    private async Task ResolveFriendlyNamesAsync(
        IReadOnlyList<Host> hosts,
        IPAddress localIp,
        int generation,
        CancellationToken token)
    {
        try
        {
            var found = await DeviceDiscovery.FindFriendlyNamesAsync(
                localIp, hosts.Select(h => h.Ip).ToList(), token);

            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed || _closing)
                return;

            int applied = 0;
            foreach (var pair in found)
            {
                var row = FindRow(pair.Key);
                if (row?.Tag is not Host host) continue;
                if (_names.Get(host.Mac) is not null) continue;

                _friendlyDevices[pair.Key] = pair.Value;
                _autoNames.Remove(pair.Key);

                DeviceTypeInfo upnpType = DeviceTypeGuesser.FromUpnp(
                    pair.Value.Manufacturer,
                    pair.Value.Model,
                    source: "UPnP");
                if (!upnpType.IsKnown)
                    upnpType = DeviceTypeGuesser.FromName(pair.Value.Name, "UPnP");

                SetType(pair.Key, upnpType, TypePriorityUpnp);
                UpdateRowName(row, host);
                applied++;
            }

            if (applied > 0)
                Log($"UPnP identified {applied} device(s) by name.", Theme.Muted);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this discovery.
        }
        catch
        {
            // UPnP is optional; DNS/NetBIOS/mDNS and vendor labels still run.
        }
    }

    private async Task ResolveNamesAsync(
        IReadOnlyList<Host> hosts,
        int generation,
        CancellationToken token)
    {
        try
        {
            bool[] outcomes = await Task.WhenAll(
                hosts.Select(h => ResolveNameAsync(h, generation, token)));

            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed || _closing)
                return;

            int resolved = outcomes.Count(ok => ok);
            if (resolved > 0)
                Log($"Resolved {resolved} device name(s).", Theme.Muted);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this lookup.
        }
        catch
        {
            // Name lookup is best effort; rows keep their vendor/Unknown label.
        }
    }

    private async Task<bool> ResolveNameAsync(Host host, int generation, CancellationToken token)
    {
        bool acquired = false;
        try
        {
            await _nameGate.WaitAsync(token);
            acquired = true;

            string? name = await DeviceNames.ResolveAsync(host.Ip, token);
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (token.IsCancellationRequested || generation != _scanGeneration || IsDisposed) return false;

            uint key = Lan.Key(host.Ip);
            _autoNames[key] = name;

            SetType(key, DeviceTypeGuesser.FromName(name, "device name"), TypePriorityName);

            var row = FindRow(key);
            if (row is not null) UpdateRowName(row, host);
            return true;
        }
        catch (OperationCanceledException)
        {
            // Expected when the grid is repopulated.
            return false;
        }
        catch
        {
            // Keep the fallback label.
            return false;
        }
        finally
        {
            if (acquired) _nameGate.Release();
        }
    }

    private DataGridViewRow? FindRow(uint key)
    {
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is Host host && Lan.Key(host.Ip) == key)
                return row;
        }

        return null;
    }

    private void CancelNameLookup()
    {
        _scanGeneration++;

        var cts = _nameCts;
        _nameCts = null;
        if (cts is null) return;

        try { cts.Cancel(); } catch (ObjectDisposedException) { /* nothing to cancel */ }
    }

    private void SetAllSelected(bool value)
    {
        if (_busy || _running || _observing) return;

        _grid.EndEdit();
        _populating = true;
        try
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.Cells[ColSelect].ReadOnly) continue;
                row.Cells[ColSelect].Value = value;
            }
        }
        finally
        {
            _populating = false;
        }

        UpdateDeviceCount();
    }

    private IReadOnlyList<Host> SelectedHosts()
    {
        var result = new List<Host>();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Tag is Host host && row.Cells[ColSelect].Value is true)
                result.Add(host);
        }
        return result;
    }

    private int CountSelected()
    {
        int count = 0;
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag is Host && row.Cells[ColSelect].Value is true) count++;
        return count;
    }

    private void UpdateDeviceCount()
    {
        int total = _grid.Rows.Count;
        int selected = CountSelected();
        _deviceCount.Text = total == 0 ? "No devices" : $"{total} found · {selected} selected";
        if (!_running) _targetsValue.Text = selected.ToString();
    }

    private void StartOrStop()
    {
        if (_running)
        {
            StopSession();
            return;
        }

        if (_busy || _observing) return;

        if (!_elevated)
        {
            SetRunState("Restart as administrator first.", Theme.Amber);
            return;
        }

        _grid.EndEdit();

        var adapter = _selectedAdapter;
        var gateway = _gatewayHost;
        if (adapter is null)
        {
            SetRunState("No adapter selected.", Theme.Amber);
            return;
        }
        if (_hosts.Count == 0)
        {
            SetRunState("Scan your LAN first.", Theme.Amber);
            return;
        }
        if (gateway is null)
        {
            SetRunState("Gateway not found — scan again.", Theme.Amber);
            return;
        }

        var targets = SelectedHosts();
        if (targets.Count == 0)
        {
            SetRunState("Select at least one device to shape.", Theme.Amber);
            return;
        }

        uint downKbps = (uint)Math.Round(_downRate.Value * 1000m);
        uint upKbps = (uint)Math.Round(_upRate.Value * 1000m);
        bool shape = _shapeToggle.Checked;

        _busy = true;
        UpdateUiState();
        SetRunState("Starting ...", Theme.Muted);
        UseWaitCursor = true;

        var session = new ShapingSession(
            adapter, gateway, targets, downKbps, upKbps, !shape, message => Log(message));

        try
        {
            session.Start();
            _session = session;
            _running = true;

            _spark.Clear();
            _totalValue.Text = "0.00";
            _queueValue.Text = "0";
            _droppedValue.Text = "0";
            _uptimeValue.Text = "00:00:00";
            _targetsValue.Text = targets.Count.ToString();
            _trafficCheckDone = false;

            SetState(shape ? "SHAPING" : "SPOOF ONLY", shape ? Theme.Green : Theme.Amber);
            SetRunState(
                shape
                    ? $"Limiting {targets.Count} device(s) to {downKbps / 1000.0:0.#}↓ / {upKbps / 1000.0:0.#}↑ Mbit/s."
                    : $"Spoofing {targets.Count} device(s) with shaping off.",
                shape ? Theme.Green : Theme.Amber);

            Log(
                shape
                    ? $"Shaping {targets.Count} device(s): {downKbps} kbit/s down, {upKbps} kbit/s up."
                    : $"Spoofing {targets.Count} device(s) with shaping disabled.",
                shape ? Theme.Green : Theme.Amber);

            _timer.Start();
        }
        catch (Exception ex)
        {
            _session = null;
            session.Dispose();
            _running = false;
            SetState("IDLE", Theme.Muted);
            SetRunState("Start failed — see Activity", Theme.Red);
            Log("ERROR: " + ex.Message, Theme.Red);
        }
        finally
        {
            UseWaitCursor = false;
            _busy = false;
            UpdateUiState();
        }
    }

    private void StopSession()
    {
        if (_busy) return;

        _busy = true;
        _timer.Stop();
        UpdateUiState();
        SetRunState("Restoring ARP mappings ...", Theme.Muted);

        var session = _session;
        _session = null;

        try
        {
            session?.Stop();
        }
        catch (Exception ex)
        {
            Log("ERROR while stopping: " + ex.Message, Theme.Red);
        }
        finally
        {
            session?.Dispose();
            _running = false;
            _busy = false;
            _trafficCheckDone = false;
            ResetLive();
            SetState("IDLE", Theme.Muted);
            SetRunState("Stopped. ARP restored.", Theme.Muted);
            UpdateUiState();
        }
    }

    /// <summary>
    /// Starts an observe-only pass: ARP is redirected through this PC so traffic
    /// can be inspected, but no rate limit is applied. Useful to reveal device
    /// types from live User-Agent / TLS SNI / Host headers without shaping.
    /// </summary>
    private void StartIdentify()
    {
        if (_observing)
        {
            StopIdentify(auto: false);
            return;
        }

        if (_busy || _running) return;

        if (!_elevated)
        {
            SetRunState("Restart as administrator first.", Theme.Amber);
            return;
        }

        _grid.EndEdit();

        var adapter = _selectedAdapter;
        var gateway = _gatewayHost;
        if (adapter is null)
        {
            SetRunState("No adapter selected.", Theme.Amber);
            return;
        }
        if (_hosts.Count == 0)
        {
            SetRunState("Scan your LAN first.", Theme.Amber);
            return;
        }
        if (gateway is null)
        {
            SetRunState("Gateway not found — scan again.", Theme.Amber);
            return;
        }

        IReadOnlyList<Host> targets = SelectedHosts();
        if (targets.Count == 0)
        {
            var all = new List<Host>();
            foreach (DataGridViewRow row in _grid.Rows)
                if (row.Tag is Host host) all.Add(host);
            targets = all;
        }
        if (targets.Count == 0)
        {
            SetRunState("Select at least one device to identify.", Theme.Amber);
            return;
        }

        _busy = true;
        UpdateUiState();
        SetRunState("Starting passive identification ...", Theme.Muted);
        UseWaitCursor = true;

        var session = new ShapingSession(
            adapter,
            gateway,
            targets,
            0,
            0,
            noShape: true,
            message => Log(message),
            observeTraffic: true);

        try
        {
            session.Start();
            _session = session;
            _observing = true;
            _observeTargets = targets;
            _observeCount = targets.Count;
            _identifyDeadline = DateTime.UtcNow.AddSeconds(IdentifySeconds);
            _passiveSeen.Clear();

            SetState("IDENTIFYING", Theme.Amber);
            SetRunState(
                $"Watching {targets.Count} device(s) for {IdentifySeconds}s without limiting them. " +
                "Open a browser or app on the device to reveal its type.",
                Theme.Amber);
            Log(
                $"Passive identification started for {targets.Count} device(s) ({IdentifySeconds}s). " +
                "No traffic is being limited. Open a website, app or video on the device.",
                Theme.Muted);

            _timer.Start();
        }
        catch (Exception ex)
        {
            _session = null;
            session.Dispose();
            _observing = false;
            _observeTargets = Array.Empty<Host>();
            SetState("IDLE", Theme.Muted);
            SetRunState("Identify failed — see Activity", Theme.Red);
            Log("ERROR: " + ex.Message, Theme.Red);
        }
        finally
        {
            UseWaitCursor = false;
            _busy = false;
            UpdateUiState();
        }
    }

    private void StopIdentify(bool auto)
    {
        if (_busy || !_observing) return;

        _busy = true;
        _timer.Stop();
        UpdateUiState();
        SetRunState("Restoring ARP mappings ...", Theme.Muted);

        var session = _session;
        _session = null;
        var targets = _observeTargets;

        try
        {
            session?.Stop();
        }
        catch (Exception ex)
        {
            Log("ERROR while stopping: " + ex.Message, Theme.Red);
        }
        finally
        {
            session?.Dispose();

            int typed = 0;
            foreach (Host host in targets)
            {
                if (_types.TryGetValue(Lan.Key(host.Ip), out TypeEntry entry) && entry.Info.IsKnown)
                    typed++;
            }

            _observing = false;
            _busy = false;
            _observeTargets = Array.Empty<Host>();
            _observeCount = 0;
            _trafficCheckDone = false;
            ResetLive();
            SetState("IDLE", Theme.Muted);
            SetRunState(
                auto ? "Identification finished. ARP restored." : "Identification stopped. ARP restored.",
                Theme.Muted);
            Log(
                $"Passive identification {(auto ? "finished" : "stopped")}: " +
                $"{typed} of {targets.Count} device(s) have a type. ARP restored.",
                Theme.Muted);
            UpdateUiState();
        }
    }

    private async Task RunGamePingAsync()
    {
        if (_pinging) return;
        if (_gameBox.SelectedItem is not GamePreset preset) return;

        _pingCts?.Cancel();
        _pingCts?.Dispose();

        var cts = new CancellationTokenSource();
        _pingCts = cts;
        _pinging = true;
        _pingSummary.Text = $"{preset.Name}: warming HTTPS connections ...";
        _pingBoard.BeginTest(preset);
        UpdateUiState();

        _pingService ??= new GamePingService();
        var progress = new Progress<GamePingResult>(_pingBoard.Apply);

        try
        {
            IReadOnlyList<GamePingResult> results = await _pingService
                .TestAsync(preset, progress, cts.Token);

            if (cts.IsCancellationRequested || IsDisposed) return;

            _pingBoard.SetResults(preset, results);
            GamePingResult? best = results
                .Where(result => result.MinMs is not null)
                .OrderBy(result => result.MinMs)
                .FirstOrDefault();

            if (best is null)
            {
                _pingSummary.Text = $"{preset.Name}: no region answered. Check your connection.";
                Log($"Game ping ({preset.Name}) got no reply from any region.", Theme.Amber);
            }
            else
            {
                _pingSummary.Text =
                    $"{preset.Name}: best {best.Region.Label} {best.MinMs:0} ms · " +
                    $"jitter {best.JitterMs:0} ms";
                Log(
                    $"Game ping ({preset.Name}): best {best.Region.Label} at {best.MinMs:0} ms " +
                    $"(HTTPS proxy, not in-game ping).",
                    Theme.Muted);
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
                _pingSummary.Text = "Game ping cancelled.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _pingSummary.Text = "Game ping failed — see Activity.";
                Log("ERROR running game ping: " + ex.Message, Theme.Red);
            }
        }
        finally
        {
            if (ReferenceEquals(_pingCts, cts))
                _pingCts = null;
            cts.Dispose();

            _pinging = false;
            if (!IsDisposed)
            {
                _pingButton.Text = "Run test";
                UpdateUiState();
            }
        }
    }

    private void CancelGamePing()
    {
        var cts = _pingCts;
        _pingCts = null;
        if (cts is null) return;

        try { cts.Cancel(); } catch (ObjectDisposedException) { /* already finished */ }
    }

    private void ResetLive()
    {
        _totalValue.Text = "0.00";
        _queueValue.Text = "0";
        _droppedValue.Text = "0";
        _uptimeValue.Text = "00:00:00";
        _spark.Clear();

        foreach (DataGridViewRow row in _grid.Rows)
        {
            row.Cells[ColDown].Value = "—";
            row.Cells[ColUp].Value = "—";
        }

        UpdateDeviceCount();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var session = _session;
        if (session is null) return;

        try
        {
            var status = session.ReadStatus();
            ApplyPassiveFingerprints(status.Fingerprints);

            if (_observing)
            {
                TimeSpan remaining = _identifyDeadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    StopIdentify(auto: true);
                    return;
                }

                int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
                _identifyButton.Text = $"Stop ({seconds}s)";
                SetRunState(
                    $"Watching {_observeCount} device(s) · {seconds}s left · " +
                    "open a website, app or video on the device to reveal its type.",
                    Theme.Amber);
                return;
            }

            _totalValue.Text = status.TotalMbps.ToString("0.00");
            _spark.Push(status.TotalMbps);
            _queueValue.Text = status.QueueDepth.ToString("N0");
            _droppedValue.Text = status.Dropped.ToString("N0");
            _uptimeValue.Text =
                $"{(int)status.Elapsed.TotalHours:00}:{status.Elapsed.Minutes:00}:{status.Elapsed.Seconds:00}";

            if (!_trafficCheckDone && status.Elapsed.TotalSeconds >= 5)
            {
                _trafficCheckDone = true;

                if (status.Matched > 0)
                {
                    Log(
                        $"Traffic confirmed: {status.Matched:N0} packet(s) from/to the selected device(s) seen.",
                        Theme.Muted);
                }
                else
                {
                    Log(
                        $"No traffic from the selected device(s) yet ({status.Captured:N0} forwarded packets seen). " +
                        "Open a video, download, or browse on that device to verify the limit.",
                        Theme.Amber);
                }

                if (status.SendErrors > 0)
                    Log($"Warning: {status.SendErrors:N0} packet(s) could not be re-injected.", Theme.Red);

                if (status.RedirectsBlocked > 0)
                    Log(
                        $"Suppressed {status.RedirectsBlocked:N0} ICMP redirect(s) so devices stay routed through this PC.",
                        Theme.Muted);
            }

            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.Tag is not Host host) continue;
                uint key = Lan.Key(host.Ip);

                if (!status.Targets.TryGetValue(key, out var rate))
                {
                    row.Cells[ColDown].Value = "—";
                    row.Cells[ColUp].Value = "—";
                    continue;
                }

                row.Cells[ColDown].Value = rate.DownMbps.ToString("0.00");
                row.Cells[ColUp].Value = rate.UpMbps.ToString("0.00");
            }
        }
        catch (Exception ex)
        {
            _timer.Stop();
            Log("ERROR reading status: " + ex.Message, Theme.Red);
        }
    }

    private void UpdateUiState()
    {
        bool idle = !_busy && !_running && !_observing;

        _adapterBox.Enabled = idle;
        _scanButton.Enabled = _elevated && idle && _adapters.Count > 0;
        _scanButton.Text = _scanning ? "Scanning ..." : "Scan LAN";

        _grid.ReadOnly = _running || _observing || _busy;
        _grid.Enabled = !_busy;

        _shapeToggle.Enabled = idle;
        _downRate.Enabled = idle && _shapeToggle.Checked;
        _upRate.Enabled = idle && _shapeToggle.Checked;
        _selectAll.Enabled = idle;
        _selectNone.Enabled = idle;

        _identifyButton.Enabled = _elevated && !_busy && !_running && !_scanning && _grid.Rows.Count > 0;
        _identifyButton.Text = _observing ? "Stop identifying" : "Identify types";
        _identifyButton.FillColor = _observing ? Theme.Red : Theme.AccentSoft;
        _identifyButton.HoverColor = _observing ? Color.FromArgb(252, 165, 165) : Theme.SurfaceHover;
        _identifyButton.TextColor = _observing ? Color.White : Theme.PlumInk;
        _identifyButton.Invalidate();

        _gameBox.Enabled = !_pinging;
        _pingButton.Enabled = !_pinging;
        _pingButton.Text = _pinging ? "Testing ..." : "Run test";

        _startButton.Enabled = _elevated && !_busy && !_observing && _adapters.Count > 0;
        _startButton.Text = _running ? "Stop shaping" : "Start shaping";
        _startButton.FillColor = _running ? Theme.Red : Theme.Accent;
        _startButton.HoverColor = _running ? Color.FromArgb(252, 165, 165) : Theme.AccentHover;
        _startButton.TextColor = _running ? Color.White : Theme.AccentInk;
        _startButton.Invalidate();

        _elevateLink.Visible = !_elevated && _adapters.Count > 0;
    }

    private void SetState(string text, Color color)
    {
        Color fill = color == Theme.Green
            ? Theme.GreenSoft
            : color == Theme.Red
                ? Theme.RedSoft
                : color == Theme.Amber
                    ? Theme.AmberSoft
                    : Theme.SurfaceAlt;

        _stateBadge.SetState(text, fill, color);
    }

    private void SetRunState(string text, Color color)
    {
        _runState.Text = text;
        _runState.ForeColor = color;
    }

    private void ShowEmptyHint(string text)
    {
        _emptyHint.Text = text;
        _emptyHint.Visible = true;
        _grid.Visible = false;
    }

    private void PaintCheckCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != _grid.Columns[ColSelect].Index) return;

        e.PaintBackground(e.CellBounds, true);

        bool isChecked = _grid.Rows[e.RowIndex].Cells[ColSelect].Value is true;
        bool readOnly = _grid.ReadOnly || _grid.Rows[e.RowIndex].Cells[ColSelect].ReadOnly;
        var graphics = e.Graphics;
        if (graphics is null) return;

        const int size = 20;
        var box = new Rectangle(
            e.CellBounds.X + (e.CellBounds.Width - size) / 2,
            e.CellBounds.Y + (e.CellBounds.Height - size) / 2,
            size,
            size);

        var previous = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using (var path = Theme.RoundRect(box, 5))
        {
            if (isChecked)
            {
                using var fill = new SolidBrush(readOnly ? Theme.Border : Theme.Accent);
                graphics.FillPath(fill, path);

                using var check = new Pen(Theme.AccentInk, 2.2f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round,
                };
                graphics.DrawLines(check, new[]
                {
                    new Point(box.X + 5, box.Y + 10),
                    new Point(box.X + 9, box.Y + 14),
                    new Point(box.X + 15, box.Y + 6),
                });
            }
            else
            {
                using var outline = new Pen(readOnly ? Theme.Border : Theme.Muted, 1.4f);
                graphics.DrawPath(outline, path);
            }
        }

        graphics.SmoothingMode = previous;
        e.Handled = true;
    }

    private void PaintIconCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != _grid.Columns[ColIcon].Index) return;

        e.PaintBackground(e.CellBounds, true);

        if (e.Graphics is not null && _grid.Rows[e.RowIndex].Tag is Host host)
        {
            uint key = Lan.Key(host.Ip);
            DeviceCategory category = _types.TryGetValue(key, out TypeEntry entry)
                ? entry.Info.Category
                : DeviceCategory.Unknown;
            DeviceIcons.Paint(e.Graphics, e.CellBounds, category);
        }

        e.Handled = true;
    }

    private void Log(string message, Color? color = null)
    {
        if (InvokeRequired)
        {
            if (!IsDisposed && !_closing)
            {
                try { BeginInvoke(() => Log(message, color)); } catch (InvalidOperationException) { }
            }
            return;
        }

        if (_log.IsDisposed) return;

        _log.SelectionStart = _log.TextLength;
        _log.SelectionLength = 0;
        _log.SelectionColor = color ?? Theme.Muted;
        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        _log.SelectionColor = _log.ForeColor;
        _log.ScrollToCaret();

        if (_log.TextLength > 60_000)
        {
            _log.Select(0, 20_000);
            _log.SelectedText = string.Empty;
        }
    }

    private void RestartElevated()
    {
        try
        {
            var process = new ProcessStartInfo
            {
                FileName = Application.ExecutablePath,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            };
            Process.Start(process);
            _closing = true;
            Close();
        }
        catch (Win32Exception)
        {
            Log("Elevation was cancelled.", Theme.Amber);
        }
        catch (Exception ex)
        {
            Log("Could not restart elevated: " + ex.Message, Theme.Red);
        }
    }

    private void OpenHelp()
    {
        string? document = FindDoc("INSTALL.md");
        if (document is null)
        {
            Log("INSTALL.md was not found next to the app.", Theme.Amber);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(document) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log("Could not open INSTALL.md: " + ex.Message, Theme.Red);
        }
    }

    private static string? FindDoc(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && directory is not null; i++, directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F5)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            _ = ScanAsync();
        }
        else if (e.Control && e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            StartOrStop();
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        _closing = true;
        _timer.Stop();
        CancelNameLookup();
        CancelGamePing();

        try { _session?.Stop(); } catch { /* best effort */ }
        _session?.Dispose();
        _session = null;

        _pingService?.Dispose();
        _pingService = null;
    }

    private static string FormatMac(PhysicalAddress mac) =>
        string.Join(":", mac.GetAddressBytes().Select(b => b.ToString("X2")));

    private readonly record struct TypeEntry(DeviceTypeInfo Info, int Priority);
}
