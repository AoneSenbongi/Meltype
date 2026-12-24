# Build a copy of the broker that can only read and write the test profile.
param([Parameter(Mandatory)][string]$Fixture, [switch]$LiteralParentheses)
$ErrorActionPreference = 'Stop'
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../native/tsf/NativeBroker.cs'))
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
$preferences = 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeltypeNativeGoogle", "input-preferences.json"'
if (!$source.Contains($preferences)) { throw 'Broker preferences path no longer matches' }
$source = $source.Replace($preferences, ('@"' + $Fixture.Replace('"','""') + '", "input-preferences.json"'))
if ($LiteralParentheses) {
    # The isolated key sink has no physical Shift state.
    $key = 'host.Character = (char)input.ReadInt32();'
    if (!$source.Contains($key)) { throw 'Broker character input no longer matches' }
    $source = $source.Replace($key, $key + ' if (vk == 0xBA) host.Character = (char)40; if (vk == 0xDE) host.Character = (char)41;')
}
$broker = Join-Path $Fixture 'NativeBroker.cs'
[IO.File]::WriteAllText($broker, $source)
return $broker
