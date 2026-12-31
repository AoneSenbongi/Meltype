param([Parameter(Mandatory)][string]$Runtime, [string]$Compiler = 'g++.exe', [string]$JsonGenerator = $env:MELTYPE_JSON_GENERATOR)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Test-NativeVersion.ps1')
$workspace = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build = Join-Path $workspace 'experimental-build'
$Runtime = (Resolve-Path -LiteralPath $Runtime).Path
New-Item -ItemType Directory -Path $build -Force | Out-Null
Set-Content (Join-Path $build 'runtime-path.txt') $Runtime -Encoding UTF8
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Build-WithBundledCompiler.ps1') -TestFilter Native -JsonGenerator $JsonGenerator
if ($LASTEXITCODE -ne 0) { throw 'Managed build or input tests failed' }
& (Join-Path $PSScriptRoot 'Build-NativeTextService.ps1') -Compiler $Compiler
& (Join-Path $PSScriptRoot 'Test-NativeModeButton.ps1') -Compiler $Compiler
& (Join-Path $PSScriptRoot 'Test-NativeCandidatePlacement.ps1') -Compiler $Compiler
& (Join-Path $PSScriptRoot 'Test-NativeCandidateRefresh.ps1') -Compiler $Compiler
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Generate-NativeCompositionTrace.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Google conversion trace failed' }
& (Join-Path $PSScriptRoot 'Build-NativeComposition.ps1') -Compiler $Compiler -GoogleTrace
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativeEngine.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Microsoft/Google conversion verification failed' }
& (Join-Path $PSScriptRoot 'Test-NativeOpeningBracket.ps1')
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativeUpstreamFeatures.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Direct detection, selection reconversion and Tab TSF verification failed' }
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativePrerelease.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Calculator and input-operation TSF verification failed' }
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativeInputSettings.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Input-settings persistence verification failed' }
& $Runtime -NoProfile -STA -File (Join-Path $PSScriptRoot 'Test-NativeControlPanelSettings.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Inline control-panel settings verification failed' }
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativePrivacy.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Private field learning and typed header verification failed' }
& $Runtime -NoProfile -File (Join-Path $PSScriptRoot 'Test-NativePredictionTrace.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Google prediction -> TSF document verification failed' }
& $Runtime -NoProfile -STA -File (Join-Path $PSScriptRoot 'Test-NativeSnippets.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Snippet form and TSF expansion verification failed' }
# 文脈補助 (Nazuna / Zenzai) の同梱物を、常駐が読み込む Meltype.Core.dll の隣 (experimental-build) へ置く。
# TSF のブローカーは常駐にパイプで問い合わせるので、モデルは常駐側にだけ要る (配布物の app\nazuna とは別)。
foreach ($assist in @('nazuna', 'zenzai')) {
    $assistBin = Join-Path $workspace "native\$assist\bin"
    if (-not (Get-ChildItem -LiteralPath $assistBin -Filter '*.gguf' -File -ErrorAction SilentlyContinue)) {
        Write-Warning "$assist の文脈補助がありません (native\$assist)。主変換だけで変換します。"
        continue
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $build $assist) | Out-Null
    Copy-Item -Path (Join-Path $assistBin '*') -Destination (Join-Path $build $assist) -Force
    Write-Host "$assist の文脈補助を experimental-build\$assist に置きました。"
}
$stage = Join-Path $build 'native-ime-package'
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$files = @('MeltypeNative64.dll', 'native-ime-control.exe', 'Meltype.Core.dll', 'Meltype.dll')
foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $build $name) -Destination (Join-Path $stage $name) -Force }
foreach ($name in @('NativeBroker.cs', 'ContextAssistClient.cs', 'ContextAssistConverter.cs')) {
    Copy-Item -LiteralPath (Join-Path $workspace "native/tsf/$name") -Destination (Join-Path $stage $name) -Force
}
Copy-Item -LiteralPath (Join-Path $workspace 'LICENSE') -Destination (Join-Path $stage 'LICENSE') -Force
$dic = Join-Path $build 'meltype.dic'
Copy-Item -LiteralPath $dic -Destination (Join-Path $stage 'meltype.dic') -Force
Copy-Item -LiteralPath (Join-Path $workspace 'native/mozc/MOZC-UT-NOTICE.txt') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $workspace 'native/mozc/MOZC-LICENSE.txt') -Destination $stage -Force
$files += @('meltype.dic', 'MOZC-LICENSE.txt', 'MOZC-UT-NOTICE.txt')
$files += @('NativeBroker.cs', 'ContextAssistClient.cs', 'ContextAssistConverter.cs', 'LICENSE')
if(Test-Path (Join-Path $workspace 'native/tsf/context-model.json')){
    Copy-Item (Join-Path $workspace 'native/tsf/context-model.json') (Join-Path $stage 'context-model.json') -Force
    $files += 'context-model.json'
}
$hashes = foreach ($name in $files) { @{ Name = $name; SHA256 = (Get-FileHash (Join-Path $stage $name)).Hash } }
@{ Created = (Get-Date).ToString('o'); Architecture = 'x64'; UserSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value; NativeRegistration='Machine'; Files = @($hashes) } |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $stage 'manifest.json') -Encoding UTF8
Write-Output 'Package prepared. Run Install-NativeIme.cmd as administrator, then Start-NativeIme.cmd normally.'
