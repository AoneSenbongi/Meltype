param([string]$Dll)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'experimental-build'
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.Core.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.dll'))|Out-Null
$fixture=Join-Path $build ('pre2-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $fixture|Out-Null
$broker = & (Join-Path $PSScriptRoot 'New-NativeBrokerFixture.ps1') -Fixture $fixture -LiteralParentheses
$refs=@((Join-Path $build 'Meltype.Core.dll'),(Join-Path $build 'Meltype.dll'))+@(Get-ChildItem (Join-Path $PSHOME 'ref') -Filter '*.dll'|ForEach-Object FullName)
Add-Type -Path @($broker,(Join-Path $PSScriptRoot 'NativeFeatureTransportTest.cs')) -ReferencedAssemblies $refs
if(-not $Dll){$Dll=Join-Path $build 'MeltypeNative64.dll'}
$env:MELTYPE_CONTEXT_ENDPOINT=''
$log=Join-Path $build 'pre2-native-features.log'
[NativeFeatureTransportTest]::Run((Join-Path $build 'native-composition-test.exe'),(Join-Path $build 'native-composition-trace.bin'),$Dll,$log,$fixture,'--pre2',$false).GetAwaiter().GetResult()|Out-Null
Get-Content $log
