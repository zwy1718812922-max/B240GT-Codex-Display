using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Win32;

namespace B240GTSetup;

internal static class Program
{
    internal const string TaskName = "B240GT Codex Quota Display";
    internal const string RecoveryTaskName = "B240GT Codex Display Device Recovery";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\B240GT-Codex-Display";
    private const string InstallerMutex = @"Local\B240GT-Codex-Display-Installer";
    internal static readonly string InstallFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "B240GT-Control");
    internal static readonly string RecoveryInstallFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "B240GT Codex Display Recovery");
    private static readonly string[] PetIds =
        ["codex", "dewey", "fireball", "hoots", "rocky", "seedy", "stacky", "bsod", "null-signal"];
    private sealed record CommandResult(int ExitCode, string Output, bool TimedOut)
    {
        public bool Success => ExitCode == 0 && !TimedOut;
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            RunUninstall();
            return;
        }
        if (args.Contains("--install-silent", StringComparer.OrdinalIgnoreCase))
        {
            try { Install(skipUsbReset: args.Contains("--skip-usb-reset", StringComparer.OrdinalIgnoreCase)); }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "B240GT-Setup-error.log"), ex.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return;
        }
        Application.Run(new InstallerForm());
    }

    internal static void Install() => Install(skipUsbReset: false);

    private static void Install(bool skipUsbReset)
    {
        using var installMutex = AcquireInstallerLock();
        var staging = Path.Combine(Path.GetTempPath(), "B240GT-Setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            ExtractPayload(staging);
            // Validate and import the bundled theme before stopping the installed app.
            var watercolorTheme = Path.Combine(staging, "theme-kit", "examples",
                "watercolor-ink.b240gt-theme");
            EnsureSuccess(RunProcess(Path.Combine(staging, "B240GT-Control.exe"),
                $"--import-theme \"{watercolorTheme}\"", dataFolder: staging), "检查水墨图片主题");
            var dashboard = TaskSnapshot.Read(TaskName);
            var recovery = TaskSnapshot.Read(RecoveryTaskName);
            var transaction = new InstallTransaction(Path.Combine(Path.GetTempPath(),
                "B240GT-Backup-" + Guid.NewGuid().ToString("N")));
            transaction.Run(() =>
            {
                if (dashboard.Running)
                    transaction.BeforeChange(() => StartDashboard(verify: false));
                StopTaskIfRunning(dashboard);
                StopInstalledProcesses();
                foreach (var source in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(staging, source);
                    var destination = Path.Combine(InstallFolder, relative);
                    // An upgrade must not overwrite an existing user-edited theme.
                    if (relative.StartsWith("themes\\", StringComparison.OrdinalIgnoreCase) && File.Exists(destination))
                        continue;
                    transaction.ReplaceFile(source, destination);
                }
                transaction.ReplaceFile(Path.Combine(staging, "B240GT-Control.exe"),
                    Path.Combine(RecoveryInstallFolder, "B240GT-Device-Recovery.exe"));
                CreateShortcuts(transaction);
                transaction.BeforeChange(dashboard.Restore);
                CreateScheduledTask(dashboard.AutoStart);
                transaction.BeforeChange(recovery.Restore);
                CreateRecoveryScheduledTask();
                transaction.BeforeChange(CaptureUninstaller());
                RegisterUninstaller(Path.Combine(InstallFolder, "Uninstall-B240GT-Codex-Display.exe"));
                if (!skipUsbReset)
                {
                    EnsureSuccess(RunProcess("schtasks.exe", $"/Run /TN \"{RecoveryTaskName}\""),
                        "重启水冷屏 USB 设备");
                    Thread.Sleep(2500);
                }
                transaction.BeforeChange(() =>
                {
                    StopTaskIfRunning(TaskSnapshot.Read(TaskName));
                    StopInstalledProcesses();
                });
                StartDashboard(verify: true);
            });
            RefreshShellIcons();
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            catch { }
            installMutex.ReleaseMutex();
        }
    }

    private static void ExtractPayload(string staging)
    {
        Extract("Payload.B240GT-Control.exe", Path.Combine(staging, "B240GT-Control.exe"));
        Extract("Payload.LICENSE", Path.Combine(staging, "LICENSE"));
        Extract("Payload.THIRD-PARTY-NOTICES.md", Path.Combine(staging, "THIRD-PARTY-NOTICES.md"));
        Extract("Payload.b240gt-codex-icon-v202.ico",
            Path.Combine(staging, "assets", "b240gt-codex-icon-v202.ico"));
        foreach (var petId in PetIds)
            Extract($"Payload.pet-{petId}.webp",
                Path.Combine(staging, "assets", $"pet-{petId}.webp"));
        Extract("Payload.theme-design-standard.txt",
            Path.Combine(staging, "theme-kit", "THEME-DESIGN-STANDARD.zh-CN.md"));
        Extract("Payload.b240gt-theme.schema.json",
            Path.Combine(staging, "theme-kit", "b240gt-theme.schema.json"));
        Extract("Payload.neon-grid.json",
            Path.Combine(staging, "theme-kit", "examples", "neon-grid.json"));
        Extract("Payload.terminal-matrix-v3.json",
            Path.Combine(staging, "theme-kit", "examples", "terminal-matrix-v3.json"));
        Extract("Payload.watercolor-ink.b240gt-theme",
            Path.Combine(staging, "theme-kit", "examples", "watercolor-ink.b240gt-theme"));

        foreach (var resource in System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames()
                     .Where(name => name.StartsWith("Payload.themes.", StringComparison.Ordinal)))
            Extract(resource, Path.Combine(staging, "assets", "themes", resource["Payload.themes.".Length..]));

        foreach (var resource in System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames()
                     .Where(name => name.StartsWith("Payload.fonts.", StringComparison.Ordinal)))
            Extract(resource, Path.Combine(staging, "assets", "fonts", resource["Payload.fonts.".Length..]));

        File.Copy(Environment.ProcessPath!,
            Path.Combine(staging, "Uninstall-B240GT-Codex-Display.exe"), true);
    }

    private static Mutex AcquireInstallerLock()
    {
        var mutex = new Mutex(false, InstallerMutex);
        try
        {
            if (mutex.WaitOne(0)) return mutex;
        }
        catch (AbandonedMutexException) { return mutex; }
        mutex.Dispose();
        throw new InvalidOperationException("另一个安装、升级或卸载正在进行。");
    }

    private sealed record TaskSnapshot(string Name, string? Xml, bool Running, bool AutoStart)
    {
        public static TaskSnapshot Read(string name)
        {
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
            scheduler.Connect();
            try
            {
                dynamic task = scheduler.GetFolder("\\").GetTask(name);
                string xml = task.Xml;
                return new TaskSnapshot(name, xml, (int)task.State == 4, LogonEnabled(xml));
            }
            // The COM projection maps ERROR_FILE_NOT_FOUND to FileNotFoundException on .NET 10.
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002))
            {
                return new TaskSnapshot(name, null, false, true);
            }
        }

        public void Restore()
        {
            if (Xml is not null)
                RegisterTaskXml(Name, Xml);
            else
                DeleteTaskIfPresent(Name);
        }
    }

    internal static bool LogonEnabled(string xml)
    {
        var task = XElement.Parse(xml);
        var ns = task.Name.Namespace;
        return ((bool?)task.Element(ns + "Settings")?.Element(ns + "Enabled") ?? true) &&
            task.Element(ns + "Triggers")?.Elements(ns + "LogonTrigger")
                .Any(trigger => (bool?)trigger.Element(ns + "Enabled") ?? true) == true;
    }

    private static void StopTaskIfRunning(TaskSnapshot task)
    {
        if (!task.Running) return;
        var result = RunProcess("schtasks.exe", $"/End /TN \"{task.Name}\"");
        if (!result.Success && TaskSnapshot.Read(task.Name).Running)
            EnsureSuccess(result, "停止计划任务");
    }

    private static void DeleteTaskIfPresent(string name)
    {
        var task = TaskSnapshot.Read(name);
        if (task.Xml is null) return;
        StopTaskIfRunning(task);
        EnsureSuccess(RunProcess("schtasks.exe", $"/Delete /TN \"{name}\" /F"), "删除计划任务");
        if (TaskSnapshot.Read(name).Xml is not null)
            throw new IOException($"无法移除计划任务 {name}");
    }

    private static void StartDashboard(bool verify)
    {
        var startedAt = DateTimeOffset.UtcNow;
        EnsureSuccess(RunProcess("schtasks.exe", $"/Run /TN \"{TaskName}\""), "启动后台显示");
        if (!verify) return;
        var watch = Stopwatch.StartNew();
        var expected = Path.Combine(InstallFolder, "B240GT-Control.exe");
        while (watch.Elapsed < TimeSpan.FromSeconds(20))
        {
            try
            {
                using var status = JsonDocument.Parse(File.ReadAllText(Path.Combine(InstallFolder, "runtime-status.json")));
                var root = status.RootElement;
                if (root.TryGetProperty("UpdatedAt", out var updated) && updated.GetDateTimeOffset() >= startedAt &&
                    root.TryGetProperty("State", out var state) && state.GetInt32() is 1 or 2 &&
                    root.TryGetProperty("ProcessId", out var pid))
                {
                    using var process = Process.GetProcessById(pid.GetInt32());
                    if (string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
                        return;
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or ArgumentException
                or InvalidOperationException or System.ComponentModel.Win32Exception or FormatException) { }
            Thread.Sleep(250);
        }
        throw new TimeoutException("未收到新版后台显示的启动确认。");
    }

    private static Action CaptureUninstaller()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (key is null) return () => Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        var entries = key.GetValueNames().Select(name =>
            (Name: name, Value: key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, Kind: key.GetValueKind(name))).ToArray();
        return () =>
        {
            using var restored = Registry.CurrentUser.CreateSubKey(UninstallKey);
            foreach (var name in restored.GetValueNames().Except(entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase))
                restored.DeleteValue(name, false);
            foreach (var item in entries)
                restored.SetValue(item.Name, item.Value, item.Kind);
        };
    }

    private static void RegisterTaskXml(string name, string xml)
    {
        var xmlPath = Path.Combine(Path.GetTempPath(), "B240GT-Task-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            EnsureSuccess(RunProcess("schtasks.exe", $"/Create /TN \"{name}\" /XML \"{xmlPath}\" /F"), "注册计划任务 " + name);
        }
        finally { File.Delete(xmlPath); }
    }

    private static void StopInstalledProcesses()
    {
        var expected = Path.GetFullPath(Path.Combine(InstallFolder, "B240GT-Control.exe"));
        foreach (var process in Process.GetProcessesByName("B240GT-Control"))
        {
            try
            {
                var executable = process.MainModule?.FileName;
                if (executable is null ||
                    !Path.GetFullPath(executable).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    continue;
                process.Kill();
                if (!process.WaitForExit(5000))
                    throw new TimeoutException("旧版程序仍在运行。");
            }
            catch (InvalidOperationException) when (process.HasExited) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
            finally { process.Dispose(); }
        }
    }

    internal static void LaunchController()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(InstallFolder, "B240GT-Control.exe"),
            Arguments = "--control",
            WorkingDirectory = InstallFolder,
            UseShellExecute = true
        });
    }

    private static void Extract(string resourceName, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"安装资源缺失：{resourceName}");
        using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
    }

    private static void CreateScheduledTask(bool autoStart)
    {
        var executable = Path.Combine(InstallFolder, "B240GT-Control.exe");
        var userSid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("无法获取当前 Windows 用户标识。");
        RegisterTaskXml(TaskName, BuildDashboardTaskXml(executable, userSid, autoStart));
    }

    internal static string BuildDashboardTaskXml(string executable, string userSid, bool autoStart)
    {
        var taskSecurity = $"O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;{userSid})";
        return $"""
                  <?xml version="1.0" encoding="UTF-16"?>
                  <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                    <RegistrationInfo>
                      <Description>Invisible dedicated Valkyrie B240-GT Codex display.</Description>
                      <SecurityDescriptor>{taskSecurity}</SecurityDescriptor>
                    </RegistrationInfo>
                    <Triggers><LogonTrigger id="B240GTLogon"><Enabled>{(autoStart ? "true" : "false")}</Enabled><UserId>{userSid}</UserId></LogonTrigger></Triggers>
                    <Principals><Principal id="Author"><UserId>{userSid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
                    <Settings>
                      <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                      <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                      <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                      <StartWhenAvailable>true</StartWhenAvailable>
                      <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                      <AllowHardTerminate>true</AllowHardTerminate>
                      <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                      <RestartOnFailure><Interval>PT1M</Interval><Count>999</Count></RestartOnFailure>
                      <Enabled>true</Enabled>
                    </Settings>
                    <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(executable)}</Command><Arguments>--dashboard</Arguments><WorkingDirectory>{System.Security.SecurityElement.Escape(InstallFolder)}</WorkingDirectory></Exec></Actions>
                  </Task>
                  """;
    }

    private static void CreateRecoveryScheduledTask()
    {
        var userSid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("无法获取当前 Windows 用户标识。");
        var recoveryExecutable = Path.Combine(
            RecoveryInstallFolder, "B240GT-Device-Recovery.exe");
        RegisterTaskXml(RecoveryTaskName, BuildRecoveryTaskXml(recoveryExecutable, userSid));
    }

    internal static string BuildRecoveryTaskXml(string recoveryExecutable, string userSid)
    {
        var taskSecurity = $"O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;{userSid})";
        return $"""
                  <?xml version="1.0" encoding="UTF-16"?>
                  <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                    <RegistrationInfo>
                      <Description>Power-cycles only the Valkyrie B240-GT display device after a silent firmware reset.</Description>
                      <SecurityDescriptor>{taskSecurity}</SecurityDescriptor>
                    </RegistrationInfo>
                    <Triggers />
                    <Principals><Principal id="Author"><UserId>{userSid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
                    <Settings>
                      <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                      <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                      <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                      <AllowHardTerminate>true</AllowHardTerminate>
                      <ExecutionTimeLimit>PT30S</ExecutionTimeLimit>
                      <Hidden>true</Hidden>
                      <Enabled>true</Enabled>
                    </Settings>
                    <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(recoveryExecutable)}</Command><Arguments>--cycle-usb-port</Arguments></Exec></Actions>
                  </Task>
                  """;
    }

    private static void CreateShortcuts(InstallTransaction transaction)
    {
        var executable = Path.Combine(InstallFolder, "B240GT-Control.exe");
        var icon = Path.Combine(InstallFolder, "assets", "b240gt-codex-icon-v202.ico");
        var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "B240GT Codex 显示控制中心.lnk");
        var startMenuFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "B240GT Codex Display");
        Directory.CreateDirectory(startMenuFolder);
        var startMenu = Path.Combine(startMenuFolder, "B240GT Codex 显示控制中心.lnk");
        var legacyStartMenu = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs",
            "B240GT Codex 显示控制中心.lnk");
        foreach (var shortcut in new[] { desktop, startMenu, legacyStartMenu })
        {
            transaction.ProtectFile(shortcut);
            CreateShortcut(shortcut, executable, "--control", InstallFolder, icon);
        }
    }

    private static void CreateShortcut(
        string shortcutPath, string targetPath, string arguments,
        string workingDirectory, string iconPath)
    {
        var script = "$ErrorActionPreference='Stop';" +
                     $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{EscapePs(shortcutPath)}');" +
                     $"$s.TargetPath='{EscapePs(targetPath)}';$s.Arguments='{EscapePs(arguments)}';" +
                     $"$s.WorkingDirectory='{EscapePs(workingDirectory)}';$s.IconLocation='{EscapePs(iconPath)},0';$s.Save()";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        EnsureSuccess(RunProcess("powershell.exe",
            $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}"),
            "创建快捷方式");
    }

    private static string EscapePs(string value) => value.Replace("'", "''");

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(
        uint eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void RefreshShellIcons()
    {
        const uint associationChanged = 0x08000000;
        const uint idList = 0x0000;
        SHChangeNotify(associationChanged, idList, IntPtr.Zero, IntPtr.Zero);
    }

    private static void RegisterUninstaller(string uninstallPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "B240GT Codex Display");
        key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "4.9.0");
        key.SetValue("Publisher", "B240GT Codex Display Project");
        key.SetValue("InstallLocation", InstallFolder);
        key.SetValue("DisplayIcon", Path.Combine(InstallFolder, "B240GT-Control.exe"));
        key.SetValue("UninstallString", $"\"{uninstallPath}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void RunUninstall()
    {
        if (MessageBox.Show("确定卸载 B240GT Codex Display？\n已导入的自定义主题也会被删除。",
                "卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        try
        {
            using var installerLock = AcquireInstallerLock();
            try
            {
                DeleteTaskIfPresent(TaskName);
                DeleteTaskIfPresent(RecoveryTaskName);
                StopInstalledProcesses();
                using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Finish-Uninstall.ps1")
                    ?? throw new InvalidOperationException("缺少卸载组件。");
                using var reader = new StreamReader(source, Encoding.UTF8);
                var command = Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd()));
                var cleanup = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    WorkingDirectory = Environment.SystemDirectory,
                    Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {command}",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                cleanup.Environment["B240GT_UNINSTALL_PID"] = Environment.ProcessId.ToString();
                using var helper = Process.Start(cleanup) ?? throw new IOException("无法启动卸载清理。");
            }
            finally { installerLock.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "卸载未完成", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static CommandResult RunProcess(
        string fileName, string arguments, int timeoutMilliseconds = 15000, string? dataFolder = null)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        if (dataFolder is not null)
            process.StartInfo.Environment["B240GT_DATA_DIR"] = dataFolder;
        if (!process.Start())
            return new CommandResult(-1, "无法启动系统命令", false);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMilliseconds))
        {
            try { process.Kill(true); }
            catch { }
            return new CommandResult(-1, "命令执行超时", true);
        }
        Task.WaitAll(stdout, stderr);
        return new CommandResult(process.ExitCode, stdout.Result + stderr.Result, false);
    }

    private static void EnsureSuccess(CommandResult result, string action)
    {
        if (result.Success)
            return;
        var details = result.Output.Trim();
        if (details.Length > 300)
            details = details[..300] + "…";
        throw new InvalidOperationException(
            $"{action}失败（{(result.TimedOut ? "超时" : $"代码 {result.ExitCode}")}）" +
            (string.IsNullOrWhiteSpace(details) ? "。" : $"：{details}"));
    }
}

internal sealed class InstallerForm : Form
{
    private readonly Button _install = new();
    private readonly Label _status = new();
    private readonly CheckBox _launch = new();

    public InstallerForm()
    {
        Text = "安装 B240GT Codex Display";
        ClientSize = new Size(620, 390);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(10, 14, 22);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 10F);
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        var appIcon = new PictureBox
        {
            Location = new Point(34, 34), Size = new Size(92, 92),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = Icon?.ToBitmap()
        };
        Controls.Add(appIcon);
        Controls.Add(Label("B240GT CODEX DISPLAY", 22F, FontStyle.Bold, 148, 34, 420, 42));
        var subtitle = Label("Valkyrie 480×480 水冷屏实时仪表盘", 11F, FontStyle.Regular, 150, 83, 420, 30);
        subtitle.ForeColor = Color.FromArgb(145, 164, 194);
        Controls.Add(subtitle);

        var panel = new Panel { Location = new Point(34, 150), Size = new Size(552, 132), BackColor = Color.FromArgb(18, 25, 39) };
        Controls.Add(panel);
        panel.Controls.Add(Label($"✓ {B240GTControl.BuiltInThemeCatalog.Count} 套内置动态主题", 11F, FontStyle.Regular, 20, 16, 240, 26));
        panel.Controls.Add(Label("✓ JSON 与图片主题包", 11F, FontStyle.Regular, 286, 16, 240, 26));
        panel.Controls.Add(Label("✓ 九个 Codex 官方宠物", 11F, FontStyle.Regular, 20, 48, 240, 26));
        panel.Controls.Add(Label("✓ 自动跟随、拖动与四角定位", 11F, FontStyle.Regular, 286, 48, 250, 26));
        panel.Controls.Add(Label("✓ Codex 额度与任务状态", 11F, FontStyle.Regular, 20, 80, 240, 26));
        panel.Controls.Add(Label("✓ USB 拔插自动重连", 11F, FontStyle.Regular, 286, 80, 240, 26));
        var path = Label($"安装位置：{Program.InstallFolder}", 8F, FontStyle.Regular, 20, 107, 510, 20);
        path.ForeColor = Color.FromArgb(120, 140, 170);
        panel.Controls.Add(path);

        _launch.Text = "安装完成后打开控制中心";
        _launch.Checked = true;
        _launch.Location = new Point(34, 300);
        _launch.Size = new Size(250, 28);
        Controls.Add(_launch);

        _install.Text = "安装";
        _install.Location = new Point(388, 298);
        _install.Size = new Size(198, 46);
        _install.FlatStyle = FlatStyle.Flat;
        _install.FlatAppearance.BorderSize = 0;
        _install.BackColor = Color.FromArgb(47, 213, 237);
        _install.ForeColor = Color.FromArgb(5, 12, 20);
        _install.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
        _install.Click += InstallClicked;
        FormClosing += (_, e) =>
        {
            if (!_install.Enabled) e.Cancel = true;
        };
        Controls.Add(_install);

        _status.Location = new Point(34, 352);
        _status.Size = new Size(552, 24);
        _status.ForeColor = Color.FromArgb(145, 164, 194);
        Controls.Add(_status);
    }

    private async void InstallClicked(object? sender, EventArgs eventArgs)
    {
        _install.Enabled = false;
        ControlBox = false;
        _status.Text = "正在安装并配置后台显示……";
        try
        {
            await Task.Run(Program.Install);
            _status.ForeColor = Color.FromArgb(94, 230, 168);
            _status.Text = "安装完成。";
            _install.Text = "完成";
            _install.Enabled = true;
            _install.Click -= InstallClicked;
            _install.Click += (_, _) => Close();
            if (_launch.Checked)
                Program.LaunchController();
        }
        catch (Exception error)
        {
            _status.ForeColor = Color.FromArgb(245, 116, 116);
            _status.Text = "安装失败：" + error.Message;
            _install.Enabled = true;
        }
        finally { ControlBox = true; }
    }

    private static Label Label(string text, float size, FontStyle style,
        int x, int y, int width, int height) => new()
    {
        Text = text, Location = new Point(x, y), Size = new Size(width, height),
        ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", size, style)
    };
}
