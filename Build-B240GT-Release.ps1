$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$app = Join-Path $root "B240GT-Control"
$setup = Join-Path $root "B240GT-Setup"
$payload = Join-Path $setup "Payload"
$release = Join-Path $root "release"
$nugetConfig = Join-Path $root "NuGet.Config"
$env:APPDATA = Join-Path $root ".build-appdata"
$env:NUGET_PACKAGES = Join-Path $env:USERPROFILE ".nuget\packages"
New-Item -ItemType Directory -Force -Path $env:APPDATA | Out-Null

dotnet restore (Join-Path $app "B240GT-Control.csproj") `
    -r win-x64 --configfile $nugetConfig --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { throw "B240GT-Control restore failed: $LASTEXITCODE" }

dotnet publish (Join-Path $app "B240GT-Control.csproj") `
    -c Release -r win-x64 --self-contained true --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o (Join-Path $app "publish")
if ($LASTEXITCODE -ne 0) { throw "B240GT-Control publish failed: $LASTEXITCODE" }

New-Item -ItemType Directory -Force -Path $payload | Out-Null
Copy-Item (Join-Path $app "publish\B240GT-Control.exe") (Join-Path $payload "B240GT-Control.exe") -Force
New-Item -ItemType Directory -Force -Path (Join-Path $payload "themes") | Out-Null
Copy-Item (Join-Path $app "assets\themes\*.png") (Join-Path $payload "themes") -Force
New-Item -ItemType Directory -Force -Path (Join-Path $payload "fonts") | Out-Null
Copy-Item (Join-Path $app "assets\fonts\*") (Join-Path $payload "fonts") -Force
Copy-Item (Join-Path $app "assets\b240gt-codex-icon.ico") (Join-Path $payload "b240gt-codex-icon-v202.ico") -Force
Get-ChildItem (Join-Path $app "assets\pet-*.webp") | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $payload $_.Name) -Force
}
Copy-Item (Join-Path $app "theme-kit\THEME-DESIGN-STANDARD.zh-CN.md") (Join-Path $payload "theme-design-standard.txt") -Force
Copy-Item (Join-Path $app "theme-kit\b240gt-theme.schema.json") (Join-Path $payload "b240gt-theme.schema.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\neon-grid.json") (Join-Path $payload "neon-grid.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\terminal-matrix-v3.json") (Join-Path $payload "terminal-matrix-v3.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\watercolor-ink.b240gt-theme") (Join-Path $payload "watercolor-ink.b240gt-theme") -Force
Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination (Join-Path $payload "LICENSE") -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") (Join-Path $payload "THIRD-PARTY-NOTICES.md") -Force

dotnet restore (Join-Path $setup "B240GT-Setup.csproj") `
    -r win-x64 --configfile $nugetConfig --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { throw "B240GT-Setup restore failed: $LASTEXITCODE" }

dotnet publish (Join-Path $setup "B240GT-Setup.csproj") `
    -c Release -r win-x64 --self-contained true --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o (Join-Path $setup "publish")
if ($LASTEXITCODE -ne 0) { throw "B240GT-Setup publish failed: $LASTEXITCODE" }

New-Item -ItemType Directory -Force -Path $release | Out-Null
Copy-Item (Join-Path $setup "publish\B240GT-Codex-Display-Setup.exe") `
    (Join-Path $release "B240GT-Codex-Display-Setup.exe") -Force
Copy-Item (Join-Path $app "theme-kit\THEME-DESIGN-STANDARD.zh-CN.md") `
    (Join-Path $release "B240GT-Theme-Design-Standard.zh-CN.md") -Force
Copy-Item (Join-Path $app "theme-kit\WEEKLY-QUOTA-THEME-DESIGN-STANDARD.zh-CN.md") `
    (Join-Path $release "B240GT-Weekly-Quota-Theme-Design-Standard.zh-CN.md") -Force
Copy-Item (Join-Path $app "theme-kit\b240gt-theme.schema.json") `
    (Join-Path $release "B240GT-Theme-Schema.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\neon-grid.json") `
    (Join-Path $release "B240GT-Example-Theme-Neon-Grid.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\terminal-matrix-v3.json") `
    (Join-Path $release "Terminal-Matrix-v3.b240gt-theme.json") -Force
Copy-Item (Join-Path $app "theme-kit\examples\watercolor-ink.b240gt-theme") `
    (Join-Path $release "Watercolor-Ink.b240gt-theme") -Force
Copy-Item (Join-Path $app "assets\b240gt-codex-icon.png") `
    (Join-Path $release "B240GT-App-Icon.png") -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") `
    (Join-Path $release "THIRD-PARTY-NOTICES.md") -Force

$hash = Get-FileHash (Join-Path $release "B240GT-Codex-Display-Setup.exe") -Algorithm SHA256
Set-Content -LiteralPath (Join-Path $release "SHA256.txt") `
    -Value ($hash.Hash + "  B240GT-Codex-Display-Setup.exe") -Encoding ascii
