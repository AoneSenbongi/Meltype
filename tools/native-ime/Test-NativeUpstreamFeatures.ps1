param([switch]$Baseline, [string]$ContextEndpoint)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'experimental-build'
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.Core.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.dll'))|Out-Null
$fixture=Join-Path $build ('feature-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $fixture|Out-Null
# Settings/histories are isolated. Learning stays off until the Microsoft-only privacy test.
[IO.File]::WriteAllText((Join-Path $fixture 'config.json'),'{"directModeAutoDetect":true,"tabConversion":true}')
$broker = & (Join-Path $PSScriptRoot 'New-NativeBrokerFixture.ps1') -Fixture $fixture
$refs=@((Join-Path $build 'Meltype.Core.dll'),(Join-Path $build 'Meltype.dll'))+@(Get-ChildItem (Join-Path $PSHOME 'ref') -Filter '*.dll'|ForEach-Object FullName)
Add-Type -Path @($broker,(Join-Path $PSScriptRoot 'NativeFeatureTransportTest.cs')) -ReferencedAssemblies $refs
if($Baseline){[NativeFeatureTransportTest]::Baseline().GetAwaiter().GetResult();return}
$previousEndpoint=$env:MELTYPE_CONTEXT_ENDPOINT
try {
    $env:MELTYPE_CONTEXT_ENDPOINT=$ContextEndpoint
    $mode=if($ContextEndpoint){'--context-evaluation'}else{'--features'}
    $log=Join-Path $build $(if($ContextEndpoint){'native-context-evaluation.log'}else{'native-upstream-features.log'})
    [NativeFeatureTransportTest]::Run((Join-Path $build 'native-composition-test.exe'),(Join-Path $build 'native-composition-trace.bin'),(Join-Path $build 'MeltypeNative64.dll'),$log,$fixture,$mode,(-not [bool]$ContextEndpoint)).GetAwaiter().GetResult()|Out-Null
    Get-Content $log
} catch {
    [Meltype.Diagnostics.Log]::Snapshot() | Where-Object Message -Like '文脈補正*' | ForEach-Object { Write-Output $_.Message }
    throw
} finally { $env:MELTYPE_CONTEXT_ENDPOINT=$previousEndpoint }
