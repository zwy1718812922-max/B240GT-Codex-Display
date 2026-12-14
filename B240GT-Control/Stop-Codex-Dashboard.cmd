@echo off
setlocal
set "B240GT_STOP_TARGET=%~dp0publish\B240GT-Control.exe"
if exist "%~dp0B240GT-Control.exe" set "B240GT_STOP_TARGET=%~dp0B240GT-Control.exe"
powershell.exe -NoProfile -NonInteractive -Command "$expected=[IO.Path]::GetFullPath($env:B240GT_STOP_TARGET); Get-CimInstance Win32_Process -Filter 'Name = ''B240GT-Control.exe''' | Where-Object { $_.ExecutablePath -eq $expected -and $_.CommandLine -match '(?:^|\s)--dashboard(?:\s|$)' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop }"
