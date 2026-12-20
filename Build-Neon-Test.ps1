param([ValidateSet('NeonReactor','CelestialGold')][string]$Theme = 'NeonReactor')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'B240GT-Control'
$version = [version]([xml](Get-Content (Join-Path $project 'B240GT-Control.csproj'))).Project.PropertyGroup.Version
$prefix = if ($Theme -eq 'CelestialGold') { 'Celestial-Task-Test-' } else { 'Neon-Reactor-Test-' }
$output = Join-Path $root ('release\' + $prefix + $version.ToString(3))
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$stagingName = 'b240gt-neon-preview-' + [guid]::NewGuid().ToString('N')
$staging = Join-Path $tempRoot $stagingName
$published = Join-Path $staging 'portable'
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    # Keep all intermediate output outside the source tree, even after a release build.
    $publishArgs = @(
        'publish', (Join-Path $project 'B240GT-Control.csproj'),
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true', '--artifacts-path', $staging,
        '--configfile', (Join-Path $root 'NuGet.Config'), '-o', $published
    )
    dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "Preview publish failed: $LASTEXITCODE" }
    # The native Skia debugging symbols alone exceed 96 MiB. Only ship runtime files.
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    Get-ChildItem -LiteralPath $published | Where-Object { $_.Extension -ne '.pdb' } |
        Copy-Item -Destination $output -Recurse -Force
}
finally {
    $directory = Get-Item -LiteralPath $staging -Force
    if ($directory.FullName -ne [IO.Path]::GetFullPath((Join-Path $tempRoot $stagingName)) -or
        $directory.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected preview build directory: $staging"
    }
    Remove-Item -LiteralPath $directory.FullName -Force -Recurse
}
Set-Content -LiteralPath (Join-Path $output 'theme-test.flag') -Encoding ascii -Value $Theme
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $output -Force
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination $output -Force
$settings = Join-Path $env:LOCALAPPDATA 'Programs\B240GT-Control\dashboard-settings.json'
if (Test-Path -LiteralPath $settings) {
    Copy-Item -LiteralPath $settings -Destination (Join-Path $output 'preview-settings.json') -Force
}
$launcher = if ($Theme -eq 'CelestialGold') { '启动玄金天象测试.cmd' } else { '启动霓虹反应堆测试.cmd' }
Set-Content -LiteralPath (Join-Path $output $launcher) -Encoding ascii -Value @(
    '@echo off', ('start "" "%~dp0B240GT-Control.exe" --theme-test --theme ' + $Theme))
Set-Content -LiteralPath (Join-Path $output '使用说明.txt') -Encoding utf8 -Value @(
    '双击本目录内的启动测试.cmd或 B240GT-Control.exe 即可预览。',
    '无需安装，无需管理员权限，不连接水冷屏，不影响已安装的程序。',
    '默认读取本地日志中的最新任务、真实额度与 Token；取消“同步最新任务数据”可使用演示数据。',
    '生成估速使用已完成模型输出段的 Token / 计时，不包含工具执行和等待；不是逐 Token 的瞬时测速。缺少计时显示 --。',
    '支持暂停/继续、0.5–2 倍速度、0–100% 额度、跳到 24 小时、从头播放。',
    '宠物使用你当前选择的宠物；自定义宠物依赖本机原有宠物目录。',
    '请保留整个文件夹，尤其 assets 目录和 theme-test.flag。')
$hash = Get-FileHash -LiteralPath (Join-Path $output 'B240GT-Control.exe') -Algorithm SHA256
if ($Theme -eq 'CelestialGold') {
    Add-Content -LiteralPath (Join-Path $output '使用说明.txt') -Encoding utf8 -Value @(
        '本轮持续工作时平滑加速：约30秒2倍、60秒3倍、90秒4倍封顶；等待或完成时平滑降速。',
        '取消同步最新任务数据，再点击“预演思考90秒”即可快速比较高速效果；从头播放恢复低速。')
}
Set-Content -LiteralPath (Join-Path $output 'SHA256.txt') -Encoding ascii -Value ($hash.Hash + '  B240GT-Control.exe')
Write-Output "Preview ready: $output"
