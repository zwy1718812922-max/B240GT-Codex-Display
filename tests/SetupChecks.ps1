# Run in PowerShell 7 after Build-B240GT-Release.ps1. No task, registry or device is changed.
param([string]$AssemblyPath = (Join-Path $PSScriptRoot '..\B240GT-Setup\bin\Release\net10.0-windows\win-x64\B240GT-Codex-Display-Setup.dll'))
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath $AssemblyPath).ProviderPath)
$program = $assembly.GetType('B240GTSetup.Program', $true)
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$transactionType = $assembly.GetType('B240GTSetup.InstallTransaction', $true)
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$testFolder = Join-Path $tempRoot ('b240gt-install-checks-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testFolder | Out-Null
$script:checks = 0
function Confirm-InstallCheck([bool]$Condition,[string]$Name) {
    if (-not $Condition) { throw "Failed check: $Name" }
    $script:checks++
}
try {
    $resources = $assembly.GetManifestResourceNames()
    Confirm-InstallCheck ($resources -contains 'Payload.THIRD-PARTY-NOTICES.md') 'Embedded third-party notices'
    Confirm-InstallCheck ($resources -contains 'Finish-Uninstall.ps1') 'Embedded uninstall completion helper'
    $extract = Join-Path $testFolder 'extract'
    $program.GetMethod('ExtractPayload',$flags).Invoke($null,@($extract.PSObject.BaseObject))
    Confirm-InstallCheck ((Get-FileHash -LiteralPath (Join-Path $extract 'LICENSE')).Hash -eq
        (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot '..\LICENSE')).Hash) 'Installed MIT license matches source'
    $notice = Join-Path $PSScriptRoot '..\THIRD-PARTY-NOTICES.md'
    Confirm-InstallCheck ((Get-FileHash -LiteralPath (Join-Path $extract 'THIRD-PARTY-NOTICES.md')).Hash -eq
        (Get-FileHash -LiteralPath $notice).Hash) 'Unpacked notices match the original'
    $reader=[IO.StreamReader]::new($assembly.GetManifestResourceStream('Finish-Uninstall.ps1'))
    try { $cleanup=$reader.ReadToEnd() } finally { $reader.Dispose() }
    $syntaxErrors=$null
    [Management.Automation.Language.Parser]::ParseInput($cleanup,[ref]$null,[ref]$syntaxErrors) | Out-Null
    Confirm-InstallCheck ($syntaxErrors.Count -eq 0) 'Embedded uninstall helper parses'

    $logon=$program.GetMethod('LogonEnabled',$flags)
    $implicit='<Task><Triggers><LogonTrigger/></Triggers></Task>'
    $legacyOff='<Task><Settings><Enabled>false</Enabled></Settings><Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers></Task>'
    Confirm-InstallCheck ($logon.Invoke($null,@($implicit))) 'Windows omits default enabled fields'
    Confirm-InstallCheck (-not $logon.Invoke($null,@($legacyOff))) 'Legacy globally disabled task stays opted out'
    $service=New-Object -ComObject 'Schedule.Service'
    $service.Connect()
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $example=[IO.Path]::Combine($testFolder,'测试 & control.exe')
    foreach ($enabled in @($false,$true)) {
        $xml=$program.GetMethod('BuildDashboardTaskXml',$flags).Invoke($null,@($example,$sid,$enabled))
        $definition=$service.NewTask(0)
        $definition.XmlText=$xml
        Confirm-InstallCheck ($definition.Settings.Enabled -and $definition.Settings.AllowDemandStart) 'Manual start stays available'
        Confirm-InstallCheck ($definition.Triggers.Item(1).Enabled -eq $enabled -and
            $logon.Invoke($null,@($definition.XmlText)) -eq $enabled) 'Logon preference survives Windows XML round trip'
        Confirm-InstallCheck ($definition.Actions.Item(1).Path -eq $example) 'Non-ASCII task path preserved'
    }
    $recovery=$service.NewTask(0)
    $recovery.XmlText=$program.GetMethod('BuildRecoveryTaskXml',$flags).Invoke($null,@($example,$sid))
    Confirm-InstallCheck ($recovery.Triggers.Count -eq 0 -and $recovery.Actions.Item(1).Arguments -eq '--cycle-usb-port') 'Recovery task is only run on demand'
    $snapshotType=$assembly.GetType('B240GTSetup.Program+TaskSnapshot',$true)
    $missing=$snapshotType.GetMethod('Read').Invoke($null,@('B240GT-Unregistered-' + [guid]::NewGuid().ToString('N')))
    Confirm-InstallCheck ($null -eq $missing.Xml -and $missing.AutoStart) 'Missing task detected for clean install'

    $installed=Join-Path $testFolder 'installed.bin'
    $newFile=Join-Path $testFolder 'new.bin'
    $incoming=Join-Path $testFolder 'source.bin'
    $backup=[IO.Path]::Combine($testFolder,'backup')
    [IO.File]::WriteAllText($installed,'old-version')
    [IO.File]::WriteAllText($incoming,'new-version')
    $tx=[Activator]::CreateInstance($transactionType,@($backup))
    $events=[Collections.Generic.List[string]]::new()
    $failed=$false
    try {
        $tx.Run([Action]{
            $tx.BeforeChange([Action]{ $events.Add([IO.File]::ReadAllText($installed)) })
            $tx.ReplaceFile($incoming,$installed)
            $tx.ReplaceFile($incoming,$newFile)
            $tx.BeforeChange([Action]{ $events.Add('stopped') })
            throw 'simulated startup failure after new files installed'
        })
    } catch { $failed=$true }
    Confirm-InstallCheck ($failed -and $events.Count -eq 2 -and $events[0] -eq 'stopped' -and $events[1] -eq 'old-version') 'Stop new process then restore original binary before restart'
    Confirm-InstallCheck (-not (Test-Path -LiteralPath $newFile)) 'New file removed on rollback'
    Confirm-InstallCheck (-not (Test-Path -LiteralPath $backup)) 'Clean rollback releases backups'
    $locked=Join-Path $testFolder 'locked.bin'
    [IO.File]::WriteAllText($locked,'do-not-replace')
    $tx=[Activator]::CreateInstance($transactionType,@($backup))
    $handle=[IO.File]::Open($locked,'Open','Read','None')
    try {
        $failed=$false
        try {
            $tx.Run([Action]{
                $tx.ReplaceFile($incoming,$installed)
                $tx.ReplaceFile($incoming,$locked)
            })
        } catch { $failed=$true }
    } finally { $handle.Dispose() }
    Confirm-InstallCheck ($failed -and [IO.File]::ReadAllText($locked) -eq 'do-not-replace' -and
        [IO.File]::ReadAllText($installed) -eq 'old-version') 'File lock reverts earlier changes'
    Confirm-InstallCheck (-not (Get-ChildItem -LiteralPath $testFolder -Filter '*.stage')) 'No partial replacements left'
    $tx=[Activator]::CreateInstance($transactionType,@($backup))
    $tx.Run([Action]{ $tx.ReplaceFile($incoming,$installed) })
    Confirm-InstallCheck ([IO.File]::ReadAllText($installed) -eq 'new-version' -and -not (Test-Path -LiteralPath $backup)) 'Committed file and released backup'
    $tx=[Activator]::CreateInstance($transactionType,@($backup))
    $failed=$false
    try {
        $tx.Run([Action]{
            $tx.ReplaceFile($incoming,$installed)
            $tx.BeforeChange([Action]{ throw 'simulated task restore failure' })
            throw 'simulated task registration failure'
        })
    } catch { $failed=$true }
    Confirm-InstallCheck ($failed -and (Test-Path -LiteralPath $backup) -and
        (Get-ChildItem -LiteralPath $backup -File).Count -gt 0) 'Failed rollback retains backups'
    "PASS: $script:checks installer checks"
}
finally {
    $scratch=Get-Item -LiteralPath $testFolder -Force
    if ($scratch.FullName -ne [IO.Path]::GetFullPath($testFolder) -or $scratch.Parent.FullName -ne $tempRoot.TrimEnd('\') -or
        $scratch.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected scratch folder: $testFolder" }
    Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
}
