# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Yukishiro

# Nazuna 増築の適用 (管理者権限で実行する)。
# パッケージ実体へ Meltype.Core.dll / Meltype.dll / NativeBroker.cs を差し替え、nazuna フォルダを追加して manifest.json のハッシュを更新する。
# 適用前にパッケージ実体全体を日時付きフォルダへバックアップする。
# ブローカーの停止・起動は一般権限で行う (Stop-NativeIme.ps1 / Start-NativeIme.ps1)。このスクリプトはファイルの差し替えだけを行う。
param([string]$PackageRoot = 'C:\Program Files\MeltypeNativeGoogle\package-b28d577a393e4727a96b5106b2d86f98')

$ErrorActionPreference = 'Stop'
$logPath = Join-Path $env:TEMP 'apply-nazuna.log'
function Write-Log([string]$message) { $line = "[$(Get-Date -Format 'HH:mm:ss')] $message"; Write-Output $line; Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8 }
Write-Log "start (PackageRoot=$PackageRoot)"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw '管理者権限で実行してください (パッケージ実体は Program Files 配下のため)。'
}
if (-not (Test-Path -LiteralPath $PackageRoot)) { throw "PackageRoot が見つかりません: $PackageRoot" }
Write-Output '注意: 差し替えの前に、一般権限の PowerShell で Stop-NativeIme.ps1 を実行してブローカーを止めてください (DLL がロックされているとコピーに失敗します)。止め忘れた場合は、エラーが出たらブローカーを止めてから実行し直してください。'

$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
# tools\native-ime の2階層上がツリーのルート。その下の Meltype フォルダがソース本体
$meltype = Join-Path $root 'Meltype'
$coreDll = Join-Path $meltype 'src\Meltype.Core\bin\Release\net10.0\Meltype.Core.dll'
$appDll = Join-Path $meltype 'src\Meltype\bin\Release\net10.0-windows\Meltype.dll'
$brokerSource = Join-Path $meltype 'native\tsf\NativeBroker.cs'
$nativeDll = Join-Path $root 'experimental-build\MeltypeNative64.dll'
$nazunaBin = Join-Path $meltype 'native\nazuna\bin'
foreach ($required in @($coreDll, $appDll, $brokerSource, $nativeDll)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "必要なファイルが見つかりません: $required" }
}
if (-not (Test-Path -LiteralPath (Join-Path $nazunaBin 'llama.dll'))) { throw "Nazuna の同梱物が見つかりません: $nazunaBin (先に native\nazuna\Get-Nazuna.ps1 を実行してください)" }

# 1. バックアップ (復旧用)
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path (Split-Path $PackageRoot -Parent) ("package-backup-nazuna-" + $stamp)
Write-Log "backup to $backup"
Copy-Item -LiteralPath $PackageRoot -Destination $backup -Recurse -Force
Write-Log "backup done"

# 2. 差し替えと nazuna フォルダの追加
foreach ($pair in @(@($coreDll,'Meltype.Core.dll'), @($appDll,'Meltype.dll'), @($brokerSource,'NativeBroker.cs'))) {
    Write-Log "copy $($pair[1])"
    Copy-Item -LiteralPath $pair[0] -Destination (Join-Path $PackageRoot $pair[1]) -Force
    Write-Log "copied $($pair[1])"
}
# MeltypeNative64.dll は使用中のアプリにロックされているため、別名で配置して COM 登録を切り替える (元のファイルは残す)
$nativeNewName = 'MeltypeNative64-v3.dll'
Write-Log "copy $nativeNewName"
Copy-Item -LiteralPath $nativeDll -Destination (Join-Path $PackageRoot $nativeNewName) -Force
Write-Log "copied $nativeNewName"
$clsid = '{F2D11628-2679-4DCC-9327-657EF2C1A450}'
$inprocPath = "HKLM:\SOFTWARE\Classes\CLSID\$clsid\InprocServer32"
$currentInproc = (Get-ItemProperty -LiteralPath $inprocPath).'(default)'
Write-Log "COM registration current: $currentInproc"
Set-ItemProperty -LiteralPath $inprocPath -Name '(default)' -Value (Join-Path $PackageRoot $nativeNewName)
Write-Log "COM registration switched to $nativeNewName"
New-Item -ItemType Directory -Force -Path (Join-Path $PackageRoot 'nazuna') | Out-Null
Copy-Item -Path (Join-Path $nazunaBin '*') -Destination (Join-Path $PackageRoot 'nazuna') -Recurse -Force
Write-Log 'DLL と NativeBroker.cs を差し替え、nazuna フォルダを追加しました。'
# Zenzai 同梱物 (llama-server と zenz モデル) を追加する
$zenzaiBin = Join-Path $meltype 'native\zenzai\bin'
if (Test-Path -LiteralPath (Join-Path $zenzaiBin 'llama-server.exe')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $PackageRoot 'zenzai') | Out-Null
    Copy-Item -Path (Join-Path $zenzaiBin '*') -Destination (Join-Path $PackageRoot 'zenzai') -Recurse -Force
    Write-Log 'zenzai フォルダを追加しました。'
} else {
    Write-Log 'Zenzai の同梱物が無いため、zenzai フォルダは追加しません (Zenzai は使えません)。'
}

# 3. manifest.json の SHA256 を差し替え分だけ更新する (nazuna 配下はブローカーがそのまま探すため一覧には入れない)
$manifestPath = Join-Path $PackageRoot 'manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($entry in $manifest.Files) {
    if ($entry.Name -eq 'MeltypeNative64.dll') { $entry.Name = $nativeNewName }
    $p = Join-Path $PackageRoot $entry.Name
    if (Test-Path -LiteralPath $p) { $entry.SHA256 = (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash }
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
Write-Output 'manifest.json のハッシュを更新しました。'
Write-Output ''
Write-Output '次の手順 (一般権限の PowerShell で):'
Write-Output '  1. Start-NativeIme.ps1 を実行してブローカーを起動する (起動中の場合は再起動されます)'
Write-Output '  2. 管理画面で変換エンジンを Nazuna に切り替える'
