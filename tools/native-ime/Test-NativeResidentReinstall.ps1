$ErrorActionPreference='Stop'
. "$PSScriptRoot/NativeGuiCommon.ps1"
$session=(Get-Process -Id $PID).SessionId
$path=Join-Path $env:LOCALAPPDATA 'Programs\Meltype\Meltype.exe'
$script:resident=[pscustomobject]@{Id=123; SessionId=$session; Path=$path}
function Get-Process {param($Name,$Id) if($Name -eq 'Meltype'){return $script:resident}; [Diagnostics.Process]::GetCurrentProcess()}
function Test-NativeBrokerRunning {return $script:active}
$script:active=$true
$source=Get-Content "$PSScriptRoot/Start-NativeIme.ps1" -Raw
$stopLine="& (Join-Path `$PSScriptRoot 'Start-Resident.ps1') -Stop"
if(!$source.Contains($stopLine)){throw 'Stop hook missing'}
$start=$source.IndexOf('if (-not $state.Portable)')
$end=$source.IndexOf('$pidFile =')
$guard=[scriptblock]::Create($source.Substring($start,$end-$start).Replace($stopLine,'$script:stopped=$true'))
$state=@{Portable=$false}
function Check([bool]$expected,[int]$KeepResidentId=0) {
    $script:stopped=$false
    & $guard
    if($script:stopped -ne $expected){throw "Unexpected resident stop=$script:stopped, expected $expected"}
}
Check $false 123
Check $true 456
Check $true
$script:active=$false
if(Get-NativeCompanionId){throw 'Legacy resident incorrectly preserved'}
$script:active=$true
if((Get-NativeCompanionId) -ne 123){throw 'Companion not recognized'}
$script:resident.SessionId++
if(Get-NativeCompanionId){throw 'Other session accepted'}
$script:resident.SessionId--
$script:resident.Path='C:\other\Meltype.exe'
if(Get-NativeCompanionId){throw 'Other executable accepted'}
$script:resident=$null
if(Get-NativeCompanionId){throw 'Absent resident accepted'}
'PASS: coexisting resident preserved, original switch, process identity and session isolation'
