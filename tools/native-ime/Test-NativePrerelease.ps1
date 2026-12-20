param([string]$Dll)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'experimental-build'
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.Core.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.dll'))|Out-Null
$fixture=Join-Path $build ('pre2-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $fixture|Out-Null
$source=[IO.File]::ReadAllText((Join-Path $root 'native/tsf/NativeBroker.cs'))
$original=@'
private static readonly string DataDirectory =
        Environment.GetEnvironmentVariable("MELTYPE_DATA_DIR") is { Length: > 0 } dataDir ? dataDir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meltype");
'@.Trim()
if(-not $source.Contains($original)){
    $nl=if($source.Contains("`r`n")){"`r`n"}else{"`n"}
    $original=$original.Replace("`n",$nl)
}
if(-not $source.Contains($original)){throw 'Broker fixture substitution no longer matches'}
$source=$source.Replace($original,('private static readonly string DataDirectory = @"'+$fixture.Replace('"','""')+'";'))
$source=$source.Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeltypeNativeGoogle", "input-preferences.json"',('@"'+$fixture.Replace('"','""')+'", "input-preferences.json"'))
# The isolated key sink has no physical Shift state. Supply literal parentheses for two unused OEM keys.
$source=$source.Replace('host.Character = (char)input.ReadInt32();','host.Character = (char)input.ReadInt32(); if (vk == 0xBA) host.Character = (char)40; if (vk == 0xDE) host.Character = (char)41;')
$broker=Join-Path $fixture 'NativeBroker.cs';[IO.File]::WriteAllText($broker,$source)
$refs=@((Join-Path $build 'Meltype.Core.dll'),(Join-Path $build 'Meltype.dll'))+@(Get-ChildItem (Join-Path $PSHOME 'ref') -Filter '*.dll'|ForEach-Object FullName)
Add-Type -Path @($broker,(Join-Path $PSScriptRoot 'NativeFeatureTransportTest.cs')) -ReferencedAssemblies $refs
if(-not $Dll){$Dll=Join-Path $build 'MeltypeNative64.dll'}
$env:MELTYPE_CONTEXT_ENDPOINT=''
$log=Join-Path $build 'pre2-native-features.log'
[NativeFeatureTransportTest]::Run((Join-Path $build 'native-composition-test.exe'),(Join-Path $build 'native-composition-trace.bin'),$Dll,$log,$fixture,'--pre2',$false).GetAwaiter().GetResult()|Out-Null
Get-Content $log
