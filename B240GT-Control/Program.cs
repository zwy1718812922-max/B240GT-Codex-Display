using B240GTControl;

// Portable animation preview exits before logging, service startup or device access.
if (args.Contains("--theme-test") || (args.Length == 0 && File.Exists(Path.Combine(AppContext.BaseDirectory, "theme-test.flag"))))
{
    Environment.SetEnvironmentVariable("B240GT_DATA_DIR", Path.Combine(Path.GetTempPath(), "b240gt-theme-preview-" + Environment.ProcessId));
    ThemeAnimationPreview.Run(args);
    return 0;
}

AppLog.Maintain();

Mutex? dashboardMutex = null;
if (args.Contains("--dashboard"))
{
    dashboardMutex = new Mutex(true, DashboardProcessState.MutexName, out var createdNew);
    if (!createdNew)
        return 0;
}

const string Help = """
B240GT-Control - Valkyrie B240-GT 独立屏幕控制器
用法：
  B240GT-Control.exe --control
  B240GT-Control.exe --calibrate
  B240GT-Control.exe --import-theme <主题.json>
  B240GT-Control.exe --delete-theme <已导入文件名.json>
  B240GT-Control.exe --dashboard
  B240GT-Control.exe --test-pattern
  B240GT-Control.exe --demo [--seconds 10] [--fps 20]
  B240GT-Control.exe --image <图片路径> [--hold]
  B240GT-Control.exe --render-preview <输出.png> --preview-pet
    [--preview-pet-action SmartIdle|Idle|RunRight|RunLeft|Wave|Jump|Failed|Waiting|Working|Review|LookAround]
  B240GT-Control.exe --list

运行前必须完全退出 Myth.Cool，否则它会占用同一个 USB 设备。
""";

try
{
    if (args.Contains("--cycle-usb-port"))
    {
        UsbPortRecovery.CycleB240GtPort();
        return 0;
    }

    if (args.Length == 0)
    {
        var qaMode = File.Exists(Path.Combine(AppContext.BaseDirectory, "control-qa.flag"));
        DashboardControlWindow.Run(!qaMode);
        return 0;
    }

    if (args.Contains("--help"))
    {
        Console.WriteLine(Help);
        return 0;
    }

    if (args.Contains("--list"))
    {
        foreach (var path in WinUsbDevice.FindB240GtPaths())
            Console.WriteLine(path);
        return 0;
    }

    if (args.Contains("--control"))
    {
        DashboardControlWindow.Run();
        return 0;
    }

    if (args.Contains("--calibrate"))
    {
        DashboardControlWindow.Run(openCalibration: true);
        return 0;
    }

    if (args.Contains("--control-qa"))
    {
        DashboardControlWindow.Run(false);
        return 0;
    }

    var importThemeIndex = Array.IndexOf(args, "--import-theme");
    if (importThemeIndex >= 0)
    {
        if (importThemeIndex + 1 >= args.Length)
            throw new ArgumentException("--import-theme 后需要 JSON 主题路径。");
        var installed = new CustomThemeStore().Import(args[importThemeIndex + 1]);
        Console.WriteLine($"已导入主题：{installed.Document.Name}");
        return 0;
    }

    var deleteThemeIndex = Array.IndexOf(args, "--delete-theme");
    if (deleteThemeIndex >= 0)
    {
        if (deleteThemeIndex + 1 >= args.Length)
            throw new ArgumentException("--delete-theme 后需要已导入主题的文件名。");
        new CustomThemeStore().Delete(args[deleteThemeIndex + 1]);
        Console.WriteLine("主题已删除。");
        return 0;
    }

    var previewIndex = Array.IndexOf(args, "--render-preview");
    if (previewIndex >= 0)
    {
        if (previewIndex + 1 >= args.Length)
            return 2;
        var themeIndex = Array.IndexOf(args, "--theme");
        var theme = themeIndex >= 0 && themeIndex + 1 < args.Length &&
                    Enum.TryParse<DashboardTheme>(args[themeIndex + 1], true, out var parsedTheme)
            ? parsedTheme
            : DashboardTheme.WarmPaper;
        var animationSeconds = ReadDoubleOption(args, "--animation-seconds", 1.75, 0, 86400);
        var previewPet = args.Contains("--preview-pet");
        var previewPetId = ReadStringOption(args, "--preview-pet-id", new CodexPetSelectionReader().ReadSelectedAvatarId());
        var previewPetScale = ReadIntOption(args, "--preview-pet-scale",
            PetCatalog.DefaultScalePercent,
            PetCatalog.MinimumScalePercent, PetCatalog.MaximumScalePercent);
        var previewPetX = ReadIntOption(args, "--preview-pet-x", PetCatalog.DefaultX,
            0, PetCatalog.CanvasSize - PetCatalog.DisplayWidth(previewPetScale));
        var previewPetY = ReadIntOption(args, "--preview-pet-y", PetCatalog.DefaultY,
            0, PetCatalog.CanvasSize - PetCatalog.DisplayHeight(previewPetScale));
        var previewPetActionIndex = Array.IndexOf(args, "--preview-pet-action");
        PetAction? previewPetAction = previewPetActionIndex >= 0 &&
                                      previewPetActionIndex + 1 < args.Length &&
                                      Enum.TryParse<PetAction>(
                                          args[previewPetActionIndex + 1], true,
                                          out var parsedPetAction)
            ? parsedPetAction
            : null;
        var previewPetOptions = new PetRenderOptions(
            previewPet, previewPetId, previewPetX, previewPetY, previewPetScale,
            PetActionMappings.Recommended, PetAnimationCatalog.DefaultSpeedPercent,
            PetAnimationCatalog.DefaultLowQuotaThreshold, previewPetAction,
            previewPetAction is null ? null : DateTimeOffset.UtcNow.AddHours(1));
        using var previewRenderer = new DashboardRenderer();
        var previewCodex = new CodexDataReader().ReadSnapshot();
        var previewWeeklyIndex = Array.IndexOf(args, "--preview-weekly");
        if (previewWeeklyIndex >= 0 && previewWeeklyIndex + 1 < args.Length &&
            double.TryParse(args[previewWeeklyIndex + 1], out var previewWeekly))
            previewCodex = previewCodex with
            {
                WeeklyRemaining = Math.Clamp(previewWeekly, 0, 100),
                HasWeeklyQuota = true, HasFiveHourQuota = false
            };
        var previewWeeklyResetIndex = Array.IndexOf(args, "--preview-weekly-reset-hours");
        if (previewWeeklyResetIndex >= 0 && previewWeeklyResetIndex + 1 < args.Length &&
            double.TryParse(args[previewWeeklyResetIndex + 1], out var previewWeeklyResetHours))
            previewCodex = previewCodex with
            {
                WeeklyReset = DateTimeOffset.Now.AddHours(
                    Math.Clamp(previewWeeklyResetHours, 0, 24 * 14))
            };
        var previewSyncIndex = Array.IndexOf(args, "--preview-sync");
        if (previewSyncIndex >= 0 && previewSyncIndex + 1 < args.Length &&
            TimeOnly.TryParse(args[previewSyncIndex + 1], out var previewSync))
            previewCodex = previewCodex with
            {
                UpdatedAt = new DateTimeOffset(
                    DateTime.Today.Add(previewSync.ToTimeSpan()))
            };
        var previewTaskStateIndex = Array.IndexOf(args, "--preview-task-state");
        if (previewTaskStateIndex >= 0 && previewTaskStateIndex + 1 < args.Length &&
            Enum.TryParse<CodexTaskState>(args[previewTaskStateIndex + 1], true, out var previewTaskState))
            previewCodex = previewCodex with
            {
                TaskState = previewTaskState,
                ActiveTasks = previewTaskState == CodexTaskState.Running ? 1 : 0,
                PetActivity = previewTaskState switch
                {
                    CodexTaskState.Running => PetActivityScene.Working,
                    CodexTaskState.Completed => PetActivityScene.Completed,
                    CodexTaskState.Waiting => PetActivityScene.WaitingForInput,
                    CodexTaskState.Failed => PetActivityScene.Failed,
                    _ => PetActivityScene.NoTask
                }
            };
        var previewSystem = new SystemMetricsCollector().Sample();
        var previewCpuIndex = Array.IndexOf(args, "--preview-cpu");
        if (previewCpuIndex >= 0 && previewCpuIndex + 1 < args.Length &&
            double.TryParse(args[previewCpuIndex + 1], out var previewCpu))
            previewSystem = previewSystem with
            {
                CpuPercent = Math.Clamp(previewCpu, 0, 100)
            };
        var previewRamIndex = Array.IndexOf(args, "--preview-ram");
        if (previewRamIndex >= 0 && previewRamIndex + 1 < args.Length &&
            double.TryParse(args[previewRamIndex + 1], out var previewRam))
            previewSystem = previewSystem with
            {
                MemoryPercent = Math.Clamp(previewRam, 0, 100)
            };
        var customThemeIndex = Array.IndexOf(args, "--custom-theme");
        using var previewPackage = customThemeIndex >= 0
            ? CustomThemeStore.OpenPreview(ReadStringOption(args, "--custom-theme", ""))
            : null;
        var previewCustomTheme = previewPackage?.Document;
        if (previewCustomTheme is not null) theme = DashboardTheme.Custom;
        var marqueePreviewIndex = Array.IndexOf(args, "--marquee-preview-seconds");
        if (marqueePreviewIndex >= 0 && marqueePreviewIndex + 1 < args.Length &&
            double.TryParse(args[marqueePreviewIndex + 1], out var marqueeSeconds))
        {
            previewRenderer.RenderPng(previewCodex, previewSystem, theme, 0, previewCustomTheme,
                previewPetOptions);
            animationSeconds = Math.Max(0, marqueeSeconds);
        }
        var outputPath = args[previewIndex + 1];
        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(outputDirectory))
            Directory.CreateDirectory(outputDirectory);
        File.WriteAllBytes(outputPath,
            previewRenderer.RenderPng(previewCodex, previewSystem, theme, animationSeconds,
                previewCustomTheme, previewPetOptions,
                new ColorOutputOptions(new DashboardSettingsStore().Load().ColorCalibration ?? ColorCalibration.Default)));
        return 0;
    }

    var demo = args.Contains("--demo");
    var dashboard = args.Contains("--dashboard");
    byte[] frame;
    var imageIndex = Array.IndexOf(args, "--image");
    if (imageIndex >= 0)
    {
        if (imageIndex + 1 >= args.Length)
            throw new ArgumentException("--image 后需要图片路径。");
        frame = FrameEncoder.FromImage(args[imageIndex + 1]);
    }
    else if (args.Contains("--test-pattern"))
    {
        frame = FrameEncoder.CreateTestPattern();
    }
    else if (demo)
    {
        frame = FrameEncoder.CreateAnimatedTestPattern(0);
    }
    else if (dashboard)
    {
        frame = FrameEncoder.CreateTestPattern();
    }
    else
    {
        Console.WriteLine(Help);
        return 2;
    }

    if (dashboard)
    {
        var seconds = ReadIntOption(args, "--seconds", 0, 1, 86400);
        var stopped = false;
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stopped = true;
        };
        var codex = new CodexDataReader();
        var system = new SystemMetricsCollector();
        using var renderer = new DashboardRenderer();
        var petSelection = new CodexPetSelectionReader();
        var settingsStore = new DashboardSettingsStore();
        var colorPreviewStore = new ColorCalibrationPreviewStore();
        var customThemes = new CustomThemeStore();
        var runtimeStore = new DashboardRuntimeStatusStore();
        var started = System.Diagnostics.Stopwatch.StartNew();
        var lastErrorLog = DateTimeOffset.MinValue;
        var nextStatusWrite = TimeSpan.Zero;
        long framesSent = 0;
        DateTimeOffset? lastFrameAt = null;
        long lastSuccessfulFrameTimestamp = 0;
        double lastFrameGapMilliseconds = 0;
        double maxFrameGapMilliseconds = 0;
        double lastUsbWriteMilliseconds = 0;
        double maxUsbWriteMilliseconds = 0;
        long slowUsbWrites = 0;
        long usbWriteFailures = 0;
        var deviceConnections = 0;
        var reconnectCount = 0;
        double lastInitializeMilliseconds = 0;
        double maxInitializeMilliseconds = 0;
        string? lastTransportError = null;
        DateTimeOffset? lastTransportErrorAt = null;
        var lastFrameGapLog = DateTimeOffset.MinValue;
        long displayModeRecoveries = 0;
        string? lastDisplayRecoveryReason = null;
        DateTimeOffset? lastDisplayRecoveryAt = null;
        var recoveryPolicy = new DisplayRecoveryPolicy();
        var pacer = new DisplayFramePacer();
        double lastRenderMs = 0, lastScheduleMs = 0;
        var renderedFrame = new byte[FrameEncoder.FrameByteCount];
        var fallbackFrame = FrameEncoder.CreateTestPattern();

        var initialSettings = settingsStore.Load();
        await using var dataPump = new DashboardDataPump(
            codex, system, settingsStore, customThemes, petSelection,
            new DashboardDataState(
                codex.ReadCachedQuota(), EmptySystemMetrics(), initialSettings,
                initialSettings.Theme == DashboardTheme.Custom ? customThemes.Load(initialSettings.CustomThemeFile) : null,
                initialSettings.FollowCodexPet ? petSelection.ReadSelectedAvatarId() : initialSettings.PetAvatarId));
        dataPump.Start();

        DashboardRuntimeStatus BuildRuntimeStatus(
            DashboardConnectionState connectionState,
            string? devicePath = null,
            string? currentError = null)
        {
            var data = dataPump.Current;
            return new DashboardRuntimeStatus(
                Environment.ProcessId, connectionState, DateTimeOffset.Now,
                lastFrameAt, data.LastDataAt, data.ActivePetId, devicePath,
                currentError, framesSent,
                LastFrameGapMilliseconds: lastFrameGapMilliseconds,
                MaxFrameGapMilliseconds: maxFrameGapMilliseconds,
                LastUsbWriteMilliseconds: lastUsbWriteMilliseconds,
                MaxUsbWriteMilliseconds: maxUsbWriteMilliseconds,
                SlowUsbWrites: slowUsbWrites,
                UsbWriteFailures: usbWriteFailures,
                DeviceConnections: deviceConnections,
                ReconnectCount: reconnectCount,
                LastInitializeMilliseconds: lastInitializeMilliseconds,
                MaxInitializeMilliseconds: maxInitializeMilliseconds,
                DataRefreshes: data.Refreshes,
                SlowDataRefreshes: data.SlowRefreshes,
                LastDataRefreshMilliseconds: data.LastRefreshMilliseconds,
                MaxDataRefreshMilliseconds: data.MaxRefreshMilliseconds,
                LastDataError: data.LastError,
                LastTransportError: lastTransportError,
                LastTransportErrorAt: lastTransportErrorAt,
                DisplayModeRecoveries: displayModeRecoveries,
                LastDisplayRecoveryReason: lastDisplayRecoveryReason,
                LastDisplayRecoveryAt: lastDisplayRecoveryAt,
                LastRenderMilliseconds: lastRenderMs, LastScheduleGapMilliseconds: lastScheduleMs,
                LastLogAt: data.Snapshot.LastLogAt, LastQuotaAt: data.Snapshot.HasQuota ? data.Snapshot.UpdatedAt : null,
                QuotaSource: data.Snapshot.QuotaSource, LastOnlineSuccessAt: data.Snapshot.LastOnlineSuccessAt,
                LastOnlineError: data.Snapshot.LastOnlineError, UsingCachedQuota: data.Snapshot.UsingCachedQuota,
                TargetFps: pacer.Target, MeasuredFps: pacer.Actual);
        }

        TrySaveRuntime(runtimeStore, BuildRuntimeStatus(DashboardConnectionState.Starting));
        Console.WriteLine("Codex 仪表盘运行中，按 Ctrl+C 退出……");
        while (!stopped && (seconds == 0 || started.Elapsed < TimeSpan.FromSeconds(seconds)))
        {
            try
            {
                using var dashboardDevice = WinUsbDevice.OpenB240Gt();
                var initializeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                dashboardDevice.InitializeDisplay();
                lastInitializeMilliseconds = System.Diagnostics.Stopwatch
                    .GetElapsedTime(initializeStarted).TotalMilliseconds;
                maxInitializeMilliseconds = Math.Max(
                    maxInitializeMilliseconds, lastInitializeMilliseconds);
                deviceConnections++;
                reconnectCount = Math.Max(0, deviceConnections - 1);
                lastSuccessfulFrameTimestamp = 0;
                lastFrameGapMilliseconds = 0;
                recoveryPolicy.Connected(started.Elapsed);
                pacer = new DisplayFramePacer();
                var staticGate = new StaticFrameGate();
                TrySaveRuntime(runtimeStore, BuildRuntimeStatus(
                    DashboardConnectionState.Connected, dashboardDevice.DevicePath));
                while (!stopped && (seconds == 0 || started.Elapsed < TimeSpan.FromSeconds(seconds)))
                {
                    var frameStart = started.Elapsed.TotalMilliseconds;
                    var renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    lastScheduleMs = lastSuccessfulFrameTimestamp == 0 ? 0 :
                        System.Diagnostics.Stopwatch.GetElapsedTime(lastSuccessfulFrameTimestamp, renderStart).TotalMilliseconds;
                    var data = dataPump.Current;
                    var now = DateTimeOffset.UtcNow;
                    var output = colorPreviewStore.Resolve(settingsStore.Load().ColorCalibration, now);
                    var targetChanged = pacer.Begin(data, now);
                    if (targetChanged) staticGate.Reset();
                    if (pacer.Target == 0 && !staticGate.NeedsRender(data, output, frameStart))
                    {
                        await Task.Delay(100);
                        continue;
                    }

                    try
                    {
                        renderer.RenderInto(
                            renderedFrame,
                            data.Snapshot, data.Metrics, data.Settings.Theme,
                            pacer.Target == 0 ? 0 : frameStart / 1000d,
                            data.CustomTheme,
                            PetRenderOptions.FromSettings(
                                data.Settings, data.ActivePetId),
                            output);
                    }
                    catch (Exception renderError)
                    {
                        AppLog.Write(renderError, "dashboard render");
                        Buffer.BlockCopy(fallbackFrame, 0, renderedFrame, 0,
                            FrameEncoder.FrameByteCount);
                    }

                    if (pacer.Target == 0 && !staticGate.Changed(renderedFrame, data, output, frameStart))
                    {
                        await Task.Delay(100);
                        continue;
                    }
                    var writeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                    lastRenderMs = System.Diagnostics.Stopwatch.GetElapsedTime(renderStart, writeStarted).TotalMilliseconds;
                    try
                    {
                        dashboardDevice.SendFrame(renderedFrame);
                    }
                    catch (Exception writeError)
                    {
                        usbWriteFailures++;
                        lastTransportError = SafeErrorMessage(writeError);
                        lastTransportErrorAt = DateTimeOffset.Now;
                        if (recoveryPolicy.WriteFailed(started.Elapsed) is { } failure)
                            throw new DisplayModeWatchdogException(failure);
                        throw;
                    }
                    lastUsbWriteMilliseconds = System.Diagnostics.Stopwatch
                        .GetElapsedTime(writeStarted).TotalMilliseconds;
                    maxUsbWriteMilliseconds = Math.Max(
                        maxUsbWriteMilliseconds, lastUsbWriteMilliseconds);
                    if (lastUsbWriteMilliseconds >= DisplayRecoveryPolicy.SlowWriteMs) slowUsbWrites++;

                    var frameTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (lastSuccessfulFrameTimestamp != 0)
                    {
                        lastFrameGapMilliseconds = System.Diagnostics.Stopwatch
                            .GetElapsedTime(lastSuccessfulFrameTimestamp, frameTimestamp)
                            .TotalMilliseconds;
                        maxFrameGapMilliseconds = Math.Max(
                            maxFrameGapMilliseconds, lastFrameGapMilliseconds);
                        if (lastFrameGapMilliseconds >= 1000 &&
                            DateTimeOffset.Now - lastFrameGapLog > TimeSpan.FromMinutes(1))
                        {
                            AppLog.Write(new TimeoutException(
                                    $"Successful frame gap was {lastFrameGapMilliseconds:0} ms. " +
                                    $"Render {lastRenderMs:0} ms, scheduling gap {lastScheduleMs:0} ms. " +
                                    $"USB write was {lastUsbWriteMilliseconds:0} ms; " +
                                    $"latest data refresh was {data.LastRefreshMilliseconds:0} ms."),
                                "frame gap");
                            lastFrameGapLog = DateTimeOffset.Now;
                        }
                    }
                    lastSuccessfulFrameTimestamp = frameTimestamp;
                    framesSent++;
                    lastFrameAt = DateTimeOffset.Now;

                    if (recoveryPolicy.WriteCompleted(started.Elapsed, lastUsbWriteMilliseconds) is { } reason)
                        throw new DisplayModeWatchdogException(reason);

                    var measuring = pacer.Actual == 0;
                    pacer.Sent(started.Elapsed.TotalMilliseconds, lastRenderMs + lastUsbWriteMilliseconds);
                    if (targetChanged || (measuring && pacer.Actual > 0) || started.Elapsed >= nextStatusWrite)
                    {
                        TrySaveRuntime(runtimeStore, BuildRuntimeStatus(
                            DashboardConnectionState.Connected, dashboardDevice.DevicePath));
                        nextStatusWrite = started.Elapsed + TimeSpan.FromSeconds(10);
                    }
                    await Task.Delay(pacer.DelayMs(frameStart, started.Elapsed.TotalMilliseconds));
                }
            }
            catch (DisplayModeWatchdogException watchdogRecovery)
            {
                displayModeRecoveries++;
                lastDisplayRecoveryReason = watchdogRecovery.Message;
                lastDisplayRecoveryAt = DateTimeOffset.Now;
                AppLog.Write(watchdogRecovery, "display mode watchdog");
                lastTransportError = watchdogRecovery.Message;
                lastTransportErrorAt = DateTimeOffset.Now;
                var hardwareRecoveryRequested = await RequestHardwareRecoveryAsync();
                if (!hardwareRecoveryRequested)
                {
                    AppLog.Write(new InvalidOperationException(
                            "无法启动高权限 USB 设备恢复任务。请重新安装最新版本并允许 UAC 授权。"),
                        "display device recovery request");
                }
                TrySaveRuntime(runtimeStore, BuildRuntimeStatus(
                    DashboardConnectionState.WaitingForDevice,
                    currentError: hardwareRecoveryRequested
                        ? "正在重启水冷屏 USB 设备：" + watchdogRecovery.Message
                        : "正在软恢复屏幕实时显示模式：" + watchdogRecovery.Message));
                await Task.Delay(hardwareRecoveryRequested ? 2500 : 350);
            }
            catch (Exception connectionError)
            {
                if (DateTimeOffset.Now - lastErrorLog > TimeSpan.FromMinutes(1))
                {
                    AppLog.Write(connectionError, "USB reconnect loop");
                    lastErrorLog = DateTimeOffset.Now;
                }
                lastTransportError = SafeErrorMessage(connectionError);
                lastTransportErrorAt = DateTimeOffset.Now;
                TrySaveRuntime(runtimeStore, BuildRuntimeStatus(
                    DashboardConnectionState.WaitingForDevice,
                    currentError: lastTransportError));
                await Task.Delay(2000);
            }
        }
        TrySaveRuntime(runtimeStore, BuildRuntimeStatus(DashboardConnectionState.Stopped));
        return 0;
    }

    using var device = WinUsbDevice.OpenB240Gt();
    Console.WriteLine($"已连接：{device.DevicePath}");
    device.InitializeDisplay();

    if (demo)
    {
        var seconds = ReadIntOption(args, "--seconds", 10, 1, 3600);
        var fps = ReadIntOption(args, "--fps", 20, 1, 30);
        Console.WriteLine($"动态推流：{fps} FPS，{seconds} 秒……");
        var started = System.Diagnostics.Stopwatch.StartNew();
        var frameNumber = 0;
        while (started.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            device.SendFrame(FrameEncoder.CreateAnimatedTestPattern(frameNumber++));
            var target = TimeSpan.FromSeconds((double)frameNumber / fps);
            var remaining = target - started.Elapsed;
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining);
        }
        Console.WriteLine($"动态推流完成，共 {frameNumber} 帧。");
        return 0;
    }

    device.SendFrame(frame);
    Console.WriteLine("480×480 BGR565 帧已发送。");

    if (args.Contains("--hold"))
    {
        Console.WriteLine("正在保持画面，按 Ctrl+C 退出……");
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync())
            device.SendFrame(frame);
    }

    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"错误：{error.Message}");
    WriteErrorLog(error, "fatal");
    return 1;
}
finally
{
    dashboardMutex?.Dispose();
}

static int ReadIntOption(string[] arguments, string name, int fallback, int minimum, int maximum)
{
    var index = Array.IndexOf(arguments, name);
    if (index < 0)
        return fallback;
    if (index + 1 >= arguments.Length || !int.TryParse(arguments[index + 1], out var value))
        throw new ArgumentException($"{name} 后需要整数。");
    return Math.Clamp(value, minimum, maximum);
}

static double ReadDoubleOption(string[] arguments, string name, double fallback, double minimum, double maximum)
{
    var index = Array.IndexOf(arguments, name);
    if (index < 0)
        return fallback;
    if (index + 1 >= arguments.Length || !double.TryParse(arguments[index + 1], out var value))
        throw new ArgumentException($"{name} 后需要数字。");
    return Math.Clamp(value, minimum, maximum);
}

static string ReadStringOption(string[] arguments, string name, string fallback)
{
    var index = Array.IndexOf(arguments, name);
    if (index < 0)
        return fallback;
    if (index + 1 >= arguments.Length || string.IsNullOrWhiteSpace(arguments[index + 1]))
        throw new ArgumentException($"{name} 后需要文本。");
    return arguments[index + 1].Trim();
}

static SystemMetrics EmptySystemMetrics() => new(
    0, 0, 0, 0, 0, TimeSpan.FromMilliseconds(Environment.TickCount64));

static void TrySaveRuntime(
    DashboardRuntimeStatusStore store, DashboardRuntimeStatus status)
{
    try { store.Save(status); }
    catch (Exception error) { AppLog.Write(error, "runtime status write"); }
}

static string SafeErrorMessage(Exception error)
{
    var message = string.Join(' ', error.Message.Split(
        (char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    return message.Length <= 240 ? message : message[..239] + "…";
}

static async Task<bool> RequestHardwareRecoveryAsync()
{
    using var process = new System.Diagnostics.Process
    {
        StartInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "schtasks.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }
    };
    process.StartInfo.ArgumentList.Add("/Run");
    process.StartInfo.ArgumentList.Add("/TN");
    process.StartInfo.ArgumentList.Add(AppPaths.DeviceRecoveryTaskName);
    try
    {
        if (!process.Start())
            return false;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(timeout.Token);
        await Task.WhenAll(stdout, stderr);
        return process.ExitCode == 0;
    }
    catch (Exception error) when (error is not OperationCanceledException)
    {
        AppLog.Write(error, "start display device recovery task");
        return false;
    }
    catch (OperationCanceledException)
    {
        try { process.Kill(true); }
        catch { }
        return false;
    }
}

static void WriteErrorLog(Exception error, string context)
{
    AppLog.Write(error, context);
}
