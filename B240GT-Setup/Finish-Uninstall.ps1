# Runs outside the installation directory so the uninstaller can exit before cleanup.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$installerLock = [Threading.Mutex]::new($false, 'Local\B240GT-Codex-Display-Installer')
$ownsLock = $false
try {
    $parentProcess = Get-Process -Id ([int]$env:B240GT_UNINSTALL_PID) -ErrorAction SilentlyContinue
    if ($parentProcess -and -not $parentProcess.WaitForExit(30000)) { throw '卸载器尚未退出，请重试。' }
    try { $ownsLock = $installerLock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $ownsLock = $true }
    if (-not $ownsLock) { throw '另一个安装程序正在运行。' }
    $tasks = Get-ScheduledTask -TaskPath '\' | Where-Object {
        $_.TaskName -in @('B240GT Codex Quota Display', 'B240GT Codex Display Device Recovery')
    }
    if ($tasks) { throw '仍有运行所需的计划任务，请重新卸载。' }
    $desktop = [Environment]::GetFolderPath('DesktopDirectory')
    $programs = [Environment]::GetFolderPath('Programs')
    $menu = Join-Path $programs 'B240GT Codex Display'
    foreach ($shortcut in @(
        (Join-Path $desktop 'Codex 水冷屏控制中心.lnk'),
        (Join-Path $desktop 'B240GT Codex 显示控制中心.lnk'),
        (Join-Path $programs 'B240GT Codex 显示控制中心.lnk'),
        (Join-Path $menu 'B240GT Codex 显示控制中心.lnk')
    )) {
        if (Test-Path -LiteralPath $shortcut -PathType Leaf) { Remove-Item -LiteralPath $shortcut -Force }
    }
    if ((Test-Path -LiteralPath $menu -PathType Container) -and -not (Get-ChildItem -LiteralPath $menu -Force)) {
        [IO.Directory]::Delete($menu)
    }

    $recovery = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'B240GT Codex Display Recovery'
    $install = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\B240GT-Control'
    foreach ($expected in @($recovery,$install)) {
        if (-not (Test-Path -LiteralPath $expected -PathType Container)) { continue }
        $target = Get-Item -LiteralPath $expected -Force
        if ($target.FullName -ne [IO.Path]::GetFullPath($expected) -or
            $target.Attributes -band [IO.FileAttributes]::ReparsePoint -or
            (Get-ChildItem -LiteralPath $target.FullName -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
            throw "目录中存在链接，无法自动清理 $expected"
        }
        for ($attempt=0; $attempt -lt 6; $attempt++) {
            try {
                Remove-Item -LiteralPath $target.FullName -Recurse -Force
                break
            } catch {
                if ($attempt -eq 5) { throw }
                Start-Sleep -Milliseconds 500
            }
        }
        if (Test-Path -LiteralPath $expected) { throw "未能删除 $expected" }
    }
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree(
        'Software\Microsoft\Windows\CurrentVersion\Uninstall\B240GT-Codex-Display', $false)
    [void][Windows.Forms.MessageBox]::Show('B240GT Codex Display 已卸载。','卸载完成','OK','Information')
} catch {
    [void][Windows.Forms.MessageBox]::Show($_.Exception.Message,'卸载未完成','OK','Error')
} finally {
    if ($ownsLock) { $installerLock.ReleaseMutex() }
    $installerLock.Dispose()
}
