$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'experimental-build'
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$pipeName='Meltype.NativeComposition.' + $sid
$hasBroker=[IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { (Split-Path $_ -Leaf) -eq $pipeName } | Select-Object -First 1
$server=$null
$waiting=$null
if(-not $hasBroker){
    $server=[IO.Pipes.NamedPipeServerStream]::new($pipeName,[IO.Pipes.PipeDirection]::InOut,1,[IO.Pipes.PipeTransmissionMode]::Byte,[IO.Pipes.PipeOptions]::Asynchronous)
    $waiting=$server.WaitForConnectionAsync()
}
try {
    & (Join-Path $build 'native-composition-test.exe') (Join-Path $build 'native-composition-trace.bin') (Join-Path $build 'MeltypeNative64.dll') --eligibility-only
    $result=$LASTEXITCODE
} finally {
    if($server){
        if($waiting){$waiting.Wait(2000)|Out-Null}
        $server.Dispose()
    }
}
if($result -ne 0){throw 'Opening bracket key capture verification failed'}
