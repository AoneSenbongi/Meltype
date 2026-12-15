function Get-NativeAutoStartCommand([string]$ScriptPath) {
    if ($ScriptPath -match '["\r\n]') { throw 'Invalid startup script path.' }
    $hostPath = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
    $command = '"' + $hostPath + '" -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "' + $ScriptPath + '"'
    if ($command.Length -gt 260) { throw 'Windows startup command exceeds 260 characters.' }
    return $command
}

function Start-NativeGoogleConversion([string]$Tool) {
    $sessionId = (Get-Process -Id $PID).SessionId
    $converter = Get-Process GoogleIMEJaConverter -ErrorAction SilentlyContinue | Where-Object SessionId -EQ $sessionId
    if (-not $converter) {
        $broker = Join-Path (Split-Path -Parent $Tool) 'GoogleIMEJaBroker.exe'
        if (-not (Test-Path -LiteralPath $broker -PathType Leaf)) { throw "Google Japanese Input broker is missing: $broker" }
        # Use the same entry point Google registers for Windows sign-in.
        Start-Process -FilePath $broker -ArgumentList '--mode=prelaunch_processes' -WindowStyle Hidden
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $converter = Get-Process GoogleIMEJaConverter -ErrorAction SilentlyContinue | Where-Object SessionId -EQ $sessionId
        if ($converter -and ([IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { [IO.Path]::GetFileName($_) -like 'googlejapaneseinput.*.session' })) { return }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Google conversion service did not become ready within 30 seconds.'
}
