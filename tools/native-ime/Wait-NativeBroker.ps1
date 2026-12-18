if (-not ('MeltypeBrokerReadiness' -as [type])) {
    Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class MeltypeBrokerReadiness { [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool WaitNamedPipe(string name, uint timeout); }'
}
function Test-NativeBrokerReady([string]$Name) {
    return [MeltypeBrokerReadiness]::WaitNamedPipe($Name, 50)
}
function Wait-NativeBrokerReady([string]$Name, [Diagnostics.Process]$Process, [int]$TimeoutSeconds = 60) {
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (Test-NativeBrokerReady $Name) { return }
        if ($Process) {
            $Process.Refresh()
            if ($Process.HasExited) { throw "Native broker exited (code $($Process.ExitCode))." }
        }
        Start-Sleep -Milliseconds 100
    } while ($elapsed.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Native broker did not become ready within $TimeoutSeconds seconds."
}

function Invoke-BrokerWatch([string]$PipeName, [string]$Build, [Threading.EventWaitHandle]$Stop,
                            [scriptblock]$Launch, [int]$DelayMs = 5000) {
    $log = Join-Path $Build 'native-broker-recovery.log'
    function Write-RecoveryLog($message) {
        try { Add-Content -LiteralPath $log -Value "$(Get-Date -Format o) $message" -ErrorAction Stop }
        catch { Write-Warning 'Could not write broker recovery log.' }
    }
    $retries = 0
    while (!$Stop.WaitOne(0)) {
        $child = $null
        try {
            $child = & $Launch
            $null = $child.Handle
            Write-RecoveryLog "start pid=$($child.Id) retry=$retries"
            $timer = [Diagnostics.Stopwatch]::StartNew()
            while (!(Test-NativeBrokerReady ("\\.\pipe\" + $PipeName))) {
                if ($Stop.WaitOne(100)) { return }
                if ($child.HasExited) { throw "Broker exited (code $($child.ExitCode)) before startup." }
                if ($timer.Elapsed.TotalSeconds -ge 60) { throw 'Broker startup timed out.' }
            }
            $timer.Restart()
            while (!$child.WaitForExit(500)) {
                if ($Stop.WaitOne(0)) {
                    # Allow the broker to finish its normal Stop event handling.
                    if ($child.WaitForExit(10000)) {
                        Write-RecoveryLog "stop pid=$($child.Id) code=$($child.ExitCode)"
                    }
                    return
                }
            }
            Write-RecoveryLog "exit pid=$($child.Id) code=$($child.ExitCode)"
            if ($child.ExitCode -eq 0) { return }
            if ($timer.Elapsed.TotalMinutes -ge 5) { $retries = 0 }
        } catch {
            Write-RecoveryLog "startup failed retry=$retries"
            if ($retries -eq 0) { throw }
        } finally {
            if ($child) {
                if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
                $child.Dispose()
            }
        }
        if ($retries -ge 3) {
            Write-RecoveryLog 'restart limit reached'
            throw 'Broker restart limit reached.'
        }
        $retries++
        if ($Stop.WaitOne($DelayMs)) { return }
    }
}
