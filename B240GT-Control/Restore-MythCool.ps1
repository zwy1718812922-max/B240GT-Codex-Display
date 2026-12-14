$ErrorActionPreference = 'Stop'
$task = Get-ScheduledTask -TaskName 'B240GT Codex Quota Display' -TaskPath '\' -ErrorAction SilentlyContinue
if ($task) {
    if ($task.State -eq 'Running') { Stop-ScheduledTask -InputObject $task }
    Unregister-ScheduledTask -InputObject $task -Confirm:$false
}
$installed = Join-Path $env:LOCALAPPDATA 'Programs\B240GT-Control\B240GT-Control.exe'
Get-CimInstance Win32_Process -Filter "Name = 'B240GT-Control.exe'" |
    Where-Object { $_.ExecutablePath -eq $installed -and $_.CommandLine -match '(?:^|\s)--dashboard(?:\s|$)' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop }
Write-Host 'Dedicated Codex display has been disabled. Myth.Cool can use the screen again.'
