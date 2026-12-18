param([switch]$NoStartOriginal)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build = Join-Path $workspace 'experimental-build'
$state = Get-Content (Join-Path $build 'native-ime-install.json') -Raw | ConvertFrom-Json
& (Join-Path $state.PackageRoot 'native-ime-control.exe') --google
if ($LASTEXITCODE -ne 0) { throw 'Windows did not restore the Google profile. Broker was kept running to preserve native input.' }
$taskSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$watchName = 'Local\Meltype.NativeComposition.' + $taskSid + '.Watch'
try {
    $cancel = [Threading.EventWaitHandle]::OpenExisting($watchName + 'Stop')
    try { $null = $cancel.Set() } finally { $cancel.Dispose() }
} catch [Threading.WaitHandleCannotBeOpenedException] { }
try {
    $stop = [Threading.EventWaitHandle]::OpenExisting(('Local\Meltype.NativeComposition.' + $taskSid + '.Stop'))
    $stop.Set() | Out-Null
    $stop.Dispose()
} catch [Threading.WaitHandleCannotBeOpenedException] { }
# Do not replace package files until the supervisor and its worker have stopped.
try {
    $guard = [Threading.Mutex]::OpenExisting($watchName)
    try {
        try { $acquired = $guard.WaitOne(30000) }
        catch [Threading.AbandonedMutexException] { $acquired = $true }
        if (!$acquired) { throw 'Broker supervisor did not stop.' }
        $guard.ReleaseMutex()
    } finally { $guard.Dispose() }
} catch [Threading.WaitHandleCannotBeOpenedException] { }
if (-not $NoStartOriginal -and -not $state.Portable) { & (Join-Path $PSScriptRoot 'Start-Resident.ps1') }
Write-Output 'Restored Google profile. Original resident starts only in normal mode.'
