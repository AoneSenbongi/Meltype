param([switch]$Learning, [string]$PackageRoot, [switch]$Supervise, [switch]$Worker)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build = Join-Path $workspace 'experimental-build'
$loadRoot = if ($PackageRoot) { $PackageRoot } else { $build }
if ($Supervise) {
    . (Join-Path $PSScriptRoot 'Wait-NativeBroker.ps1')
    . (Join-Path $PSScriptRoot 'NativeContextModel.ps1')
    $pipeName = 'Meltype.NativeComposition.' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $created = $false
    $guard = [Threading.Mutex]::new($true, "Local\$pipeName.Watch", [ref]$created)
    if (!$created) { $guard.Dispose(); return }
    $stop = $null
    $model = $null
    try {
        $stop = [Threading.EventWaitHandle]::new($false, 'ManualReset', "Local\$pipeName.WatchStop")
        # Own the model here so a worker crash cannot leave a model server per retry.
        $model = Start-NativeContextModel $loadRoot $build
        if ($model) { $env:MELTYPE_CONTEXT_ENDPOINT = $model.Endpoint }
        $workerArgs = @('-NoProfile','-File',('"'+$PSCommandPath+'"'),'-Worker','-PackageRoot',('"'+$loadRoot+'"'))
        if ($Learning) { $workerArgs += '-Learning' }
        Invoke-BrokerWatch -PipeName $pipeName -Build $build -Stop $stop -Launch {
            Start-Process "$PSHOME/pwsh.exe" -ArgumentList $workerArgs -NoNewWindow -PassThru
        }
    } finally {
        try { Stop-NativeContextModel $model }
        finally {
            if ($stop) { $stop.Dispose() }
            $guard.ReleaseMutex()
            $guard.Dispose()
        }
    }
    return
}
$core = Join-Path $loadRoot 'Meltype.Core.dll'
$app = Join-Path $loadRoot 'Meltype.dll'
[Reflection.Assembly]::LoadFrom($core) | Out-Null
[Reflection.Assembly]::LoadFrom($app) | Out-Null
$references = @($core, $app) + @(Get-ChildItem (Join-Path $PSHOME 'ref') -Filter '*.dll' | ForEach-Object FullName)
$brokerSources = @('NativeBroker.cs', 'ContextAssistClient.cs', 'ContextAssistConverter.cs') | ForEach-Object { if ($PackageRoot) { Join-Path $PackageRoot $_ } else { Join-Path $workspace "native/tsf/$_" } }
Add-Type -Path $brokerSources -ReferencedAssemblies $references -IgnoreWarnings
$created = $false
$mutex = [Threading.Mutex]::new($true, ('Local\' + [MeltypeNativeBroker]::PipeName + '.Mutex'), [ref]$created)
if (-not $created) { $mutex.Dispose(); return }
$model=$null
$previousEndpoint=$env:MELTYPE_CONTEXT_ENDPOINT
$previousDataDir=$env:MELTYPE_DATA_DIR
# 学習データ (conversions.json 等) は常駐 Meltype.exe と同じフォルダーを使う。
# 常駐がポータブル版 (Meltype.portable マーカーあり) ならその data フォルダー。
$residentDir = Join-Path $env:LOCALAPPDATA 'Programs\Meltype'
if ((Test-Path (Join-Path $residentDir 'Meltype.portable')) -and (Test-Path (Join-Path $residentDir 'Meltype.exe'))) {
    $env:MELTYPE_DATA_DIR = Join-Path $residentDir 'data'
}
try {
    $nazuna = Join-Path $build 'nazuna'
    $zenzai = Join-Path $build 'zenzai'
    if (Test-Path -LiteralPath (Join-Path $nazuna 'llama.dll')) {
        $env:MELTYPE_NAZUNA_LIBRARY = Join-Path $nazuna 'llama.dll'
        $env:MELTYPE_NAZUNA_MODEL = (Get-ChildItem -LiteralPath $nazuna -Filter '*.gguf' -File | Select-Object -First 1).FullName
    }
    if (Test-Path -LiteralPath (Join-Path $zenzai 'llama-server.exe')) {
        $env:MELTYPE_ZENZAI_SERVER = Join-Path $zenzai 'llama-server.exe'
        $env:MELTYPE_ZENZAI_MODEL = (Get-ChildItem -LiteralPath $zenzai -Filter '*.gguf' -File | Select-Object -First 1).FullName
    }
    . (Join-Path $PSScriptRoot 'NativeContextModel.ps1')
    if (!$Worker) { $model=Start-NativeContextModel $loadRoot $build }
    if($model){$env:MELTYPE_CONTEXT_ENDPOINT=$model.Endpoint}
    [IO.File]::WriteAllText((Join-Path $build 'native-broker.pid'), [string]$PID)
    Write-Output "Native broker ready; learning=$($Learning.IsPresent)"
    [MeltypeNativeBroker]::Run($Learning.IsPresent)
} finally {
    Stop-NativeContextModel $model
    $env:MELTYPE_CONTEXT_ENDPOINT=$previousEndpoint
    $env:MELTYPE_DATA_DIR=$previousDataDir
    $mutex.ReleaseMutex(); $mutex.Dispose()
}
