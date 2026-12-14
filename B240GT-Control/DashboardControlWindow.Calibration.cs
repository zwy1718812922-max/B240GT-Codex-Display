namespace B240GTControl;

internal sealed partial class DashboardControlForm
{
    private readonly NavigationButton _calibrationNavigation = new();
    private readonly ModernToggle _calibrationTestPattern = new();
    private readonly ModernToggle _calibrationOriginal = new();
    private readonly Label _calibrationStatus = new();
    private readonly CalibrationHistory _calibrationHistory = new();
    private readonly Panel _calibrationBody = new();
    private readonly Label _calibrationCollapsedNote = new();
    private Panel _calibrationContent = new();
    private RoundedButton _collapseCalibration = new();
    private RoundedButton _undoCalibration = new();
    private RoundedButton _redoCalibration = new();
    private bool _calibrationCollapsed;
    private readonly Dictionary<string, (ModernSlider Slider, NumericUpDown Number)> _colorControls = new();
    private readonly ColorCalibrationPreviewStore _colorPreviewStore = new();
    private readonly string _colorPreviewOwner = Guid.NewGuid().ToString("N");
    private readonly System.Windows.Forms.Timer _colorPreviewTimer = new() { Interval = 100 };
    private ColorCalibration _calibrationDraft = ColorCalibration.Default;
    private ColorCalibration _calibrationSaved = ColorCalibration.Default;
    private bool _updatingCalibration, _calibrationEditing, _colorPreviewDirty, _samplingPreviewData;
    private DateTimeOffset _lastColorPublish = DateTimeOffset.MinValue;

    private Control BuildCalibrationCard()
    {
        var card = NewCard();
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(18), BackColor = CardBackground };
        var content = new Panel { Dock = DockStyle.Top, Height = 694, BackColor = CardBackground };
        _calibrationContent = content;
        card.Controls.Add(scroll);
        scroll.Controls.Add(content);
        content.Controls.Add(MakeLabel("色彩校准", 14, FontStyle.Bold, 0, 0, 250, 30));
        _collapseCalibration = MakeButton("收起", 300, 0, 82, 30, ElevatedSurface);
        _collapseCalibration.Name = "CollapseCalibration";
        _collapseCalibration.AccessibleName = "收起色彩校准栏";
        _collapseCalibration.Click += (_, _) => SetCalibrationCollapsed(!_calibrationCollapsed);
        content.Controls.Add(_collapseCalibration);
        var intro = MakeLabel("调节立即同步到水冷屏。保存后长期生效；\n取消、离开此页或关闭窗口会撤销未保存调整。", 9, FontStyle.Regular, 0, 36, 390, 44);
        intro.ForeColor = MutedText;
        content.Controls.Add(intro);
        _calibrationTestPattern.Text = "显示校准测试图（同步实屏）";
        ConfigureCheckBox(_calibrationTestPattern, 0, 84, 390, 26);
        content.Controls.Add(_calibrationTestPattern);
        _calibrationOriginal.Text = "软件预览原图（实屏保持校正）";
        ConfigureCheckBox(_calibrationOriginal, 0, 114, 390, 26);
        content.Controls.Add(_calibrationOriginal);
        AddColorControl(content, "Red", "红色通道 %", 150, 0, 200, 100, Red);
        AddColorControl(content, "Green", "绿色通道 %", 204, 0, 200, 100, Green);
        AddColorControl(content, "Blue", "蓝色通道 %", 258, 0, 200, 100, Cyan);
        AddColorControl(content, "Brightness", "画面亮度", 312, -50, 50, 0, Violet);
        AddColorControl(content, "Contrast", "对比度 %", 366, 50, 150, 100, Violet);
        AddColorControl(content, "Saturation", "饱和度 %", 420, 0, 200, 100, Violet);
        AddColorControl(content, "Gamma", "Gamma · 中间亮度", 474, 50, 250, 100, Violet);
        _undoCalibration = MakeButton("撤销  Ctrl+Z", 0, 536, 187, 32, ElevatedSurface);
        _redoCalibration = MakeButton("重做  Ctrl+Y", 195, 536, 187, 32, ElevatedSurface);
        _undoCalibration.Name = "UndoCalibration"; _redoCalibration.Name = "RedoCalibration";
        _undoCalibration.Click += (_, _) => NavigateCalibrationHistory(false);
        _redoCalibration.Click += (_, _) => NavigateCalibrationHistory(true);
        _undoCalibration.Enabled = _redoCalibration.Enabled = false;
        content.Controls.AddRange([_undoCalibration, _redoCalibration]);
        var save = MakeButton("保存校准", 0, 578, 122, 36, Violet);
        var cancel = MakeButton("取消调整", 130, 578, 122, 36, ElevatedSurface);
        var reset = MakeButton("恢复默认", 260, 578, 122, 36, ElevatedSurface);
        save.Name = "SaveCalibration"; cancel.Name = "CancelCalibration"; reset.Name = "ResetCalibration";
        save.Click += (_, _) => SaveCalibration();
        cancel.Click += (_, _) => CancelCalibration();
        reset.Click += (_, _) => { _calibrationHistory.EndGesture(); _calibrationHistory.Change(ColorCalibration.Default); SetCalibrationControls(_calibrationHistory.Current); QueueColorPreview(); };
        content.Controls.AddRange([save, cancel, reset]);
        _calibrationStatus.SetBounds(0, 622, 390, 30);
        _calibrationStatus.Font = new Font(Font.FontFamily, 9);
        _calibrationStatus.ForeColor = Cyan;
        content.Controls.Add(_calibrationStatus);
        var note = MakeLabel("测试图：色块 / 渐变 / 灰阶 / 暗部 / 高光。\n软件显示输出颜色，校准请以实际水冷屏为准。", 8.5f, FontStyle.Regular, 0, 653, 390, 36);
        note.ForeColor = MutedText;
        content.Controls.Add(note);
        _calibrationTestPattern.CheckedChanged += (_, _) => QueueColorPreview();
        _calibrationOriginal.CheckedChanged += (_, _) => { _lastPreviewRenderAt = DateTimeOffset.MinValue; UpdateCalibrationStatus(); };
        _colorPreviewTimer.Tick += (_, _) => PublishColorPreview();
        _calibrationBody.SetBounds(0, 36, 390, 658);
        _calibrationBody.BackColor = CardBackground;
        foreach (var control in content.Controls.Cast<Control>().Where(c => c.Top >= 36).ToArray())
        {
            var top = control.Top;
            _calibrationBody.Controls.Add(control);
            control.Top = top - 36;
        }
        content.Controls.Add(_calibrationBody);
        _calibrationCollapsedNote.SetBounds(0, 40, 390, 66);
        _calibrationCollapsedNote.ForeColor = MutedText;
        _calibrationCollapsedNote.Font = new Font(Font.FontFamily, 9);
        _calibrationCollapsedNote.Visible = false;
        content.Controls.Add(_calibrationCollapsedNote);
        return card;
    }

    private void AddColorControl(Control parent, string key, string title, int y, int min, int max, int value, Color accent)
    {
        parent.Controls.Add(MakeLabel(title, 9, FontStyle.Bold, 0, y, 290, 23));
        var slider = new ModernSlider { Name = key + "Slider", AccessibleName = title, Location = new Point(0, y + 22), Size = new Size(285, 30), Minimum = min, Maximum = max, Value = value, SmallChange = 1, LargeChange = 10, FillColor = accent, ThumbColor = accent };
        var gamma = key == "Gamma";
        var number = new NumericUpDown { Name = key + "Value", AccessibleName = title + "数值", Location = new Point(300, y + 17), Size = new Size(82, 28), Minimum = gamma ? min / 100m : min, Maximum = gamma ? max / 100m : max, DecimalPlaces = gamma ? 2 : 0, Increment = gamma ? .01m : 1, Value = gamma ? value / 100m : value, BackColor = ElevatedSurface, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _colorControls[key] = (slider, number);
        slider.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _calibrationHistory.BeginGesture(); };
        slider.MouseUp += (_, _) => { _calibrationHistory.EndGesture(); UpdateCalibrationStatus(); };
        slider.MouseCaptureChanged += (_, _) => { if (!slider.Capture) { _calibrationHistory.EndGesture(); UpdateCalibrationStatus(); } };
        slider.ValueChanged += (_, _) =>
        {
            if (_updatingCalibration) return;
            _updatingCalibration = true;
            number.Value = gamma ? slider.Value / 100m : slider.Value;
            _updatingCalibration = false;
            ReadCalibrationControls();
        };
        number.ValueChanged += (_, _) =>
        {
            if (_updatingCalibration) return;
            _updatingCalibration = true;
            slider.Value = (int)(gamma ? number.Value * 100 : number.Value);
            _updatingCalibration = false;
            ReadCalibrationControls();
        };
        parent.Controls.AddRange([slider, number]);
    }

    private void ReadCalibrationControls()
    {
        int Value(string key) => _colorControls[key].Slider.Value;
        _calibrationDraft = new(Value("Red"), Value("Green"), Value("Blue"), Value("Brightness"), Value("Contrast"), Value("Saturation"), Value("Gamma"));
        _calibrationHistory.Change(_calibrationDraft);
        QueueColorPreview();
    }

    private void SetCalibrationControls(ColorCalibration value)
    {
        _calibrationDraft = value.Normalize();
        _updatingCalibration = true;
        var values = new[] { value.Red, value.Green, value.Blue, value.Brightness, value.Contrast, value.Saturation, value.Gamma };
        var keys = new[] { "Red", "Green", "Blue", "Brightness", "Contrast", "Saturation", "Gamma" };
        for (var i = 0; i < keys.Length; i++)
        {
            var controls = _colorControls[keys[i]];
            controls.Slider.Value = values[i];
            controls.Number.Value = keys[i] == "Gamma" ? values[i] / 100m : values[i];
        }
        _updatingCalibration = false;
    }

    private void BeginCalibration()
    {
        _currentSettings = _settingsStore.Load();
        _calibrationSaved = _currentSettings.ColorCalibration ?? ColorCalibration.Default;
        SetCalibrationControls(_calibrationSaved);
        _calibrationHistory.Reset(_calibrationSaved);
        _calibrationOriginal.Checked = false;
        _calibrationTestPattern.Checked = false;
        // Align the software preview with the theme currently sent to the device.
        ReloadThemeList();
        _calibrationEditing = true;
        _previewTimer.Interval = 100;
        QueueColorPreview();
        _colorPreviewTimer.Start();
    }

    private void QueueColorPreview()
    {
        if (!_calibrationEditing || _updatingCalibration) return;
        _colorPreviewDirty = true;
        _lastPreviewRenderAt = DateTimeOffset.MinValue;
        UpdateCalibrationStatus();
    }

    private void PublishColorPreview()
    {
        if (!_calibrationEditing || _closing) return;
        var now = DateTimeOffset.UtcNow;
        if (!_colorPreviewDirty && now - _lastColorPublish < TimeSpan.FromSeconds(1)) return;
        try
        {
            _colorPreviewStore.Publish(_colorPreviewOwner, new(_calibrationDraft, _calibrationTestPattern.Checked), now);
            _lastColorPublish = now;
            _colorPreviewDirty = false;
            UpdateCalibrationStatus();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { _calibrationStatus.Text = "实屏同步失败，请重试"; AppLog.Write(error, "color preview"); }
    }

    private void UpdateCalibrationStatus()
    {
        var saved = _calibrationDraft == _calibrationSaved ? "已保存参数" : "有未保存调整";
        var device = _latestRuntimeStatus?.State == DashboardConnectionState.Connected ? "实屏同步" : "等待设备 / 后台连接";
        _calibrationStatus.Text = saved + " · " + (_calibrationOriginal.Checked ? "预览原图" : device);
        _undoCalibration.Enabled = _calibrationHistory.CanUndo;
        _redoCalibration.Enabled = _calibrationHistory.CanRedo;
        _calibrationCollapsedNote.Text = "校准栏已收起，实屏保持当前效果。\n" + saved + " · Ctrl+Z 撤销 / Ctrl+Y 重做";
    }

    private void SaveCalibration()
    {
        try
        {
            _settingsStore.Save(_settingsStore.Load() with { ColorCalibration = _calibrationDraft });
            _currentSettings = _settingsStore.Load();
            _calibrationSaved = _calibrationDraft;
            UpdateCalibrationStatus();
            SetToast("色彩校准已保存，所有主题生效", Green);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { SetToast("保存失败：" + error.Message, Red); }
    }

    private void CancelCalibration()
    {
        _calibrationSaved = _settingsStore.Load().ColorCalibration ?? ColorCalibration.Default;
        SetCalibrationControls(_calibrationSaved);
        _calibrationHistory.Reset(_calibrationSaved);
        _calibrationTestPattern.Checked = false;
        _calibrationOriginal.Checked = false;
        QueueColorPreview();
        PublishColorPreview();
        SetToast("已撤销未保存调整", Green);
    }

    private void SetCalibrationCollapsed(bool collapsed)
    {
        _calibrationHistory.EndGesture();
        _calibrationCollapsed = collapsed;
        _calibrationBody.Visible = !collapsed;
        _calibrationCollapsedNote.Visible = collapsed;
        _calibrationContent.Height = collapsed ? 110 : 694;
        _collapseCalibration.Text = collapsed ? "展开" : "收起";
        _collapseCalibration.AccessibleName = collapsed ? "展开色彩校准栏" : "收起色彩校准栏";
        UpdateCalibrationStatus();
    }

    private void NavigateCalibrationHistory(bool redo)
    {
        if (!_calibrationEditing) return;
        ValidateChildren(); // Commit a typed numeric value before moving through history.
        SetCalibrationControls(redo ? _calibrationHistory.Redo() : _calibrationHistory.Undo());
        QueueColorPreview();
        PublishColorPreview();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_calibrationEditing && (keyData == (Keys.Control | Keys.Z) || keyData == (Keys.Control | Keys.Y)))
        {
            NavigateCalibrationHistory(keyData == (Keys.Control | Keys.Y));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void EndCalibrationPreview()
    {
        _calibrationEditing = false;
        _colorPreviewTimer.Stop();
        _previewTimer.Interval = 250;
        try { _colorPreviewStore.Clear(_colorPreviewOwner); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { AppLog.Write(error, "end color preview"); }
        _lastPreviewRenderAt = DateTimeOffset.MinValue;
    }

    private ColorOutputOptions PreviewColorOptions() => _calibrationEditing
        ? new(_calibrationOriginal.Checked ? ColorCalibration.Default : _calibrationDraft, _calibrationTestPattern.Checked)
        : new(ColorCalibration.Default);

    private async Task RefreshPreviewDataAsync()
    {
        if (_samplingPreviewData || _closing) return;
        _samplingPreviewData = true;
        _lastDataRefresh = DateTimeOffset.Now;
        try
        {
            var sampled = await Task.Run(() => (_codex.ReadPreviewSnapshot(_snapshotStore), _system.Sample(), _petSelection.ReadSelectedAvatarId()));
            if (_closing) return;
            _snapshot = sampled.Item1; _metrics = sampled.Item2;
            _resolvedPetId = _currentSettings.FollowCodexPet ? sampled.Item3 : _currentSettings.PetAvatarId;
            RefreshPetChoices(); UpdatePetLabels();
        }
        catch (Exception error) { if (!_closing) AppLog.Write(error, "preview data refresh"); }
        finally { _samplingPreviewData = false; }
    }
}
