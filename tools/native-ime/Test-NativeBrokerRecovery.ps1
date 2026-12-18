$ErrorActionPreference='Stop'
. "$PSScriptRoot/Wait-NativeBroker.ps1"
$build=Join-Path ([IO.Path]::GetTempPath()) ('meltype-watch-'+[guid]::NewGuid())
New-Item -ItemType Directory $build | Out-Null
$pipe='Meltype.Watch.Test.'+[guid]::NewGuid()
$stop=[Threading.EventWaitHandle]::new($false,"ManualReset","Local\$pipe.Cancel")
$script:starts=0
function Start-Child {
    $script:starts++
    $code=$script:codes[$script:starts-1]
    $line="if ($code -ne 23) { `$p=[IO.Pipes.NamedPipeServerStream]::new('$pipe'); Start-Sleep -Milliseconds 500 }; exit $code"
    $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($line))
    Start-Process "$PSHOME/pwsh.exe" -ArgumentList "-NoProfile -EncodedCommand $encoded" -WindowStyle Hidden -PassThru
}
function Run-Case($codes,$expected,$failure){
    $script:starts=0
    $script:codes=$codes
    $errorText=''
    try { Invoke-BrokerWatch -PipeName $pipe -Build $build -Stop $stop -Launch {Start-Child} -DelayMs 50 }
    catch { $errorText=$_.Exception.Message }
    if($script:starts -ne $expected -or $errorText -notlike $failure){throw "starts=$script:starts expected=$expected error=$errorText"}
}
try {
    Run-Case @(1,0) 2 ''
    Run-Case @(0) 1 ''
    Run-Case @(23) 1 '*exited*23*'
    Run-Case @(1,23,23,23) 4 '*limit*'
    Run-Case @(1,1,1,1) 4 '*limit*'
    # Another process signals stop while the supervisor waits to retry.
    $script:starts=0
    $script:codes=@(1,0)
    $log=Join-Path $build 'native-broker-recovery.log'
    if(!(Select-String -Path $log -Pattern 'code=1')){throw 'Missing failure log'}
    Clear-Content $log
    $signal=@"
for (`$i=0; `$i -lt 100; `$i++) {
    if (Select-String -LiteralPath '$log' -Pattern 'exit pid=') {
        [Threading.EventWaitHandle]::OpenExisting('Local\$pipe.Cancel').Set()
        exit 0
    }
    Start-Sleep -Milliseconds 100
}
exit 1
"@
    $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($signal))
    $helper=Start-Process "$PSHOME/pwsh.exe" -ArgumentList "-NoProfile -EncodedCommand $encoded" -WindowStyle Hidden -PassThru
    try {
        Invoke-BrokerWatch -PipeName $pipe -Build $build -Stop $stop -Launch {Start-Child}
        if($script:starts -ne 1 -or !$stop.WaitOne(0)){throw 'Stop did not interrupt retry delay'}
    } finally { $helper.WaitForExit(); $helper.Dispose() }
    'PASS: crash recovery, normal stop, cancellation, initial failure, retry limit and log'
} finally {
    $stop.Dispose()
    if(Test-Path "$build/native-broker-recovery.log"){Remove-Item -LiteralPath "$build/native-broker-recovery.log"}
    Remove-Item -LiteralPath $build
}
