# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Yukishiro

# Windows 版の文脈補助に使う llama.cpp、モデル、ライセンスをまとめて配置する。
param(
    [Parameter(Mandatory)][ValidateSet('Nazuna','Zenzai')][string]$Name,
    [Parameter(Mandatory)][string]$OutDir
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$bundleRoot = Join-Path $PSScriptRoot $Name.ToLowerInvariant()
$versions = @{}
$files = @((Join-Path $PSScriptRoot 'zenzai/zenzai.env'))
if ($Name -eq 'Nazuna') { $files += Join-Path $bundleRoot 'nazuna.env' }
foreach ($line in Get-Content -LiteralPath $files -Encoding UTF8) {
    if ($line -match '^\s*([A-Z0-9_]+)=(.*)$') { $versions[$Matches[1]] = $Matches[2].Trim() }
}
$llamaBuild = $versions['LLAMA_BUILD']
$llamaUrl = "https://github.com/ggml-org/llama.cpp/releases/download/$llamaBuild/llama-$llamaBuild-bin-win-cpu-x64.zip"
$llamaSha256 = $versions['LLAMA_SHA256']
if ($Name -eq 'Nazuna') {
    $prefix = 'NAZUNA'
    $repo = 'KazumaNaka/nazuna'
    $file = 'gguf/nazuna-small-q8_0.gguf'
    $license = 'LICENSE-nazuna.txt'
} else {
    $prefix = 'ZENZ'
    $repo = 'Miwa-Keita/zenz-v3.2-small-gguf'
    $file = 'ggml-model-Q5_K_M.gguf'
    $license = 'LICENSE-zenz.txt'
}
$modelCommit = $versions[$prefix + '_COMMIT']
$modelSha256 = $versions[$prefix + '_SHA256']
$modelName = $versions[$prefix + '_NAME']
if (-not ($llamaBuild -and $llamaSha256 -and $modelCommit -and $modelSha256 -and $modelName)) {
    throw "$Name の配布設定に必要な値がありません。"
}
$modelUrl = "https://huggingface.co/$repo/resolve/$modelCommit/$file"

function Get-Verified([string]$url, [string]$path, [string]$sha256) {
    if ((Test-Path -LiteralPath $path) -and (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $sha256) { return }
    Invoke-WebRequest -Uri $url -OutFile $path -UseBasicParsing
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    if ($actual -ne $sha256) {
        Remove-Item -LiteralPath $path -Force
        throw "ハッシュが合いません: $url (期待 $sha256、実際 $actual)"
    }
}

$cache = Join-Path $bundleRoot 'cache'
New-Item -ItemType Directory -Force -Path $cache, $OutDir | Out-Null

$zip = Join-Path $cache "llama-$llamaBuild.zip"
Get-Verified $llamaUrl $zip $llamaSha256
$extract = Join-Path $cache "llama-$llamaBuild"
if (Test-Path -LiteralPath $extract) { Remove-Item -LiteralPath $extract -Recurse -Force }
Expand-Archive -LiteralPath $zip -DestinationPath $extract
# Nazuna は DLL を直接読み込む。サーバー本体を使うのは Zenzai だけ。
if ($Name -eq 'Zenzai') {
    Copy-Item -LiteralPath (Join-Path $extract 'llama-server.exe') -Destination $OutDir -Force
}
Get-ChildItem -LiteralPath $extract -Filter '*.dll' -File | Copy-Item -Destination $OutDir -Force
Get-ChildItem -LiteralPath $extract -Filter 'LICENSE*' -File | Copy-Item -Destination $OutDir -Force

# 前回のランタイムや、配布しないツールは検査の起点に含めない。
$binaries = @(Get-ChildItem -LiteralPath $extract -Filter '*.dll' -File)
if ($Name -eq 'Zenzai') { $binaries += Get-Item -LiteralPath (Join-Path $extract 'llama-server.exe') }
$placed = @(& (Join-Path $PSScriptRoot 'Copy-VcRuntime.ps1') -Binaries $binaries -OutDir $OutDir)
Set-Content -LiteralPath (Join-Path $OutDir 'VC-RUNTIME.txt') -Value $placed -Encoding ASCII

# zip に llama.cpp 自身のライセンスは入っていないので、同じ版のものを置く
Invoke-WebRequest -Uri "https://raw.githubusercontent.com/ggml-org/llama.cpp/$llamaBuild/LICENSE" -OutFile (Join-Path $OutDir 'LICENSE-llama.cpp.txt') -UseBasicParsing
Invoke-WebRequest -Uri 'https://www.apache.org/licenses/LICENSE-2.0.txt' -OutFile (Join-Path $OutDir $license) -UseBasicParsing

$model = Join-Path $cache $modelName
Get-Verified $modelUrl $model $modelSha256
Copy-Item -LiteralPath $model -Destination (Join-Path $OutDir $modelName) -Force

if ($Name -eq 'Nazuna') {
@"
llama.cpp $llamaBuild (MIT License, Copyright (c) 2023-2026 The ggml authors): https://github.com/ggml-org/llama.cpp
nazuna-small-q8_0 $modelCommit (Apache License 2.0, Kazuma Naka): https://huggingface.co/KazumaNaka/nazuna
ベースモデル: llm-jp/llm-jp-3-150m (Apache License 2.0)
"@ | Set-Content -LiteralPath (Join-Path $OutDir 'NAZUNA-NOTICE.txt') -Encoding UTF8
Write-Host "Nazuna (llama.cpp $llamaBuild の共有ライブラリと $modelName) を $OutDir に置きました。"
} else {
@"
llama.cpp $llamaBuild (MIT License, Copyright (c) 2023-2026 The ggml authors): https://github.com/ggml-org/llama.cpp
zenz-v3.2-small $modelCommit (Apache License 2.0, Miwa-Keita): https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf
"@ | Set-Content -LiteralPath (Join-Path $OutDir 'ZENZAI-NOTICE.txt') -Encoding UTF8
Write-Host "Zenzai (llama-server $llamaBuild と $modelName) を $OutDir に置きました。"
}
