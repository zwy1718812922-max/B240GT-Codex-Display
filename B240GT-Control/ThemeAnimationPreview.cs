using System.Diagnostics;
using System.Drawing.Imaging;

namespace B240GTControl;

internal static class ThemeAnimationPreview
{
    public static void Run(string[] args)
    {
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var themeIndex = Array.IndexOf(args, "--theme");
                var flag = Path.Combine(AppContext.BaseDirectory, "theme-test.flag");
                var defaultTheme = File.Exists(flag) && Enum.TryParse<DashboardTheme>(File.ReadAllText(flag).Trim(), out var flagged)
                    ? flagged : DashboardTheme.NeonReactor;
                var theme = themeIndex >= 0 && themeIndex + 1 < args.Length &&
                    Enum.TryParse<DashboardTheme>(args[themeIndex + 1], out var selected) ? selected : defaultTheme;
                using var form = new ThemeAnimationPreviewForm(theme: theme);
                var smoke = Array.IndexOf(args, "--preview-smoke");
                using var smokeTimer = new System.Windows.Forms.Timer { Interval = 500 };
                var smokeClock = Stopwatch.StartNew();
                if (smoke >= 0 && smoke + 1 < args.Length)
                {
                    smokeTimer.Tick += (_, _) =>
                    {
                        if (!form.LiveDataReady && smokeClock.Elapsed.TotalSeconds < 40) return;
                        smokeTimer.Stop();
                        using var screenshot = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(screenshot, new Rectangle(Point.Empty, form.Size));
                        screenshot.Save(args[smoke + 1], ImageFormat.Png);
                        form.Close();
                    };
                    form.Shown += (_, _) => smokeTimer.Start();
                }
                Application.Run(form);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "动画预览启动失败"); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
    }
}

internal sealed class ThemeAnimationPreviewForm : Form
{
    private readonly DashboardRenderer _renderer = new();
    private readonly Bitmap _frame = new(480, 480, PixelFormat.Format24bppRgb);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly PictureBox _picture;
    private readonly Label _status;
    private readonly NumericUpDown _quota;
    private readonly NumericUpDown _speed;
    private readonly CheckBox _petToggle;
    private readonly PetRenderOptions _pet;
    private readonly CheckBox _liveToggle;
    private readonly Label _modeLabel;
    private readonly CodexDataReader _liveReader = new();
    private CodexSnapshot? _liveSnapshot;
    private bool _liveBusy;
    private double _nextLiveRead;
    private double _seconds, _lastTime;
    private bool _paused;
    private readonly DashboardTheme _theme;
    internal bool LiveDataReady => _liveSnapshot is not null;

    public ThemeAnimationPreviewForm(bool liveByDefault = true, DashboardTheme theme = DashboardTheme.NeonReactor)
    {
        _theme = theme;
        var themeName = BuiltInThemeCatalog.All.First(entry => entry.Theme == WeeklyThemes.Normalize(theme)).Name;
        Text = $"{themeName}动画测试 {AppPaths.Version} · 免安装";
        ClientSize = new Size(760, 540); FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(9, 14, 25); ForeColor = Color.FromArgb(224, 236, 255);
        Font = new Font("Microsoft YaHei UI", 10);
        Controls.Add(new Label { Text = themeName + "  /  动画预览", Location = new Point(16, 15), AutoSize = true });
        _picture = new PictureBox { Location = new Point(16, 45), Size = new Size(480, 480), Image = _frame };
        Controls.Add(_picture);
        var panel = new FlowLayoutPanel { Location = new Point(516, 45), Size = new Size(228, 480),
            FlowDirection = FlowDirection.TopDown, WrapContents = false };
        Controls.Add(panel);
        _modeLabel = new Label { Text = "真实数据 · 最新任务\n本地日志 · 不连接水冷屏", AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        panel.Controls.Add(_modeLabel);
        _liveToggle = new CheckBox { Text = "同步最新任务数据", Checked = liveByDefault, AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        panel.Controls.Add(_liveToggle);
        panel.Controls.Add(new Label { Text = "每周剩余额度（%）", AutoSize = true });
        _quota = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 44, Width = 210 };
        panel.Controls.Add(_quota);
        panel.Controls.Add(new Label { Text = "动画速度（倍）", AutoSize = true, Margin = new Padding(0, 18, 0, 5) });
        _speed = new NumericUpDown { Minimum = .5m, Maximum = 2, Increment = .5m, DecimalPlaces = 1, Value = 1, Width = 210,
            ForeColor = Color.FromArgb(20, 30, 45), BackColor = Color.White };
        panel.Controls.Add(_speed);
        var pause = new Button { Text = "暂停动画", Width = 210, Height = 34, Margin = new Padding(0, 20, 0, 5), ForeColor = Color.Black };
        pause.Click += (_, _) => { _paused = !_paused; pause.Text = _paused ? "继续动画" : "暂停动画"; };
        panel.Controls.Add(pause);
        var jump = new Button { Text = "跳到运行 24 小时后", Width = 210, Height = 34, ForeColor = Color.Black };
        if (theme == DashboardTheme.CelestialGold) jump.Text = "预演思考 90 秒";
        jump.Click += (_, _) => { _seconds = theme == DashboardTheme.CelestialGold ? 90 : 86400; DrawFrame(); }; panel.Controls.Add(jump);
        var reset = new Button { Text = "从头播放", Width = 210, Height = 34, ForeColor = Color.Black };
        reset.Click += (_, _) => { _seconds = 0; DrawFrame(); }; panel.Controls.Add(reset);
        foreach (var button in panel.Controls.OfType<Button>())
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Color.FromArgb(28, 44, 65);
            button.ForeColor = Color.FromArgb(225, 242, 255);
            button.FlatAppearance.BorderColor = Color.FromArgb(63, 113, 155);
        }
        var settings = new DashboardSettingsStore(Path.Combine(AppContext.BaseDirectory, "preview-settings.json")).Load();
        var avatar = settings.FollowCodexPet ? new CodexPetSelectionReader().ReadSelectedAvatarId() : settings.PetAvatarId;
        _pet = PetRenderOptions.FromSettings(settings, avatar) with { X = 350, Y = 353, ScalePercent = 100, PreviewAction = null, PreviewUntilUtc = null };
        if (theme == DashboardTheme.CelestialGold) _pet = PetRenderOptions.FromSettings(settings, avatar);
        _petToggle = new CheckBox { Text = "显示我的宠物", Checked = settings.ShowPet, AutoSize = true, Margin = new Padding(0, 20, 0, 8) };
        panel.Controls.Add(_petToggle);
        _status = new Label { AutoSize = true }; panel.Controls.Add(_status);
        void SetMode()
        {
            _quota.Enabled = !_liveToggle.Checked;
            _modeLabel.Text = _liveToggle.Checked ? "真实数据 · 最新任务\n本地日志 · 不连接水冷屏" : "演示数据 · 480 × 480\n仅电脑预览，不连接水冷屏";
            _nextLiveRead = 0;
        }
        _liveToggle.CheckedChanged += (_, _) => SetMode();
        SetMode();
        _timer.Tick += (_, _) =>
        {
            var now = _clock.Elapsed.TotalSeconds;
            if (_liveToggle.Checked && !_liveBusy && now >= _nextLiveRead) _ = RefreshLiveAsync();
            if (!_paused) _seconds += (now - _lastTime) * (double)_speed.Value;
            _lastTime = now; DrawFrame();
        };
        Shown += (_, _) => { _lastTime = _clock.Elapsed.TotalSeconds; DrawFrame(); _timer.Start(); };
    }

    private async Task RefreshLiveAsync()
    {
        _liveBusy = true;
        _nextLiveRead = _clock.Elapsed.TotalSeconds + 1;
        try
        {
            var snapshot = await Task.Run(() => _liveReader.ReadSnapshot(fetchLiveQuota: false));
            if (IsDisposed || Disposing) return;
            _liveSnapshot = snapshot;
            if (_liveToggle.Checked && snapshot.HasWeeklyQuota)
                _quota.Value = (decimal)Math.Clamp(snapshot.WeeklyRemaining, 0, 100);
        }
        catch (Exception)
        {
            if (!IsDisposed && !Disposing) _modeLabel.Text = "日志读取失败，稍后重试\n不连接水冷屏";
        }
        finally { _liveBusy = false; }
    }

    private void DrawFrame()
    {
        var sample = new CodexSnapshot(0, null, (double)_quota.Value, DateTimeOffset.Now.AddDays(6).AddHours(15).AddMinutes(1),
            107440000, 1, CodexTaskState.Running, "", DateTimeOffset.Now, PetActivity: PetActivityScene.Working,
            HasWeeklyQuota: true, RoundTokens: 3930000, ChatTokenCount: 107440000, OutputTokensPerSecond: 39.2,
            TaskName: _theme == DashboardTheme.CelestialGold ? "玄金天象思考加速" : "霓虹反应堆动画测试");
        if (_liveToggle.Checked)
            sample = _liveSnapshot ?? new CodexSnapshot(0, null, 0, null, 0, 0, CodexTaskState.None, "", DateTimeOffset.Now,
                TaskName: "正在读取当前聊天");
        var watch = Stopwatch.StartNew();
        _renderer.RenderBitmapInto(_frame, sample, new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero),
            _theme, _seconds, pet: _pet with { Visible = _petToggle.Checked });
        _picture.Invalidate();
        _status.Text = $"动画时间：{TimeSpan.FromSeconds(_seconds):d\\天\\ hh\\:mm\\:ss}\n单帧渲染：{watch.Elapsed.TotalMilliseconds:0.0} ms";
        if (_theme == DashboardTheme.CelestialGold)
            _status.Text = $"旋转速度：{_renderer.CelestialRotationSpeed:0.00} 倍\n随持续工作时间加速，最高 4 倍";
        else if (_liveToggle.Checked) _status.Text += "\n生成估速按完整输出段更新";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Stop(); _timer.Dispose(); _picture.Image = null; _frame.Dispose(); _renderer.Dispose(); }
        base.Dispose(disposing);
    }
}
