# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Yukishiro

# 配布する実行ファイルと DLL を起点に、必要な x64 の再頒布用ランタイムだけを同じ場所に置く。
param(
    [Parameter(Mandatory)][IO.FileInfo[]]$Binaries,
    [Parameter(Mandatory)][string]$OutDir
)
$ErrorActionPreference = 'Stop'
$vcPath = & (Join-Path $PSScriptRoot 'Get-VcPath.ps1')
$crt = Get-ChildItem (Join-Path $vcPath 'Redist\MSVC\*\x64\Microsoft.VC*.CRT') -Directory -ErrorAction SilentlyContinue |
    Sort-Object { $v = $null; if ([version]::TryParse($_.Parent.Parent.Name, [ref]$v)) { $v } else { [version]'0.0' } } -Descending |
    Select-Object -First 1
if (-not $crt) { throw "Visual C++ のランタイム (Redist\MSVC) が見つかりません ($vcPath)。" }
$dumpbin = Get-ChildItem (Join-Path $vcPath 'Tools\MSVC\*\bin\Hostx64\x64\dumpbin.exe') -ErrorAction SilentlyContinue |
    Sort-Object { $v = $null; if ([version]::TryParse($_.Directory.Parent.Parent.Parent.Name, [ref]$v)) { $v } else { [version]'0.0' } } -Descending |
    Select-Object -First 1
if (-not $dumpbin) { throw "dumpbin.exe が見つかりません ($vcPath)。" }

$system = [Environment]::GetFolderPath('System')
$seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$placed = New-Object 'System.Collections.Generic.List[string]'
$queue = New-Object 'System.Collections.Generic.Queue[string]'
$openmp = Join-Path $crt.Parent.FullName ($crt.Name -replace '\.CRT$', '.OpenMP')
$redist = @($crt.FullName, $openmp)
foreach ($binary in $Binaries) {
    [void]$seen.Add($binary.Name)
    $queue.Enqueue($binary.FullName)
}
while ($queue.Count -gt 0) {
    $file = $queue.Dequeue()
    $dependents = & $dumpbin.FullName /nologo /dependents $file | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[\w.-]+\.dll$' }
    if ($LASTEXITCODE -ne 0) { throw "dumpbin で $file を調べられませんでした。" }
    foreach ($dll in $dependents) {
        if (-not $seen.Add($dll)) { continue }
        $runtime = Get-ChildItem -LiteralPath $redist -Filter $dll -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($runtime) {
            Copy-Item -LiteralPath $runtime.FullName -Destination $OutDir -Force
            $placed.Add($runtime.Name)
            $queue.Enqueue($runtime.FullName)
        }
        elseif ($dll -match '^(msvcp|vcruntime|vcomp|concrt)\d+.*\.dll$') {
            throw "Missing Visual C++ runtime in $($crt.Parent.FullName): $dll"
        }
        elseif ($dll -notlike 'api-ms-win-*' -and $dll -notlike 'ext-ms-*' -and -not (Test-Path -LiteralPath (Join-Path $system $dll))) {
            throw "llama.cpp が使う $dll が、Visual C++ のランタイム ($($crt.Parent.FullName)) にも Windows にもありません。"
        }
    }
}
if ($placed.Count -eq 0) { throw 'llama.cpp が Visual C++ のランタイムを使っていません (dumpbin の出力を読めなかった可能性があります)。' }
Write-Host "Visual C++ のランタイムを置きました ($($crt.Parent.FullName)): $($placed -join ', ')"
$placed
