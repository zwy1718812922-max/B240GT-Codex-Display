using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text;

namespace B240GTControl;

internal static class DashboardControlWindow
{
    private const string ControlMutexName = "Local\\B240GT-Codex-Control-Center";

    public static void Run(bool enforceSingleInstance = true, bool openCalibration = false)
    {
        using var mutex = new Mutex(true, ControlMutexName, out var createdNew);
        if (enforceSingleInstance && !createdNew)
            return;

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new DashboardControlForm(openCalibration));
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw failure;
    }
}

internal sealed partial class DashboardControlForm : Form
{
    private const string TaskName = DashboardLogon.TaskName;
    private const int InspectorContentWidth = 400;
    private const int InspectorControlWidth = 390;
    private static readonly Color WindowBackground = Color.FromArgb(10, 12, 17);
    private static readonly Color CardBackground = Color.FromArgb(20, 23, 31);
    private static readonly Color ElevatedSurface = Color.FromArgb(29, 33, 44);
    private static readonly Color MutedText = Color.FromArgb(157, 166, 184);
    private static readonly Color Cyan = Color.FromArgb(89, 200, 250);
    private static readonly Color Green = Color.FromArgb(73, 214, 146);
    private static readonly Color Red = Color.FromArgb(255, 105, 120);
    private static readonly Color Violet = Color.FromArgb(112, 127, 255);

    private readonly DashboardSettingsStore _settingsStore = new();
    private readonly CustomThemeStore _customThemes = new();
    private readonly DashboardRuntimeStatusStore _runtimeStore = new();
    private readonly CodexSnapshotStore _snapshotStore = new();
    private readonly DashboardRenderer _renderer = new();
    private readonly CodexDataReader _codex = new();
    private readonly CodexPetSelectionReader _petSelection = new();
    private readonly SystemMetricsCollector _system = new();
    private readonly ModernThemeList _themeList = new();
    private readonly PictureBox _preview = new();
    private readonly Label _description = new();
    private readonly StatusBanner _toastStatus = new();
    private readonly Label _headerStatus = new();
    private readonly Label _deviceStatus = new();
    private readonly Label _serviceStatus = new();
    private readonly Label _codexStatus = new();
    private readonly Label _activePet = new();
    private readonly Label _petPosition = new();
    private Label _previewHint = new();
    private Label _previewLegend = new();
    private readonly ModernToggle _autoStart = new();
    private readonly ModernToggle _showPet = new();
    private readonly ModernToggle _followCodexPet = new();
    private readonly ModernComboBox _petSelector = new();
    private readonly ModernSlider _petScale = new();
    private readonly Label _petScaleLabel = new();
    private readonly ModernComboBox _petSceneSelector = new();
    private readonly ModernComboBox _petActionSelector = new();
    private readonly ModernSlider _petActionSpeed = new();
    private readonly ModernSlider _petLowQuotaThreshold = new();
    private readonly Label _petActivityStatus = new();
    private readonly Label _petActionSpeedLabel = new();
    private readonly Label _petLowQuotaLabel = new();
    private readonly Panel _workspaceHost = new();
    private readonly Label _workspaceTitle = new();
    private readonly Label _workspaceSubtitle = new();
    private readonly NavigationButton _overviewNavigation = new();
    private readonly NavigationButton _themeNavigation = new();
    private readonly NavigationButton _petNavigation = new();
    private readonly NavigationButton _systemNavigation = new();
    private readonly Dictionary<WorkspacePage, Control> _workspacePages = [];
    private Label _overviewQuotaTitle = new();
    private readonly Label _overviewQuota = new();
    private readonly Label _overviewReset = new();
    private readonly Label _overviewTask = new();
    private readonly Label _overviewPet = new();
    private readonly Label _overviewSystem = new();
    private readonly MetricProgressBar _overviewQuotaBar = new();
    private readonly RoundedButton _deleteTheme = new();
    private readonly RoundedButton _startButton = new();
    private readonly RoundedButton _stopButton = new();
    private readonly RoundedButton _restartButton = new();
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _healthTimer = new() { Interval = 1000 };
    private readonly Stopwatch _animation = Stopwatch.StartNew();
    private readonly ToolTip _toolTip = new();
    private readonly System.Drawing.Bitmap[] _previewFrames =
    [
        new(480, 480, System.Drawing.Imaging.PixelFormat.Format24bppRgb),
        new(480, 480, System.Drawing.Imaging.PixelFormat.Format24bppRgb)
    ];

    private DashboardSettings _currentSettings;
    private CodexSnapshot? _snapshot;
    private SystemMetrics? _metrics;
    private DateTimeOffset _lastDataRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _lastPetCatalogRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _lastPreviewRenderAt = DateTimeOffset.MinValue;
    private string _resolvedPetId = "codex";
    private string _petCatalogSignature = "";
    private bool _updatingControls;
    private bool _rendering;
    private bool _closing;
    private bool _draggingPet;
    private bool _resizingPet;
    private Point _petDragOffset;
    private Point _petResizeAnchor;
    private double _petResizeReferenceDistance;
    private int _petResizeStartScale;
    private int _previewFrameIndex = -1;
    private DashboardRuntimeStatus? _latestRuntimeStatus;
    private WorkspacePage _activeWorkspacePage = WorkspacePage.Overview;

    private enum WorkspacePage
    {
        Overview,
        Themes,
        Pet,
        Calibration,
        System
    }

    private sealed record ThemeChoice(
        string Name, DashboardTheme Theme, string Description,
        string? CustomFile = null, CustomThemeDocument? CustomDocument = null)
    {
        public override string ToString() => Name;
    }

    private sealed record ProcessResult(int ExitCode, string Output, bool TimedOut)
    {
        public bool Success => !TimedOut && ExitCode == 0;
    }

    private static readonly ThemeChoice[] BuiltInThemes = BuiltInThemeCatalog.All
        .Select(t => new ThemeChoice(t.Name, t.Theme, t.Description)).ToArray();

    public DashboardControlForm(bool openCalibration = false)
    {
        _currentSettings = _settingsStore.Load();
        _snapshot = _codex.ReadCachedQuota();
        _resolvedPetId = _currentSettings.FollowCodexPet ? _petSelection.ReadSelectedAvatarId() : _currentSettings.PetAvatarId;
        _metrics = _system.Sample();
        Text = "B240GT Codex 显示控制中心";
        ClientSize = new Size(1340, 800);
        MinimumSize = new Size(1280, 760);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = WindowBackground;
        ForeColor = Color.White;
        Font = new Font("Segoe UI Variable Text", 10F);
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;
        DoubleBuffered = true;

        BuildLayout();
        LoadSettingsIntoControls();
        ReloadThemeList();
        BindEvents();
        if (openCalibration) SwitchWorkspacePage(WorkspacePage.Calibration);

        Shown += async (_, _) =>
        {
            await RefreshAutoStartAsync();
            RefreshHealthStatus();
            _previewTimer.Start();
            _healthTimer.Start();
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            BackColor = WindowBackground,
            ColumnCount = 2,
            RowCount = 2
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var sidebar = BuildSidebar();
        sidebar.Margin = new Padding(0, 0, 12, 0);
        root.Controls.Add(sidebar, 0, 0);
        root.SetRowSpan(sidebar, 2);

        var header = BuildHeader();
        header.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(header, 1, 0);

        var workspace = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = WindowBackground,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 568));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(workspace, 1, 1);

        var preview = BuildPreviewCard();
        preview.Margin = new Padding(0, 0, 12, 0);
        workspace.Controls.Add(preview, 0, 0);

        _workspaceHost.Dock = DockStyle.Fill;
        _workspaceHost.BackColor = WindowBackground;
        _workspaceHost.Margin = Padding.Empty;
        workspace.Controls.Add(_workspaceHost, 1, 0);

        _workspacePages[WorkspacePage.Overview] = BuildOverviewCard();
        _workspacePages[WorkspacePage.Themes] = BuildThemeCard();
        _workspacePages[WorkspacePage.Pet] = BuildSettingsCard();
        _workspacePages[WorkspacePage.System] = BuildSystemCard();
        _workspacePages[WorkspacePage.Calibration] = BuildCalibrationCard();
        foreach (var page in _workspacePages.Values)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _workspaceHost.Controls.Add(page);
        }
        SwitchWorkspacePage(WorkspacePage.Overview);
    }

    private Control BuildHeader()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = WindowBackground };
        _workspaceTitle.Location = new Point(8, 4);
        _workspaceTitle.Size = new Size(420, 34);
        _workspaceTitle.Font = new Font("Segoe UI Variable Display", 20F, FontStyle.Bold);
        _workspaceTitle.ForeColor = Color.White;
        _workspaceTitle.BackColor = Color.Transparent;
        panel.Controls.Add(_workspaceTitle);
        _workspaceSubtitle.Location = new Point(9, 39);
        _workspaceSubtitle.Size = new Size(560, 23);
        _workspaceSubtitle.Font = new Font("Segoe UI Variable Text", 8.8F);
        _workspaceSubtitle.ForeColor = MutedText;
        _workspaceSubtitle.BackColor = Color.Transparent;
        panel.Controls.Add(_workspaceSubtitle);

        var statusWrapper = new Panel
        {
            Dock = DockStyle.Right,
            Width = 430,
            BackColor = WindowBackground
        };
        var statusSurface = new RoundedPanel
        {
            Location = new Point(10, 10),
            Size = new Size(420, 40),
            CornerRadius = 20,
            PanelColor = Color.FromArgb(20, 23, 31),
            BorderColor = Color.FromArgb(25, 255, 255, 255)
        };
        _headerStatus.TextAlign = ContentAlignment.MiddleCenter;
        _headerStatus.ForeColor = Color.FromArgb(190, 201, 220);
        _headerStatus.Dock = DockStyle.Fill;
        _headerStatus.Padding = new Padding(12, 0, 12, 0);
        _headerStatus.Text = "正在读取运行状态…";
        statusSurface.Controls.Add(_headerStatus);
        statusWrapper.Controls.Add(statusSurface);
        panel.Controls.Add(statusWrapper);
        return panel;
    }

    private Control BuildSidebar()
    {
        var card = NewCard();
        card.PanelColor = Color.FromArgb(15, 17, 23);
        card.BorderColor = Color.FromArgb(20, 255, 255, 255);
        card.CornerRadius = 22;

        var iconSurface = new RoundedPanel
        {
            Location = new Point(16, 16),
            Size = new Size(42, 42),
            CornerRadius = 13,
            PanelColor = Color.FromArgb(27, 31, 43),
            BorderColor = Color.FromArgb(38, 112, 127, 255)
        };
        iconSurface.Controls.Add(new PictureBox
        {
            Location = new Point(7, 7),
            Size = new Size(28, 28),
            BackColor = Color.Transparent,
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = Icon?.ToBitmap()
        });
        card.Controls.Add(iconSurface);
        card.Controls.Add(MakeLabel("Codex Display", 13F, FontStyle.Bold, 68, 17, 130, 25));
        var device = MakeLabel("B240GT  ·  LIVE", 8F, FontStyle.Regular, 69, 41, 125, 20);
        device.ForeColor = MutedText;
        card.Controls.Add(device);

        var section = MakeLabel("工作区", 8F, FontStyle.Bold, 18, 88, 120, 20);
        section.ForeColor = Color.FromArgb(118, 127, 145);
        card.Controls.Add(section);
        ConfigureNavigationButton(_overviewNavigation, "概览", "⌂", 112, WorkspacePage.Overview);
        ConfigureNavigationButton(_themeNavigation, "主题", "◈", 160, WorkspacePage.Themes);
        ConfigureNavigationButton(_petNavigation, "宠物", "●", 208, WorkspacePage.Pet);
        ConfigureNavigationButton(_calibrationNavigation, "色彩校准", "◐", 256, WorkspacePage.Calibration);
        ConfigureNavigationButton(_systemNavigation, "系统", "⚙", 304, WorkspacePage.System);
        card.Controls.Add(_overviewNavigation);
        card.Controls.Add(_themeNavigation);
        card.Controls.Add(_petNavigation);
        card.Controls.Add(_systemNavigation);
        card.Controls.Add(_calibrationNavigation);

        var hint = MakeLabel("色彩校准需点击保存", 8.2F, FontStyle.Regular, 18, 366, 176, 22);
        hint.ForeColor = MutedText;
        card.Controls.Add(hint);

        _toastStatus.Location = new Point(14, 580);
        _toastStatus.Size = new Size(180, 46);
        _toastStatus.ForeColor = MutedText;
        _toastStatus.Text = "控制中心已就绪";
        _toastStatus.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        card.Controls.Add(_toastStatus);
        var version = MakeLabel($"v{AppPaths.Version}", 8F, FontStyle.Regular, 18, 636, 176, 20);
        version.ForeColor = Color.FromArgb(105, 114, 132);
        version.TextAlign = ContentAlignment.MiddleCenter;
        version.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        card.Controls.Add(version);
        card.Resize += (_, _) =>
        {
            _toastStatus.Top = Math.Max(365, card.ClientSize.Height - 82);
            version.Top = card.ClientSize.Height - 30;
        };
        return card;
    }

    private void ConfigureNavigationButton(
        NavigationButton button, string text, string glyph, int y, WorkspacePage page)
    {
        button.Text = text;
        button.Glyph = glyph;
        button.Location = new Point(12, y);
        button.Size = new Size(184, 42);
        button.Font = new Font("Segoe UI Variable Text", 10F, FontStyle.Regular);
        button.AccentColor = Violet;
        button.AccessibleName = $"{text}页面";
        button.Click += (_, _) => SwitchWorkspacePage(page);
    }

    private void SwitchWorkspacePage(WorkspacePage page)
    {
        if (_activeWorkspacePage == WorkspacePage.Calibration && page != WorkspacePage.Calibration)
            EndCalibrationPreview();
        if (_activeWorkspacePage != WorkspacePage.Calibration && page == WorkspacePage.Calibration)
            BeginCalibration();
        _activeWorkspacePage = page;
        foreach (var (candidate, control) in _workspacePages)
        {
            control.Visible = candidate == page;
            if (candidate == page)
                control.BringToFront();
        }
        _overviewNavigation.Selected = page == WorkspacePage.Overview;
        _themeNavigation.Selected = page == WorkspacePage.Themes;
        _petNavigation.Selected = page == WorkspacePage.Pet;
        _systemNavigation.Selected = page == WorkspacePage.System;
        _calibrationNavigation.Selected = page == WorkspacePage.Calibration;
        _previewHint.Text = page == WorkspacePage.Calibration ? "色彩调整 · 原图 / 校正对照" : "拖动移动 · 对角手柄缩放";
        _previewLegend.Text = page == WorkspacePage.Calibration ? "滑杆调节同步实屏 · 保存后长期生效" : "LIVE  ·  动态预览 · 数据持续同步";

        (_workspaceTitle.Text, _workspaceSubtitle.Text) = page switch
        {
            WorkspacePage.Overview => ("概览", "当前额度、任务、宠物与设备状态"),
            WorkspacePage.Themes => ("主题", "选择样式并立即应用到 480 × 480 水冷屏"),
            WorkspacePage.Pet => ("宠物", "调整角色、位置、大小以及任务状态动作"),
            WorkspacePage.System => ("系统", "后台服务、设备连接与诊断工具"),
            WorkspacePage.Calibration => ("色彩校准", "拖动同步预览与实屏 · 以水冷屏实际观感为准"),
            _ => ("Codex Display", "Valkyrie B240-GT")
        };
    }

    private Control BuildThemeCard()
    {
        var card = NewCard();
        var header = MakeLabel("主题库", 14F, FontStyle.Bold, 18, 14, 130, 30);
        card.Controls.Add(header);
        var subtitle = MakeLabel("选择预览，双击应用", 8.5F, FontStyle.Regular, 19, 42, 150, 22);
        subtitle.ForeColor = MutedText;
        card.Controls.Add(subtitle);

        var import = MakeButton("＋ 导入", 154, 15, 82, 34, Violet);
        import.CornerRadius = 17;
        import.Click += (_, _) => ImportTheme();
        card.Controls.Add(import);

        ConfigureButton(_deleteTheme, "移除", 242, 15, 78, 34, ElevatedSurface);
        _deleteTheme.CornerRadius = 17;
        _deleteTheme.ButtonTextColor = Red;
        _deleteTheme.Enabled = false;
        _deleteTheme.Click += (_, _) => DeleteTheme();
        card.Controls.Add(_deleteTheme);

        _themeList.Location = new Point(14, 72);
        _themeList.Size = new Size(306, 478);
        _themeList.AccessibleName = "显示主题";
        _themeList.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _themeList.Font = new Font("Segoe UI Variable Text", 10.2F);
        card.Controls.Add(_themeList);

        _description.Location = new Point(20, 556);
        _description.Size = new Size(298, 48);
        _description.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _description.ForeColor = MutedText;
        _description.AutoEllipsis = true;
        card.Controls.Add(_description);

        var note = MakeLabel("双击立即显示到水冷屏", 8.8F, FontStyle.Bold, 20, 614, 298, 24);
        note.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        note.ForeColor = Cyan;
        note.TextAlign = ContentAlignment.MiddleCenter;
        card.Controls.Add(note);

        card.Resize += (_, _) =>
        {
            import.Left = Math.Max(154, card.ClientSize.Width - 178);
            _deleteTheme.Left = Math.Max(242, card.ClientSize.Width - 88);
            _themeList.Width = Math.Max(280, card.ClientSize.Width - 28);
            note.Top = Math.Max(570, card.ClientSize.Height - 38);
            _description.Top = note.Top - 58;
            _themeList.Height = Math.Max(280, _description.Top - _themeList.Top - 10);
            _description.Width = Math.Max(270, card.ClientSize.Width - 40);
            note.Width = Math.Max(270, card.ClientSize.Width - 40);
        };
        return card;
    }

    private Control BuildPreviewCard()
    {
        var card = NewCard();
        card.Controls.Add(MakeLabel("水冷屏", 15F, FontStyle.Bold, 24, 14, 180, 30));
        var subheading = MakeLabel("480 × 480  实时预览", 8.8F, FontStyle.Regular, 25, 41, 220, 22);
        subheading.ForeColor = MutedText;
        card.Controls.Add(subheading);
        var hint = MakeLabel("拖动移动 · 对角手柄缩放", 8.8F, FontStyle.Regular, 282, 20, 246, 26);
        _previewHint = hint;
        hint.ForeColor = MutedText;
        hint.TextAlign = ContentAlignment.MiddleRight;
        card.Controls.Add(hint);

        var previewFrame = new RoundedPanel
        {
            Location = new Point(30, 60),
            Size = new Size(496, 496),
            PanelColor = Color.Black,
            BorderColor = Color.FromArgb(45, 255, 255, 255),
            HighlightColor = Color.FromArgb(35, 255, 255, 255),
            CornerRadius = 22
        };
        _preview.Location = new Point(8, 8);
        _preview.Size = new Size(480, 480);
        _preview.SizeMode = PictureBoxSizeMode.Normal;
        _preview.BackColor = Color.Black;
        _preview.TabStop = true;
        _preview.AccessibleName = "480 × 480 水冷屏实时预览，可拖动宠物";
        previewFrame.Controls.Add(_preview);
        card.Controls.Add(previewFrame);

        _petPosition.Location = new Point(25, 564);
        _petPosition.Size = new Size(506, 26);
        _petPosition.ForeColor = MutedText;
        _petPosition.TextAlign = ContentAlignment.MiddleCenter;
        card.Controls.Add(_petPosition);

        var legend = MakeLabel("LIVE  ·  动态预览 · 数据持续同步", 8.3F, FontStyle.Regular, 25, 592, 506, 24);
        _previewLegend = legend;
        legend.ForeColor = Color.FromArgb(124, 136, 158);
        legend.TextAlign = ContentAlignment.MiddleCenter;
        card.Controls.Add(legend);
        return card;
    }

    private Control BuildSettingsCard()
    {
        var card = NewCard();
        var scrollHost = new ModernScrollHost
        {
            Dock = DockStyle.Fill,
            ContentPadding = new Padding(24, 20, 28, 22),
            ThumbColor = Color.FromArgb(82, 93, 114),
            ThumbHoverColor = Violet
        };
        card.Controls.Add(scrollHost);
        var flow = scrollHost.Content;
        flow.BackColor = Color.Transparent;
        flow.Controls.Add(BuildPetSection());
        flow.Controls.Add(BuildPetActionSection());
        return card;
    }

    private Control BuildSystemCard()
    {
        var card = NewCard();
        var scrollHost = new ModernScrollHost
        {
            Dock = DockStyle.Fill,
            ContentPadding = new Padding(24, 20, 28, 22),
            ThumbColor = Color.FromArgb(82, 93, 114),
            ThumbHoverColor = Violet
        };
        card.Controls.Add(scrollHost);
        scrollHost.Content.BackColor = Color.Transparent;
        scrollHost.Content.Controls.Add(BuildServiceSection());
        scrollHost.Content.Controls.Add(BuildFrameSection());
        scrollHost.Content.Controls.Add(BuildDiagnosticsSection());
        return card;
    }

    private Control BuildOverviewCard()
    {
        var card = NewCard();
        var quotaSurface = new RoundedPanel
        {
            Location = new Point(20, 20),
            Size = new Size(390, 154),
            CornerRadius = 18,
            PanelColor = Color.FromArgb(26, 30, 41),
            BorderColor = Color.FromArgb(28, 255, 255, 255)
        };
        var quotaTitle = _overviewQuotaTitle = MakeLabel("额度剩余", 9F, FontStyle.Bold, 18, 14, 190, 23);
        quotaTitle.ForeColor = MutedText;
        quotaSurface.Controls.Add(quotaTitle);
        _overviewQuota.Location = new Point(16, 38);
        _overviewQuota.Size = new Size(230, 58);
        _overviewQuota.Font = new Font("Segoe UI Variable Display", 38F, FontStyle.Bold);
        _overviewQuota.ForeColor = Color.White;
        _overviewQuota.BackColor = Color.Transparent;
        _overviewQuota.Text = "--%";
        quotaSurface.Controls.Add(_overviewQuota);
        _overviewReset.Location = new Point(190, 54);
        _overviewReset.Size = new Size(180, 32);
        _overviewReset.ForeColor = MutedText;
        _overviewReset.TextAlign = ContentAlignment.MiddleRight;
        _overviewReset.BackColor = Color.Transparent;
        quotaSurface.Controls.Add(_overviewReset);
        _overviewQuotaBar.Location = new Point(18, 116);
        _overviewQuotaBar.Size = new Size(354, 8);
        _overviewQuotaBar.FillColor = Cyan;
        quotaSurface.Controls.Add(_overviewQuotaBar);
        card.Controls.Add(quotaSurface);

        var taskSurface = BuildOverviewStatusSurface(
            "任务", _overviewTask, 194, Violet);
        var petSurface = BuildOverviewStatusSurface(
            "宠物", _overviewPet, 262, Green);
        var systemSurface = BuildOverviewStatusSurface(
            "设备", _overviewSystem, 330, Cyan);
        card.Controls.Add(taskSurface);
        card.Controls.Add(petSurface);
        card.Controls.Add(systemSurface);

        var themes = MakeButton("打开主题库", 20, 424, 390, 42, ElevatedSurface);
        themes.ButtonTextColor = Color.White;
        themes.Click += (_, _) => SwitchWorkspacePage(WorkspacePage.Themes);
        card.Controls.Add(themes);
        var pet = MakeButton("设置宠物与动作", 20, 476, 390, 42, Violet);
        pet.Click += (_, _) => SwitchWorkspacePage(WorkspacePage.Pet);
        card.Controls.Add(pet);
        var system = MakeButton("后台服务与诊断", 20, 528, 390, 42, ElevatedSurface);
        system.ButtonTextColor = Color.White;
        system.Click += (_, _) => SwitchWorkspacePage(WorkspacePage.System);
        card.Controls.Add(system);
        var note = MakeLabel(
            "预览始终保留在左侧；右侧只显示当前任务需要的控制。",
            8.5F, FontStyle.Regular, 22, 590, 386, 42);
        note.ForeColor = MutedText;
        note.TextAlign = ContentAlignment.MiddleCenter;
        card.Controls.Add(note);

        card.Resize += (_, _) =>
        {
            var width = Math.Max(300, card.ClientSize.Width - 40);
            quotaSurface.Width = width;
            _overviewReset.Left = Math.Max(150, width - 200);
            _overviewReset.Width = Math.Max(120, width - _overviewReset.Left - 18);
            _overviewQuotaBar.Width = Math.Max(120, width - 36);
            foreach (var surface in new[] { taskSurface, petSurface, systemSurface })
                surface.Width = width;
            themes.Width = width;
            pet.Width = width;
            system.Width = width;
            note.Width = width - 4;
        };
        return card;
    }

    private RoundedPanel BuildOverviewStatusSurface(
        string title, Label value, int y, Color accent)
    {
        var surface = new RoundedPanel
        {
            Location = new Point(20, y),
            Size = new Size(390, 54),
            CornerRadius = 15,
            PanelColor = Color.FromArgb(25, 28, 37),
            BorderColor = Color.FromArgb(22, 255, 255, 255)
        };
        var dot = MakeLabel("●", 8F, FontStyle.Regular, 15, 15, 16, 22);
        dot.ForeColor = accent;
        surface.Controls.Add(dot);
        var heading = MakeLabel(title, 8.5F, FontStyle.Bold, 36, 9, 90, 20);
        heading.ForeColor = MutedText;
        surface.Controls.Add(heading);
        value.Location = new Point(36, 27);
        value.Size = new Size(330, 22);
        value.Font = new Font("Segoe UI Variable Text", 9.5F, FontStyle.Regular);
        value.ForeColor = Color.White;
        value.BackColor = Color.Transparent;
        value.AutoEllipsis = true;
        value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        surface.Controls.Add(value);
        return surface;
    }

    private Control BuildPetSection()
    {
        var panel = NewSection(InspectorContentWidth, 382);
        panel.Controls.Add(MakeLabel("Codex 宠物", 13F, FontStyle.Bold, 0, 0, 250, 30));

        _showPet.Text = "显示宠物";
        ConfigureCheckBox(_showPet, 0, 38, InspectorControlWidth, 28);
        panel.Controls.Add(_showPet);
        _followCodexPet.Text = "自动跟随 Codex 当前选择";
        ConfigureCheckBox(_followCodexPet, 0, 69, InspectorControlWidth, 28);
        panel.Controls.Add(_followCodexPet);

        _activePet.Location = new Point(0, 101);
        _activePet.Size = new Size(InspectorControlWidth, 26);
        _activePet.ForeColor = Green;
        panel.Controls.Add(_activePet);

        _petSelector.Location = new Point(0, 132);
        _petSelector.Size = new Size(InspectorControlWidth, 32);
        _petSelector.SurfaceColor = ElevatedSurface;
        _petSelector.BorderColor = Color.FromArgb(45, 255, 255, 255);
        _petSelector.AccentColor = Violet;
        _petSelector.ForeColor = Color.White;
        _petSelector.DisplayMember = nameof(PetInfo.DisplayName);
        _petSelector.AccessibleName = "宠物选择";
        panel.Controls.Add(_petSelector);

        _petScaleLabel.Location = new Point(0, 174);
        _petScaleLabel.Size = new Size(220, 26);
        _petScaleLabel.ForeColor = MutedText;
        panel.Controls.Add(_petScaleLabel);

        _petScale.Location = new Point(0, 201);
        _petScale.Size = new Size(322, 42);
        _petScale.Minimum = PetCatalog.MinimumScalePercent;
        _petScale.Maximum = PetCatalog.MaximumScalePercent;
        _petScale.TickFrequency = 25;
        _petScale.SmallChange = 5;
        _petScale.LargeChange = 10;
        _petScale.TrackColor = Color.FromArgb(52, 58, 73);
        _petScale.FillColor = Violet;
        _petScale.ThumbColor = Cyan;
        _petScale.AccessibleName = "宠物大小";
        panel.Controls.Add(_petScale);

        var resetScale = MakeButton("100%", 328, 202, 62, 34, ElevatedSurface);
        resetScale.ButtonTextColor = Color.White;
        _toolTip.SetToolTip(resetScale, "恢复宠物默认大小");
        resetScale.Click += (_, _) => SetPetScale(PetCatalog.DefaultScalePercent, true);
        panel.Controls.Add(resetScale);

        var dragHint = MakeLabel("在预览中拖动，或使用位置预设：", 9F, FontStyle.Regular, 0, 246, InspectorControlWidth, 25);
        dragHint.ForeColor = MutedText;
        panel.Controls.Add(dragHint);

        var topLeft = MakeButton("左上", 0, 274, 90, 34, ElevatedSurface);
        topLeft.ButtonTextColor = Color.White;
        topLeft.Click += (_, _) => SetPetPosition(8, 8, true);
        panel.Controls.Add(topLeft);
        var topRight = MakeButton("右上", 100, 274, 90, 34, ElevatedSurface);
        topRight.ButtonTextColor = Color.White;
        topRight.Click += (_, _) => SetPetPosition(
            PetCatalog.CanvasSize - PetCatalog.DisplayWidth(_currentSettings.PetScalePercent) - 8, 8, true);
        panel.Controls.Add(topRight);
        var bottomLeft = MakeButton("左下", 200, 274, 90, 34, ElevatedSurface);
        bottomLeft.ButtonTextColor = Color.White;
        bottomLeft.Click += (_, _) => SetPetPosition(8,
            PetCatalog.CanvasSize - PetCatalog.DisplayHeight(_currentSettings.PetScalePercent) - 8, true);
        panel.Controls.Add(bottomLeft);
        var bottomRight = MakeButton("右下", 300, 274, 90, 34, ElevatedSurface);
        bottomRight.ButtonTextColor = Color.White;
        bottomRight.Click += (_, _) => SetPetPosition(
            PetCatalog.CanvasSize - PetCatalog.DisplayWidth(_currentSettings.PetScalePercent) - 8,
            PetCatalog.CanvasSize - PetCatalog.DisplayHeight(_currentSettings.PetScalePercent) - 8, true);
        panel.Controls.Add(bottomRight);

        var reset = MakeButton("恢复默认位置", 0, 318, InspectorControlWidth, 38, Violet);
        reset.Click += (_, _) => SetPetPosition(PetCatalog.DefaultX, PetCatalog.DefaultY, true);
        panel.Controls.Add(reset);
        return panel;
    }

    private Control BuildPetActionSection()
    {
        var panel = NewSection(InspectorContentWidth, 414);
        panel.Controls.Add(MakeLabel("宠物动作映射", 13F, FontStyle.Bold, 0, 0, 250, 30));

        _petActivityStatus.Location = new Point(0, 34);
        _petActivityStatus.Size = new Size(InspectorControlWidth, 25);
        _petActivityStatus.ForeColor = Green;
        _petActivityStatus.AutoEllipsis = true;
        panel.Controls.Add(_petActivityStatus);

        var sceneLabel = MakeLabel("任务场景", 9F, FontStyle.Regular, 0, 66, 140, 22);
        sceneLabel.ForeColor = MutedText;
        panel.Controls.Add(sceneLabel);
        ConfigurePetCombo(_petSceneSelector, 0, 89, InspectorControlWidth, 32);
        foreach (var scene in PetAnimationCatalog.Scenes)
            _petSceneSelector.Items.Add(scene);
        _petSceneSelector.AccessibleName = "宠物任务场景";
        panel.Controls.Add(_petSceneSelector);

        var actionLabel = MakeLabel("显示动作  ·  选择后自动保存", 9F, FontStyle.Regular, 0, 130, 260, 22);
        actionLabel.ForeColor = MutedText;
        panel.Controls.Add(actionLabel);
        ConfigurePetCombo(_petActionSelector, 0, 153, InspectorControlWidth, 32);
        foreach (var action in PetAnimationCatalog.Actions)
            _petActionSelector.Items.Add(action);
        _petActionSelector.AccessibleName = "场景对应宠物动作";
        panel.Controls.Add(_petActionSelector);

        var preview = MakeButton("在水冷屏预览 6 秒", 0, 196, 232, 38, Cyan);
        preview.ButtonTextColor = Color.FromArgb(5, 25, 38);
        preview.Click += (_, _) => PreviewSelectedPetAction();
        panel.Controls.Add(preview);
        var recommended = MakeButton("恢复推荐", 242, 196, 148, 38,
            ElevatedSurface);
        recommended.ButtonTextColor = Color.White;
        recommended.Click += (_, _) => RestoreRecommendedPetActions();
        panel.Controls.Add(recommended);

        _petActionSpeedLabel.Location = new Point(0, 246);
        _petActionSpeedLabel.Size = new Size(InspectorControlWidth, 24);
        _petActionSpeedLabel.ForeColor = MutedText;
        panel.Controls.Add(_petActionSpeedLabel);
        ConfigurePetSlider(
            _petActionSpeed,
            0, 270,
            PetAnimationCatalog.MinimumSpeedPercent,
            PetAnimationCatalog.MaximumSpeedPercent,
            25);
        _petActionSpeed.Width = InspectorControlWidth;
        _petActionSpeed.AccessibleName = "宠物动作速度";
        panel.Controls.Add(_petActionSpeed);

        _petLowQuotaLabel.Location = new Point(0, 319);
        _petLowQuotaLabel.Size = new Size(InspectorControlWidth, 24);
        _petLowQuotaLabel.ForeColor = MutedText;
        panel.Controls.Add(_petLowQuotaLabel);
        ConfigurePetSlider(
            _petLowQuotaThreshold,
            0, 343,
            PetAnimationCatalog.MinimumLowQuotaThreshold,
            PetAnimationCatalog.MaximumLowQuotaThreshold,
            5);
        _petLowQuotaThreshold.Width = InspectorControlWidth;
        _petLowQuotaThreshold.AccessibleName = "低额度宠物提醒阈值";
        panel.Controls.Add(_petLowQuotaThreshold);

        var note = MakeLabel(
            "低额度动作只在没有任务时触发；设为 0% 可关闭。",
            8.5F, FontStyle.Regular, 0, 389, InspectorControlWidth, 22);
        note.ForeColor = Color.FromArgb(112, 129, 158);
        panel.Controls.Add(note);
        return panel;
    }

    private static void ConfigurePetCombo(
        ModernComboBox combo, int x, int y, int width, int height)
    {
        combo.Location = new Point(x, y);
        combo.Size = new Size(width, height);
        combo.SurfaceColor = ElevatedSurface;
        combo.BorderColor = Color.FromArgb(45, 255, 255, 255);
        combo.AccentColor = Violet;
        combo.ForeColor = Color.White;
    }

    private static void ConfigurePetSlider(
        ModernSlider slider, int x, int y, int minimum, int maximum, int tickFrequency)
    {
        slider.Location = new Point(x, y);
        slider.Size = new Size(300, 42);
        slider.Minimum = minimum;
        slider.Maximum = maximum;
        slider.TickFrequency = tickFrequency;
        slider.SmallChange = tickFrequency;
        slider.LargeChange = Math.Max(tickFrequency, tickFrequency * 2);
        slider.TrackColor = Color.FromArgb(52, 58, 73);
        slider.FillColor = Violet;
        slider.ThumbColor = Cyan;
    }

    private Control BuildServiceSection()
    {
        var panel = NewSection(InspectorContentWidth, 202);
        panel.Controls.Add(MakeLabel("后台服务", 13F, FontStyle.Bold, 0, 0, 250, 30));
        _serviceStatus.Location = new Point(0, 36);
        _serviceStatus.Size = new Size(InspectorControlWidth, 25);
        panel.Controls.Add(_serviceStatus);

        ConfigureButton(_startButton, "启动显示", 0, 70, 124, 38, Violet);
        _startButton.Click += async (_, _) => await RunTaskActionAsync("/Run", "后台显示已启动");
        panel.Controls.Add(_startButton);
        ConfigureButton(_stopButton, "停止", 133, 70, 124, 38, ElevatedSurface);
        _stopButton.ButtonTextColor = Red;
        _stopButton.Click += async (_, _) => await RunTaskActionAsync("/End", "后台显示已停止");
        panel.Controls.Add(_stopButton);
        ConfigureButton(_restartButton, "重新连接", 266, 70, 124, 38, ElevatedSurface);
        _restartButton.ButtonTextColor = Cyan;
        _restartButton.Click += async (_, _) => await RestartTaskAsync();
        panel.Controls.Add(_restartButton);

        _autoStart.Enabled = false;
        _autoStart.Text = "登录 Windows 后自动接管水冷屏";
        ConfigureCheckBox(_autoStart, 0, 124, InspectorControlWidth, 28);
        panel.Controls.Add(_autoStart);
        var serviceHint = MakeLabel("拔插屏幕后后台会自动重连，无需打开本窗口。", 8.5F, FontStyle.Regular, 0, 160, InspectorControlWidth, 34);
        serviceHint.ForeColor = MutedText;
        panel.Controls.Add(serviceHint);
        return panel;
    }

    private Control BuildDiagnosticsSection()
    {
        var panel = NewSection(InspectorContentWidth, 218);
        panel.Controls.Add(MakeLabel("设备与诊断", 13F, FontStyle.Bold, 0, 0, 250, 30));
        _deviceStatus.Location = new Point(0, 36);
        _deviceStatus.Size = new Size(InspectorControlWidth, 24);
        panel.Controls.Add(_deviceStatus);
        _codexStatus.Location = new Point(0, 64);
        _codexStatus.Size = new Size(InspectorControlWidth, 24);
        panel.Controls.Add(_codexStatus);

        var refresh = MakeButton("刷新状态", 0, 102, 124, 36, ElevatedSurface);
        refresh.ButtonTextColor = Color.White;
        refresh.Click += (_, _) => RefreshHealthStatus();
        panel.Controls.Add(refresh);
        var logs = MakeButton("打开日志", 133, 102, 124, 36, ElevatedSurface);
        logs.ButtonTextColor = Color.White;
        logs.Click += (_, _) => OpenLog();
        panel.Controls.Add(logs);
        var copy = MakeButton("复制诊断", 266, 102, 124, 36, ElevatedSurface);
        copy.ButtonTextColor = Color.White;
        copy.Click += (_, _) => CopyDiagnostics();
        panel.Controls.Add(copy);

        var folder = MakeButton("打开程序目录", 0, 148, 190, 36, ElevatedSurface);
        var updates = MakeButton("检查更新", 200, 148, 190, 36, Violet);
        updates.Name = "CheckGitHubUpdate";
        updates.Click += async (_, _) => await CheckForUpdatesAsync(updates);
        panel.Controls.Add(updates);
        folder.Click += (_, _) => OpenFolder(AppPaths.DataFolder);
        panel.Controls.Add(folder);
        var version = MakeLabel($"B240GT Codex Display v{AppPaths.Version}", 8.5F,
            FontStyle.Regular, 0, 190, InspectorControlWidth, 22);
        version.ForeColor = Color.FromArgb(112, 129, 158);
        version.TextAlign = ContentAlignment.MiddleCenter;
        panel.Controls.Add(version);
        return panel;
    }

    private void BindEvents()
    {
        _themeList.SelectedIndexChanged += (_, _) =>
        {
            if (_themeList.SelectedItem is ThemeChoice theme)
                _description.Text = theme.Description + (theme.Theme == DashboardTheme.Custom ? "" : "\n" + WeeklyThemes.AvailabilityText(_snapshot));
            _deleteTheme.Enabled = _themeList.SelectedItem is ThemeChoice { CustomFile: not null };
        };
        _themeList.MouseDoubleClick += async (_, eventArgs) =>
        {
            var index = _themeList.IndexFromPoint(eventArgs.Location);
            if (index == ListBox.NoMatches)
                return;
            _themeList.SelectedIndex = index;
            await ApplyThemeAsync();
        };
        _showPet.CheckedChanged += (_, _) =>
        {
            if (_updatingControls) return;
            SaveSettings(_currentSettings with { ShowPet = _showPet.Checked },
                _showPet.Checked ? "已显示宠物" : "已隐藏宠物");
        };
        _followCodexPet.CheckedChanged += (_, _) =>
        {
            if (_updatingControls) return;
            _petSelector.Enabled = !_followCodexPet.Checked;
            SaveSettings(_currentSettings with { FollowCodexPet = _followCodexPet.Checked },
                _followCodexPet.Checked ? "已开启 Codex 宠物自动跟随" : "已切换为手动选择");
        };
        _petSelector.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingControls || _petSelector.SelectedItem is not PetInfo pet) return;
            _currentSettings = _currentSettings with { PetAvatarId = pet.Id };
            if (!_followCodexPet.Checked)
                SaveSettings(_currentSettings, $"已选择 {pet.DisplayName}");
        };
        _petScale.ValueChanged += (_, _) =>
        {
            if (_updatingControls) return;
            SetPetScale(_petScale.Value, false);
        };
        _petScale.MouseUp += (_, _) =>
            SetPetScale(_petScale.Value, true);
        _petScale.KeyUp += (_, _) =>
            SetPetScale(_petScale.Value, true);
        _petSceneSelector.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingControls)
                return;
            SelectMappedPetAction();
        };
        _petActionSelector.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingControls ||
                _petSceneSelector.SelectedItem is not PetActivityChoice scene ||
                _petActionSelector.SelectedItem is not PetActionChoice action)
                return;
            var mappings = (_currentSettings.PetActions ??
                            PetActionMappings.Recommended).Normalize();
            SaveSettings(
                _currentSettings with { PetActions = mappings.With(scene.Scene, action.Action) },
                $"{scene.DisplayName} 已设为：{action.DisplayName}");
            UpdatePetLabels();
        };
        _petActionSpeed.ValueChanged += (_, _) =>
        {
            if (_updatingControls)
                return;
            SetPetAnimationSpeed(_petActionSpeed.Value, false);
        };
        _petActionSpeed.MouseUp += (_, _) =>
            SetPetAnimationSpeed(_petActionSpeed.Value, true);
        _petActionSpeed.KeyUp += (_, _) =>
            SetPetAnimationSpeed(_petActionSpeed.Value, true);
        _petLowQuotaThreshold.ValueChanged += (_, _) =>
        {
            if (_updatingControls)
                return;
            SetPetLowQuotaThreshold(_petLowQuotaThreshold.Value, false);
        };
        _petLowQuotaThreshold.MouseUp += (_, _) =>
            SetPetLowQuotaThreshold(_petLowQuotaThreshold.Value, true);
        _petLowQuotaThreshold.KeyUp += (_, _) =>
            SetPetLowQuotaThreshold(_petLowQuotaThreshold.Value, true);
        _autoStart.CheckedChanged += async (_, _) =>
        {
            if (_updatingControls) return;
            await SetAutoStartAsync(_autoStart.Checked);
        };
        _preview.MouseDown += PreviewMouseDown;
        _preview.MouseMove += PreviewMouseMove;
        _preview.MouseUp += PreviewMouseUp;
        _preview.MouseLeave += (_, _) =>
        {
            if (!_draggingPet && !_resizingPet)
                _preview.Cursor = Cursors.Default;
        };
        _preview.Paint += PreviewPaint;
        _previewTimer.Tick += PreviewTimerTick;
        _healthTimer.Tick += (_, _) => RefreshHealthStatus();
        FormClosing += (_, _) =>
        {
            _closing = true;
            _previewTimer.Stop();
            _healthTimer.Stop();
            EndCalibrationPreview();
        };
    }

    private void LoadSettingsIntoControls()
    {
        _updatingControls = true;
        try
        {
            RefreshPetChoices(true);
            _frameRate.SelectedItem = _frameRate.Items[(int)_currentSettings.FrameRate];
            _showPet.Checked = _currentSettings.ShowPet;
            _followCodexPet.Checked = _currentSettings.FollowCodexPet;
            _petSelector.Enabled = !_currentSettings.FollowCodexPet;
            _petScale.Value = PetCatalog.ClampScale(_currentSettings.PetScalePercent);
            _petSceneSelector.SelectedItem = PetAnimationCatalog.Scenes[0];
            _petActionSpeed.Value = PetAnimationCatalog.ClampSpeed(
                _currentSettings.PetAnimationSpeedPercent);
            _petLowQuotaThreshold.Value = PetAnimationCatalog.ClampLowQuotaThreshold(
                _currentSettings.PetLowQuotaThresholdPercent);
            SelectMappedPetAction();
            UpdatePetActionLabels();
            UpdatePetPositionLabel();
        }
        finally
        {
            _updatingControls = false;
        }
    }

    private void RefreshPetChoices(bool force = false)
    {
        var now = DateTimeOffset.UtcNow;
        if (!force && now - _lastPetCatalogRefresh < TimeSpan.FromSeconds(5))
            return;
        _lastPetCatalogRefresh = now;

        var pets = PetCatalog.DiscoverAvailable();
        var signature = string.Join('\n', pets.Select(pet => $"{pet.Id}\t{pet.DisplayName}"));
        if (!force && signature == _petCatalogSignature)
            return;

        var preferredId = (_petSelector.SelectedItem as PetInfo)?.Id
                          ?? _currentSettings.PetAvatarId;
        var wasUpdating = _updatingControls;
        _updatingControls = true;
        try
        {
            _petSelector.Items.Clear();
            foreach (var pet in pets)
                _petSelector.Items.Add(pet);
            var selectedIndex = pets
                .Select((pet, index) => (pet, index))
                .FirstOrDefault(item => item.pet.Id.Equals(
                    preferredId, StringComparison.OrdinalIgnoreCase)).index;
            if (selectedIndex < 0 || selectedIndex >= pets.Count ||
                !pets[selectedIndex].Id.Equals(preferredId, StringComparison.OrdinalIgnoreCase))
                selectedIndex = pets
                    .Select((pet, index) => (pet, index))
                    .First(item => item.pet.Id == "codex").index;
            _petSelector.SelectedItem = pets[selectedIndex];
            _petCatalogSignature = signature;
        }
        finally
        {
            _petSelector.Invalidate();
            _updatingControls = wasUpdating;
        }
    }

    private void ReloadThemeList(string? selectCustomFile = null)
    {
        _themeList.BeginUpdate();
        _themeList.Items.Clear();
        foreach (var theme in BuiltInThemes)
            _themeList.Items.Add(theme);
        foreach (var installed in _customThemes.ListInstalled())
            _themeList.Items.Add(new ThemeChoice(
                $"◆ {installed.Document.Name}", DashboardTheme.Custom,
                $"导入主题 · {installed.Document.Author} · {installed.Document.Description}",
                installed.FileName, installed.Document));
        _themeList.EndUpdate();

        var targetFile = selectCustomFile ?? _currentSettings.CustomThemeFile;
        var selected = -1;
        for (var index = 0; index < _themeList.Items.Count; index++)
        {
            var choice = (ThemeChoice)_themeList.Items[index];
            if (targetFile is not null && choice.CustomFile == targetFile)
            {
                selected = index;
                break;
            }
            if (targetFile is null && _currentSettings.Theme != DashboardTheme.Custom &&
                choice.Theme == _currentSettings.Theme)
                selected = index;
        }
        _themeList.SelectedIndex = selected >= 0 ? selected : 0;
    }

    private async void PreviewTimerTick(object? sender, EventArgs e)
    {
        if (_rendering || _closing || WindowState == FormWindowState.Minimized ||
            _themeList.SelectedItem is not ThemeChoice theme)
            return;

        var now = DateTimeOffset.UtcNow;
        var activePreview = ContainsFocus || _draggingPet || _resizingPet;
        var previewInterval = _calibrationEditing ? TimeSpan.FromMilliseconds(100) : activePreview
            ? TimeSpan.FromMilliseconds(250)
            : TimeSpan.FromSeconds(1);
        if (now - _lastPreviewRenderAt < previewInterval)
            return;
        _lastPreviewRenderAt = now;

        _rendering = true;
        try
        {
            if (DateTimeOffset.Now - _lastDataRefresh >= TimeSpan.FromSeconds(1))
                _ = RefreshPreviewDataAsync();

            if (_snapshot is null || _metrics is null)
                return;
            _description.Text = theme.Description + (theme.Theme == DashboardTheme.Custom ? "" : "\n" + WeeklyThemes.AvailabilityText(_snapshot));
            var pet = PetRenderOptions.FromSettings(_currentSettings, _resolvedPetId);
            var colorOutput = PreviewColorOptions();
            var nextFrameIndex = (_previewFrameIndex + 1) & 1;
            var bitmap = _previewFrames[nextFrameIndex];
            await Task.Run(() => _renderer.RenderBitmapInto(
                bitmap, _snapshot, _metrics, theme.Theme,
                _animation.Elapsed.TotalSeconds, theme.CustomDocument, pet, colorOutput));
            if (_closing)
                return;
            _previewFrameIndex = nextFrameIndex;
            _preview.Image = bitmap;
            _preview.Invalidate();
        }
        catch (Exception error)
        {
            AppLog.Write(error, "control preview");
            SetToast("预览暂时不可用：" + error.Message, Red);
        }
        finally
        {
            _rendering = false;
        }
    }

    private void PreviewMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_currentSettings.ShowPet || _activeWorkspacePage == WorkspacePage.Calibration)
            return;
        var bounds = GetPetBounds();
        if (GetPetResizeHandle(bounds).Contains(e.Location))
        {
            _resizingPet = true;
            _petResizeAnchor = bounds.Location;
            _petResizeReferenceDistance = Math.Max(1, Distance(_petResizeAnchor, e.Location));
            _petResizeStartScale = _currentSettings.PetScalePercent;
            _preview.Capture = true;
            _preview.Cursor = Cursors.SizeNWSE;
            _preview.Invalidate();
            return;
        }
        if (!bounds.Contains(e.Location))
            return;
        _draggingPet = true;
        _petDragOffset = new Point(e.X - bounds.X, e.Y - bounds.Y);
        _preview.Capture = true;
        _preview.Cursor = Cursors.SizeAll;
        _preview.Invalidate();
    }

    private void PreviewMouseMove(object? sender, MouseEventArgs e)
    {
        if (_resizingPet)
        {
            var ratio = Distance(_petResizeAnchor, e.Location) / _petResizeReferenceDistance;
            SetPetScale((int)Math.Round(_petResizeStartScale * ratio), false);
            _preview.Cursor = Cursors.SizeNWSE;
            return;
        }
        if (_draggingPet)
        {
            SetPetPosition(e.X - _petDragOffset.X, e.Y - _petDragOffset.Y, false);
            return;
        }
        if (!_currentSettings.ShowPet)
        {
            _preview.Cursor = Cursors.Default;
            return;
        }
        var bounds = GetPetBounds();
        _preview.Cursor = GetPetResizeHandle(bounds).Contains(e.Location)
            ? Cursors.SizeNWSE
            : bounds.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
        _preview.Invalidate();
    }

    private void PreviewMouseUp(object? sender, MouseEventArgs e)
    {
        if (_resizingPet)
        {
            _resizingPet = false;
            _preview.Capture = false;
            _preview.Cursor = Cursors.SizeNWSE;
            SaveSettings(_currentSettings,
                $"宠物大小已保存：{_currentSettings.PetScalePercent}%");
            _preview.Invalidate();
            return;
        }
        if (!_draggingPet)
            return;
        _draggingPet = false;
        _preview.Capture = false;
        _preview.Cursor = Cursors.SizeAll;
        SaveSettings(_currentSettings,
            $"宠物位置已保存：X {_currentSettings.PetX} · Y {_currentSettings.PetY}");
        _preview.Invalidate();
    }

    private void PreviewPaint(object? sender, PaintEventArgs e)
    {
        if (_activeWorkspacePage == WorkspacePage.Calibration) return;
        if (!_currentSettings.ShowPet)
            return;
        var bounds = GetPetBounds();
        var pointer = _preview.PointToClient(Cursor.Position);
        var active = _draggingPet || _resizingPet || bounds.Contains(pointer);
        if (!active) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(
            active ? Color.FromArgb(225, 255, 255, 255) : Color.FromArgb(110, 190, 205, 230),
            active ? 1.5f : 1f)
        {
            DashStyle = DashStyle.Dash
        };
        e.Graphics.DrawRectangle(pen, Rectangle.Inflate(bounds, 2, 2));

        var handle = GetPetResizeHandle(bounds);
        using var handleBrush = new SolidBrush(
            active ? Violet : Color.FromArgb(205, 88, 107, 140));
        using var handleBorder = new Pen(Color.White, 1.3f);
        e.Graphics.FillEllipse(handleBrush, handle);
        e.Graphics.DrawEllipse(handleBorder, handle);
        using var gripPen = new Pen(Color.FromArgb(235, 255, 255, 255), 1.2f);
        e.Graphics.DrawLine(gripPen, handle.Left + 4, handle.Bottom - 5,
            handle.Right - 5, handle.Top + 4);
    }

    private Rectangle GetPetBounds() => new(
        _currentSettings.PetX, _currentSettings.PetY,
        PetCatalog.DisplayWidth(_currentSettings.PetScalePercent),
        PetCatalog.DisplayHeight(_currentSettings.PetScalePercent));

    private static Rectangle GetPetResizeHandle(Rectangle bounds)
    {
        const int size = 16;
        return new Rectangle(bounds.Right - size, bounds.Bottom - size, size, size);
    }

    private static double Distance(Point first, Point second)
    {
        var dx = second.X - first.X;
        var dy = second.Y - first.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private void SetPetPosition(int x, int y, bool save)
    {
        _currentSettings = _currentSettings with
        {
            PetX = PetCatalog.ClampX(x, _currentSettings.PetScalePercent),
            PetY = PetCatalog.ClampY(y, _currentSettings.PetScalePercent)
        };
        UpdatePetPositionLabel();
        _preview.Invalidate();
        if (save)
            SaveSettings(_currentSettings,
                $"宠物位置已保存：X {_currentSettings.PetX} · Y {_currentSettings.PetY}");
    }

    private void SetPetScale(int scalePercent, bool save)
    {
        var scale = PetCatalog.ClampScale(scalePercent);
        _currentSettings = _currentSettings with
        {
            PetScalePercent = scale,
            PetX = PetCatalog.ClampX(_currentSettings.PetX, scale),
            PetY = PetCatalog.ClampY(_currentSettings.PetY, scale)
        };
        if (_petScale.Value != scale)
        {
            _updatingControls = true;
            try { _petScale.Value = scale; }
            finally { _updatingControls = false; }
        }
        UpdatePetPositionLabel();
        _preview.Invalidate();
        if (save)
            SaveSettings(_currentSettings, $"宠物大小已保存：{scale}%");
    }

    private void SelectMappedPetAction()
    {
        var scene = (_petSceneSelector.SelectedItem as PetActivityChoice)?.Scene
                    ?? PetActivityScene.NoTask;
        var mappings = (_currentSettings.PetActions ??
                        PetActionMappings.Recommended).Normalize();
        var action = mappings.For(scene);
        var choice = PetAnimationCatalog.Actions.First(item => item.Action == action);
        var wasUpdating = _updatingControls;
        _updatingControls = true;
        try
        {
            _petActionSelector.SelectedItem = choice;
            _petActionSelector.Invalidate();
        }
        finally
        {
            _updatingControls = wasUpdating;
        }
    }

    private void PreviewSelectedPetAction()
    {
        if (_petActionSelector.SelectedItem is not PetActionChoice action)
            return;
        var until = DateTimeOffset.UtcNow.AddSeconds(6);
        SaveSettings(
            _currentSettings with
            {
                PetPreviewAction = action.Action,
                PetPreviewUntilUtc = until
            },
            $"正在预览“{action.DisplayName}”，水冷屏将在 1 秒内同步");
        _preview.Invalidate();
    }

    private void RestoreRecommendedPetActions()
    {
        var restored = _currentSettings with
        {
            PetActions = PetActionMappings.Recommended,
            PetAnimationSpeedPercent = PetAnimationCatalog.DefaultSpeedPercent,
            PetLowQuotaThresholdPercent = PetAnimationCatalog.DefaultLowQuotaThreshold,
            PetPreviewAction = null,
            PetPreviewUntilUtc = null
        };
        SaveSettings(restored, "宠物动作已恢复为推荐设置");

        var wasUpdating = _updatingControls;
        _updatingControls = true;
        try
        {
            _petActionSpeed.Value = PetAnimationCatalog.DefaultSpeedPercent;
            _petLowQuotaThreshold.Value = PetAnimationCatalog.DefaultLowQuotaThreshold;
            SelectMappedPetAction();
            UpdatePetActionLabels();
        }
        finally
        {
            _updatingControls = wasUpdating;
        }
        UpdatePetLabels();
    }

    private void SetPetAnimationSpeed(int speedPercent, bool save)
    {
        var speed = PetAnimationCatalog.ClampSpeed(speedPercent);
        _currentSettings = _currentSettings with { PetAnimationSpeedPercent = speed };
        UpdatePetActionLabels();
        _preview.Invalidate();
        if (save)
            SaveSettings(_currentSettings, $"宠物动作速度已保存：{speed}%");
    }

    private void SetPetLowQuotaThreshold(int thresholdPercent, bool save)
    {
        var threshold = PetAnimationCatalog.ClampLowQuotaThreshold(thresholdPercent);
        _currentSettings = _currentSettings with
        {
            PetLowQuotaThresholdPercent = threshold
        };
        UpdatePetActionLabels();
        UpdatePetLabels();
        _preview.Invalidate();
        if (save)
        {
            var message = threshold == 0
                ? "低额度宠物动作已关闭"
                : $"低额度宠物动作将在额度剩余 ≤ {threshold}% 时触发";
            SaveSettings(_currentSettings, message);
        }
    }

    private void UpdatePetActionLabels()
    {
        _petActionSpeedLabel.Text =
            $"动作速度：{_currentSettings.PetAnimationSpeedPercent}%";
        _petLowQuotaLabel.Text = _currentSettings.PetLowQuotaThresholdPercent == 0
            ? "低额度提醒：关闭"
            : $"低额度提醒阈值：≤ {_currentSettings.PetLowQuotaThresholdPercent}%";
    }

    private PetActivityScene ResolveDisplayedPetScene()
    {
        var scene = _snapshot?.PetActivity ?? PetActivityScene.NoTask;
        if (scene == PetActivityScene.NoTask &&
            _snapshot is not null &&
            _currentSettings.PetLowQuotaThresholdPercent > 0 &&
            _snapshot.HasQuota && _snapshot.ActiveRemaining <= _currentSettings.PetLowQuotaThresholdPercent)
            return PetActivityScene.LowQuota;
        return scene;
    }

    private void UpdatePetPositionLabel()
    {
        _petScaleLabel.Text = $"宠物大小：{_currentSettings.PetScalePercent}%";
        _petPosition.Text =
            $"宠物：{PetCatalog.DisplayName(_resolvedPetId)} · {_currentSettings.PetScalePercent}% · " +
            $"X {_currentSettings.PetX} · Y {_currentSettings.PetY}";
    }

    private void UpdatePetLabels()
    {
        var display = PetCatalog.DisplayName(_resolvedPetId);
        _activePet.Text = _currentSettings.FollowCodexPet
            ? $"● 正在跟随：{display}"
            : $"● 手动选择：{display}";
        _activePet.ForeColor = PetCatalog.IsAvailable(_resolvedPetId)
            ? Green
            : Color.FromArgb(245, 183, 87);
        var scene = ResolveDisplayedPetScene();
        var action = (_currentSettings.PetActions ??
                      PetActionMappings.Recommended).Normalize().For(scene);
        _petActivityStatus.Text =
            $"● 当前：{PetAnimationCatalog.SceneName(scene)} → " +
            PetAnimationCatalog.ActionShortName(action);
        _petActivityStatus.ForeColor = scene switch
        {
            PetActivityScene.Failed => Red,
            PetActivityScene.LowQuota or PetActivityScene.WaitingForInput =>
                Color.FromArgb(245, 183, 87),
            _ => Green
        };
        UpdatePetPositionLabel();
        UpdateOverviewLabels();
    }

    private void UpdateOverviewLabels()
    {
        if (_snapshot is null)
        {
            _overviewQuota.Text = "--%";
            _overviewQuotaBar.Value = 0;
            _overviewReset.Text = "等待额度数据";
            _overviewTask.Text = "正在读取 Codex 状态";
        }
        else
        {
            var weekly = WeeklyThemes.RoundPercent(_snapshot.ActiveRemaining);
            _overviewQuotaTitle.Text = _snapshot.ActiveQuotaLabel + (_snapshot.HasQuota ? "剩余" : "");
            _overviewQuota.Text = WeeklyThemes.PercentText(_snapshot.HasQuota, _snapshot.ActiveRemaining);
            _overviewQuotaBar.Value = weekly;
            _overviewReset.Text = !_snapshot.HasQuota ? "等待额度数据" : _snapshot.ActiveReset is null
                ? "重置时间未知"
                : _snapshot.ActiveReset <= DateTimeOffset.Now ? "等待额度刷新"
                : $"距离重置 {FormatRemaining(_snapshot.ActiveReset.Value)}";
            _overviewQuotaTitle.Text += _snapshot.HasQuota && _snapshot.UsingCachedQuota ? "（上次有效值）" : "";
            _overviewTask.Text =
                $"{PetAnimationCatalog.SceneName(ResolveDisplayedPetScene())}  ·  " +
                (_snapshot.TaskName ?? "等待新任务");
        }

        _overviewPet.Text =
            $"{PetCatalog.DisplayName(_resolvedPetId)}  ·  {_currentSettings.PetScalePercent}%  ·  " +
            (_currentSettings.FollowCodexPet ? "跟随 Codex" : "手动选择");
        var runtime = _latestRuntimeStatus;
        var connected = runtime is not null &&
                        DateTimeOffset.Now - runtime.UpdatedAt < TimeSpan.FromSeconds(25) &&
                        runtime.State == DashboardConnectionState.Connected;
        var tokens = _snapshot is null ? "等待 Token 数据" :
            $"本轮 {DashboardRenderer.TokenText(_snapshot.RoundTokens)} · 聊天 {DashboardRenderer.TokenText(_snapshot.ChatTokenCount)}";
        _overviewSystem.Text = $"{(connected ? "水冷屏已连接" : "等待水冷屏")} · {tokens}";
    }

    private static string FormatRemaining(DateTimeOffset reset)
    {
        var remaining = reset - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero)
            remaining = TimeSpan.Zero;
        return remaining.TotalDays >= 1
            ? $"{remaining.Days} 天 {remaining.Hours} 小时"
            : $"{(int)remaining.TotalHours} 小时 {remaining.Minutes} 分";
    }

    private void ImportTheme()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "导入 B240GT 主题或主题包",
            Filter = "B240GT 主题包 (*.b240gt-theme)|*.b240gt-theme|JSON 主题 (*.json)|*.json|所有支持的主题|*.b240gt-theme;*.json",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            var installed = _customThemes.Import(dialog.FileName);
            ReloadThemeList(installed.FileName);
            SetToast($"已导入主题：{installed.Document.Name}", Green);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "主题导入失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetToast("主题导入失败", Red);
        }
    }

    private void DeleteTheme()
    {
        if (_themeList.SelectedItem is not ThemeChoice { CustomFile: not null } theme)
            return;
        if (MessageBox.Show(this,
                $"确定删除导入主题“{theme.Name.TrimStart('◆', ' ')}”？\n主题清单和配套图片资源会一起删除。",
                "删除主题", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            _customThemes.Delete(theme.CustomFile);
            if (_currentSettings.Theme == DashboardTheme.Custom &&
                string.Equals(_currentSettings.CustomThemeFile, theme.CustomFile,
                    StringComparison.OrdinalIgnoreCase))
            {
                _currentSettings = _currentSettings with
                {
                    Theme = DashboardTheme.WarmPaper,
                    CustomThemeFile = null
                };
                _settingsStore.Save(_currentSettings);
            }
            ReloadThemeList();
            SetToast($"已删除主题：{theme.Name.TrimStart('◆', ' ')}", Green);
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "删除主题失败",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task ApplyThemeAsync()
    {
        if (_themeList.SelectedItem is not ThemeChoice theme)
            return;
        if (theme.Theme != DashboardTheme.Custom && !WeeklyThemes.IsAvailable(_snapshot))
        {
            SetToast(WeeklyThemes.AvailabilityText(_snapshot), Red);
            return;
        }
        try
        {
            _currentSettings = _currentSettings with
            {
                Theme = theme.Theme,
                CustomThemeFile = theme.CustomFile
            };
            _settingsStore.Save(_currentSettings);
            if (!DashboardProcessState.IsRunning())
            {
                var result = await RunTaskCommandAsync("/Run");
                if (!result.Success)
                {
                    SetToast($"已保存主题，后台启动失败：{ProcessFailureMessage(result)}", Red);
                    return;
                }
            }
            SetToast($"已应用 {theme.Name}", Green);
        }
        catch (Exception error)
        {
            AppLog.Write(error, "apply theme");
            SetToast("应用失败：" + error.Message, Red);
        }
    }

    private void SaveSettings(DashboardSettings settings, string successMessage)
    {
        try
        {
            _settingsStore.Save(settings);
            _currentSettings = _settingsStore.Load();
            SetToast(successMessage, Green);
        }
        catch (Exception error)
        {
            AppLog.Write(error, "save settings");
            SetToast("保存设置失败：" + error.Message, Red);
            _currentSettings = _settingsStore.Load();
            LoadSettingsIntoControls();
        }
    }

    private async Task RunTaskActionAsync(string operation, string successMessage)
    {
        SetServiceButtonsEnabled(false);
        try
        {
            var result = await RunTaskCommandAsync(operation);
            if (!result.Success)
                throw new InvalidOperationException(ProcessFailureMessage(result));
            SetToast(successMessage, Green);
            await Task.Delay(500);
            RefreshHealthStatus();
        }
        catch (Exception error)
        {
            AppLog.Write(error, "scheduled task action");
            SetToast("操作失败：" + error.Message, Red);
        }
        finally
        {
            SetServiceButtonsEnabled(true);
        }
    }

    private async Task RestartTaskAsync()
    {
        SetServiceButtonsEnabled(false);
        try
        {
            await RunTaskCommandAsync("/End");
            await Task.Delay(350);
            var start = await RunTaskCommandAsync("/Run");
            if (!start.Success)
                throw new InvalidOperationException(ProcessFailureMessage(start));
            SetToast("后台已重启，正在重新连接水冷屏", Green);
        }
        catch (Exception error)
        {
            AppLog.Write(error, "restart dashboard");
            SetToast("重新连接失败：" + error.Message, Red);
        }
        finally
        {
            SetServiceButtonsEnabled(true);
        }
    }

    private Task RefreshAutoStartAsync() => UpdateLogonAsync(null);
    private Task SetAutoStartAsync(bool enabled) => UpdateLogonAsync(enabled);

    private async Task UpdateLogonAsync(bool? requested)
    {
        _autoStart.Enabled = false;
        try
        {
            var enabled = await Task.Run(() => DashboardLogon.QueryOrUpdate(requested));
            if (_closing) return;
            ShowLogonSetting(enabled);
            if (requested is not null)
                SetToast(enabled ? "已开启登录自动启动" : "已关闭登录自动启动，可手动启动", Green);
        }
        catch (Exception error)
        {
            if (_closing) return;
            if (requested.HasValue) ShowLogonSetting(!requested.Value);
            _autoStart.Text = "登录自动启动 · 状态读取或修改失败";
            SetToast(error.Message, Red);
        }
        finally { if (!_closing) _autoStart.Enabled = true; }
    }

    private void ShowLogonSetting(bool enabled)
    {
        var previous = _updatingControls;
        _updatingControls = true;
        try
        {
            _autoStart.Checked = enabled;
            _autoStart.Text = "登录 Windows 后自动接管水冷屏";
        }
        finally { _updatingControls = previous; }
    }

    private void RefreshHealthStatus()
    {
        var running = DashboardProcessState.IsRunning();
        var runtime = _runtimeStore.Load();
        _latestRuntimeStatus = runtime;
        var fresh = runtime is not null &&
                    DateTimeOffset.Now - runtime.UpdatedAt < TimeSpan.FromSeconds(25);
        _serviceStatus.Text = running ? "● 后台显示正在运行" : "● 后台显示已停止";
        _serviceStatus.ForeColor = running ? Green : Red;

        if (running && fresh && runtime!.State == DashboardConnectionState.Connected)
        {
            _deviceStatus.Text = $"● 水冷屏已连接 · 已发送 {runtime.FramesSent:N0} 帧";
            _deviceStatus.ForeColor = Green;
        }
        else if (running)
        {
            _deviceStatus.Text = "● 等待水冷屏连接，后台会自动重试";
            _deviceStatus.ForeColor = Color.FromArgb(245, 183, 87);
        }
        else
        {
            _deviceStatus.Text = "● 后台未运行";
            _deviceStatus.ForeColor = Red;
        }

        _fpsStatus.Text = running && fresh && runtime is { State: DashboardConnectionState.Connected, TargetFps: >= 0 }
            ? $"{(runtime.TargetFps == 0 ? "按变化刷新" : $"目标 {runtime.TargetFps} FPS")}   ·   " +
              (runtime.MeasuredFps > 0 ? $"实测 {runtime.MeasuredFps:0.0} FPS" : "测量中…")
            : "连接水冷屏后显示实测帧率";
        _codexStatus.Text = QuotaStatus.Describe(_snapshot);
        _codexStatus.ForeColor = _snapshot is { HasQuota: true, UsingCachedQuota: false, LastOnlineError: null }
            ? Green : Color.FromArgb(245, 183, 87);
        _toolTip.SetToolTip(_codexStatus, QuotaStatus.Details(_snapshot));
        _headerStatus.Text = $"{(running ? "后台运行" : "后台停止")}   ·   " +
                             $"{(fresh && runtime?.State == DashboardConnectionState.Connected ? "屏幕已连接" : "等待屏幕")}   ·   " +
                             $"宠物 {PetCatalog.DisplayName(_resolvedPetId)}";
        if (running && fresh && runtime is not null)
            _toolTip.SetToolTip(_deviceStatus,
                $"帧间隔 {runtime.LastFrameGapMilliseconds:0} ms · 渲染 {runtime.LastRenderMilliseconds:0} ms · " +
                $"USB {runtime.LastUsbWriteMilliseconds:0} ms · 恢复 {runtime.DisplayModeRecoveries} · 重连 {runtime.ReconnectCount}");
        UpdateOverviewLabels();
    }

    private void OpenLog()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            if (!File.Exists(AppPaths.LogFile))
                File.WriteAllText(AppPaths.LogFile, "B240GT Codex Display 暂无错误记录。\n", Encoding.UTF8);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.LogFile,
                UseShellExecute = true
            });
        }
        catch (Exception error)
        {
            SetToast("无法打开日志：" + error.Message, Red);
        }
    }

    private void CopyDiagnostics()
    {
        try
        {
            var runtime = _runtimeStore.Load();
            var builder = new StringBuilder()
                .AppendLine($"B240GT Codex Display v{AppPaths.Version}")
                .AppendLine($"Time: {DateTimeOffset.Now:O}")
                .AppendLine($"OS: {Environment.OSVersion}")
                .AppendLine($"DashboardRunning: {DashboardProcessState.IsRunning()}")
                .AppendLine($"RuntimeState: {runtime?.State.ToString() ?? "Unavailable"}")
                .AppendLine($"LastFrame: {runtime?.LastFrameAt?.ToString("O") ?? "None"}")
                .AppendLine($"FrameMode: {_currentSettings.FrameRate}")
                .AppendLine($"TargetFps: {runtime?.TargetFps}  MeasuredFps: {runtime?.MeasuredFps:0.0}")
                .AppendLine($"FramesSent: {runtime?.FramesSent ?? 0}")
                .AppendLine($"LastFrameGapMs: {runtime?.LastFrameGapMilliseconds:0.0}")
                .AppendLine($"MaxFrameGapMs: {runtime?.MaxFrameGapMilliseconds:0.0}")
                .AppendLine($"LastUsbWriteMs: {runtime?.LastUsbWriteMilliseconds:0.0}")
                .AppendLine($"MaxUsbWriteMs: {runtime?.MaxUsbWriteMilliseconds:0.0}")
                .AppendLine($"SlowUsbWrites: {runtime?.SlowUsbWrites ?? 0}")
                .AppendLine($"UsbWriteFailures: {runtime?.UsbWriteFailures ?? 0}")
                .AppendLine($"DeviceConnections: {runtime?.DeviceConnections ?? 0}")
                .AppendLine($"ReconnectCount: {runtime?.ReconnectCount ?? 0}")
                .AppendLine($"LastInitializeMs: {runtime?.LastInitializeMilliseconds:0.0}")
                .AppendLine($"MaxInitializeMs: {runtime?.MaxInitializeMilliseconds:0.0}")
                .AppendLine($"DataRefreshes: {runtime?.DataRefreshes ?? 0}")
                .AppendLine($"SlowDataRefreshes: {runtime?.SlowDataRefreshes ?? 0}")
                .AppendLine($"LastDataRefreshMs: {runtime?.LastDataRefreshMilliseconds:0.0}")
                .AppendLine($"MaxDataRefreshMs: {runtime?.MaxDataRefreshMilliseconds:0.0}")
                .AppendLine($"RenderMs: {runtime?.LastRenderMilliseconds:0.0}")
                .AppendLine($"ScheduleGapMs: {runtime?.LastScheduleGapMilliseconds:0.0}")
                .AppendLine(QuotaStatus.Details(_snapshot))
                .AppendLine($"LastDataError: {runtime?.LastDataError ?? "None"}")
                .AppendLine($"LastTransportError: {runtime?.LastTransportError ?? "None"}")
                .AppendLine($"LastTransportErrorAt: {runtime?.LastTransportErrorAt?.ToString("O") ?? "None"}")
                .AppendLine($"DisplayModeRecoveries: {runtime?.DisplayModeRecoveries ?? 0}")
                .AppendLine($"LastDisplayRecoveryReason: {runtime?.LastDisplayRecoveryReason ?? "None"}")
                .AppendLine($"LastDisplayRecoveryAt: {runtime?.LastDisplayRecoveryAt?.ToString("O") ?? "None"}")
                .AppendLine($"PetType: {(PetCatalog.IsBuiltIn(_resolvedPetId) ? "Built-in" : "Custom")}")
                .AppendLine($"PetPosition: {_currentSettings.PetX},{_currentSettings.PetY}")
                .AppendLine($"PetScale: {_currentSettings.PetScalePercent}%")
                .AppendLine($"Theme: {_currentSettings.Theme}");
            Clipboard.SetText(builder.ToString());
            SetToast("诊断信息已复制到剪贴板", Green);
        }
        catch (Exception error)
        {
            SetToast("复制诊断失败：" + error.Message, Red);
        }
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true
        });
    }

    private void SetToast(string message, Color color)
    {
        _toastStatus.Text = message;
        _toastStatus.ForeColor = color;
    }

    private void SetServiceButtonsEnabled(bool enabled)
    {
        _startButton.Enabled = enabled;
        _stopButton.Enabled = enabled;
        _restartButton.Enabled = enabled;
    }

    private static string ProcessFailureMessage(ProcessResult result)
    {
        if (result.TimedOut)
            return "命令执行超时";
        var output = result.Output.Trim();
        return string.IsNullOrWhiteSpace(output)
            ? $"命令返回错误代码 {result.ExitCode}"
            : output.Length > 220 ? output[..220] + "…" : output;
    }

    private static Task<ProcessResult> RunTaskCommandAsync(string operation) =>
        RunProcessAsync("schtasks.exe", $"{operation} /TN \"{TaskName}\"", 8000);

    private static async Task<ProcessResult> RunProcessAsync(
        string file, string arguments, int timeoutMilliseconds)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = file,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        if (!process.Start())
            return new ProcessResult(-1, "无法启动系统命令", false);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            var output = (await stdout) + (await stderr);
            return new ProcessResult(process.ExitCode, output, false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); }
            catch { }
            return new ProcessResult(-1, "命令执行超时", true);
        }
    }

    private static RoundedPanel NewCard() => new()
    {
        Dock = DockStyle.Fill,
        PanelColor = CardBackground,
        BorderColor = Color.FromArgb(27, 255, 255, 255),
        HighlightColor = Color.FromArgb(24, 255, 255, 255),
        CornerRadius = 24
    };

    private static Panel NewSection(int width, int height) => new SettingsSectionPanel
    {
        Size = new Size(width, height),
        Margin = new Padding(0, 0, 0, 12),
        BackColor = Color.Transparent
    };

    private static void ConfigureCheckBox(CheckBox checkBox, int x, int y, int width, int height)
    {
        checkBox.Location = new Point(x, y);
        checkBox.Size = new Size(width, height);
        checkBox.ForeColor = Color.White;
        checkBox.BackColor = Color.Transparent;
        checkBox.Cursor = Cursors.Hand;
        if (checkBox is ModernToggle toggle)
        {
            toggle.OnColor = Violet;
            toggle.OffColor = Color.FromArgb(55, 61, 74);
            toggle.SecondaryTextColor = MutedText;
        }
    }

    private static Label MakeLabel(
        string text, float size, FontStyle style,
        int x, int y, int width, int height) => new()
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, height),
            Font = new Font(
            size >= 13F ? "Segoe UI Variable Display" : "Segoe UI Variable Text",
            size, style),
            ForeColor = Color.White,
            BackColor = Color.Transparent
        };

    private static RoundedButton MakeButton(
        string text, int x, int y, int width, int height, Color color)
    {
        var button = new RoundedButton();
        ConfigureButton(button, text, x, y, width, height, color);
        return button;
    }

    private static void ConfigureButton(
        RoundedButton button, string text,
        int x, int y, int width, int height, Color color)
    {
        button.Text = text;
        button.Location = new Point(x, y);
        button.Size = new Size(width, height);
        button.NormalColor = color;
        button.HoverColor = Lighten(color, 18);
        button.PressedColor = Darken(color, 22);
        button.ButtonTextColor = color.GetBrightness() < .35f ? Color.White : Color.FromArgb(8, 12, 20);
        button.BorderColor = Color.FromArgb(28, 255, 255, 255);
        button.CornerRadius = Math.Min(13, height / 2);
    }

    private static Color Lighten(Color color, int amount) => Color.FromArgb(
        color.A,
        Math.Min(255, color.R + amount),
        Math.Min(255, color.G + amount),
        Math.Min(255, color.B + amount));

    private static Color Darken(Color color, int amount) => Color.FromArgb(
        color.A,
        Math.Max(0, color.R - amount),
        Math.Max(0, color.G - amount),
        Math.Max(0, color.B - amount));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            EndCalibrationPreview();
            _colorPreviewTimer.Dispose();
            _previewTimer.Dispose();
            _healthTimer.Dispose();
            _toolTip.Dispose();
            _preview.Image = null;
            _renderer.Dispose();
            foreach (var bitmap in _previewFrames)
                bitmap.Dispose();
        }
        base.Dispose(disposing);
    }
}
