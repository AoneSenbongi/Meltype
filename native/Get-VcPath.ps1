# SPDX-License-Identifier: GPL-3.0-or-later
$ErrorActionPreference = 'Stop'
if ($env:VCINSTALLDIR) {
    return (Get-Item -LiteralPath $env:VCINSTALLDIR).FullName
}
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = if (Test-Path -LiteralPath $vswhere) {
    & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
}
if (-not $vs) { throw 'MSVC not found. Install the x86/x64 C++ build tools or set VCINSTALLDIR.' }
Join-Path $vs 'VC'
