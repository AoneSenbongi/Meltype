param([Parameter(Mandatory)][string]$Runtime,[Parameter(Mandatory)][string]$ModelAssets,
    [Parameter(Mandatory)][string]$RuntimeDllRoot)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$Runtime = (Resolve-Path -LiteralPath $Runtime).Path
$runtimeRoot = Split-Path $Runtime -Parent
$build = Join-Path $workspace 'experimental-build'
$package = Join-Path $build 'native-ime-package'
$manifest = Get-Content (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json
# Replace development paths with relocatable, verified model assets for Setup.
$manifest.Files = @($manifest.Files | Where-Object Name -NE 'context-model.json')
foreach ($file in $manifest.Files) {
    if ((Get-FileHash (Join-Path $package $file.Name)).Hash -ne $file.SHA256) { throw "Build package checksum mismatch: $($file.Name)" }
}
$dirty = & git -C $workspace status --porcelain
if ($LASTEXITCODE -ne 0 -or $dirty) { throw 'Commit all source changes before packaging corresponding sources.' }
$version = (& git -C $workspace rev-parse HEAD).Trim()
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$root = Join-Path $build ('transfer-' + $stamp)
$name = 'Meltype-Native-Google-windows-x64'
$stage = Join-Path $root $name
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$stagePackage = Join-Path $stage 'experimental-build/native-ime-package'
New-Item -ItemType Directory -Path $stagePackage -Force | Out-Null
foreach ($file in $manifest.Files) { Copy-Item -LiteralPath (Join-Path $package $file.Name) -Destination (Join-Path $stagePackage $file.Name) }
$manifest.Files += @(& (Join-Path $PSScriptRoot 'Add-BundledContextModel.ps1') -Stage $stagePackage -ModelAssets $ModelAssets -RuntimeDllRoot $RuntimeDllRoot)
@{ Architecture = 'x64'; Portable = $true; SourceCommit = $version; NativeRegistration=$manifest.NativeRegistration; Files = $manifest.Files } |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $stagePackage 'manifest.json') -Encoding UTF8
$scripts = Join-Path $stage 'tools/native-ime'
New-Item -ItemType Directory -Path $scripts -Force | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'NativeContextModel.ps1') (Join-Path $scripts 'NativeContextModel.ps1')
foreach ($script in @('Set-NativeShortcuts.ps1','Uninstall-InstalledNativeIme.ps1','NativeGuiCommon.ps1','Host-NativeControlPanel.ps1','Open-NativeControlPanel.ps1','Open-NativeSnippets.ps1','Invoke-NativeGuiAction.ps1','Update-NativeIme.ps1','Set-InstalledNativeAutoStart.ps1','NativeAutoStart.ps1','Set-NativeAutoStart.ps1','Install-NativeIme.ps1','Start-NativeIme.ps1','Wait-NativeBroker.ps1','Stop-NativeIme.ps1','Uninstall-NativeIme.ps1','Host-NativeBroker.ps1','Backup-State.ps1','Start-Resident.ps1','Host-Resident.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $scripts $script)
}
foreach($script in @('NativeProtectedPackage.ps1','Install-ProtectedNativePackage.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $scripts $script)}
foreach($script in @('NativeInstaller.ps1','Invoke-NativeSetup.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $scripts $script)}
foreach($script in @('NativeReleaseUpdater.ps1','Check-NativeRelease.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination (Join-Path $scripts $script)}
foreach ($launcher in @('Enable-NativeAutoStart.cmd','Disable-NativeAutoStart.cmd','Install-NativeIme.cmd','Start-NativeIme.cmd','Stop-NativeIme.cmd','Uninstall-NativeIme.cmd')) {
    Copy-Item -LiteralPath (Join-Path $workspace $launcher) -Destination (Join-Path $stage $launcher)
}
Copy-Item -LiteralPath (Join-Path $workspace 'LICENSE') -Destination (Join-Path $stage 'LICENSE')
Copy-Item -LiteralPath (Join-Path $workspace 'SECURITY.md') -Destination (Join-Path $stage 'SECURITY.md')
Copy-Item -LiteralPath (Join-Path $workspace 'Meltype-Settings.exe') -Destination (Join-Path $stage 'Meltype-Settings.exe')
Copy-Item -LiteralPath (Join-Path $workspace 'native/tip/meltype.ico') -Destination (Join-Path $stage 'Meltype.ico')
Copy-Item -LiteralPath (Join-Path $workspace 'README.txt') -Destination (Join-Path $stage 'README.txt')
Copy-Item -LiteralPath (Join-Path $workspace 'README.UPSTREAM.md') -Destination (Join-Path $stage 'README.UPSTREAM.md')
$stageDocs=Join-Path $stage 'docs'
New-Item -ItemType Directory -Path $stageDocs -Force|Out-Null
Copy-Item -LiteralPath (Join-Path $workspace 'docs/NATIVE_SEARCH.md') -Destination (Join-Path $stageDocs 'NATIVE_SEARCH.md')
Copy-Item -LiteralPath (Join-Path $workspace 'docs/NATIVE_RELEASE_UPDATE.md') -Destination (Join-Path $stageDocs 'NATIVE_RELEASE_UPDATE.md')
Copy-Item -LiteralPath (Join-Path $workspace 'docs/NAZUNA_DIAGNOSTICS.md') -Destination $stageDocs
foreach ($model in @('nazuna','zenzai')) {
    $assets = Join-Path $workspace "native/$model/bin"
    if (-not (Get-ChildItem -LiteralPath $assets -Filter '*.gguf' -File -ErrorAction SilentlyContinue)) {
        throw "Missing bundled model: $model"
    }
    Copy-Item -LiteralPath $assets -Destination (Join-Path $stage "experimental-build/$model") -Recurse
}
# Ship the plain-text guide, separate model explanation, and referenced illustrations.
$readme = (Get-Content -LiteralPath (Join-Path $workspace 'README.txt') -Raw) + "`n" +
    (Get-Content -LiteralPath (Join-Path $workspace 'docs/ZENZ.txt') -Raw)
foreach ($link in [regex]::Matches($readme, '(?m)^\s*(docs/[A-Za-z0-9_./-]+)')) {
    $relative = $link.Groups[1].Value
    $target = Join-Path $stage $relative
    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $workspace $relative) -Destination $target
}
Set-Content (Join-Path $stage 'SOURCE_VERSION.txt') $version -Encoding ASCII
$sourceArchive = Join-Path $stage 'corresponding-source.zip'
& git -C $workspace archive --format=zip --output $sourceArchive HEAD
if ($LASTEXITCODE -ne 0) { throw 'Corresponding source archive failed' }
$runtimeTarget = Join-Path $stage 'runtime'
New-Item -ItemType Directory -Path $runtimeTarget -Force | Out-Null
foreach ($item in Get-ChildItem -LiteralPath $runtimeRoot -Force) {
    if ($item.Name -in @('preview','build.manifest','build.manifest.sig') -or $item.Name -like '*.profile.ps1') { continue }
    Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $runtimeTarget $item.Name) -Recurse
}
foreach ($required in @('pwsh.exe','LICENSE.txt','ThirdPartyNotices.txt','ref')) {
    if (-not (Test-Path -LiteralPath (Join-Path $runtimeTarget $required))) { throw "Runtime component missing: $required" }
}
$destination = Join-Path $workspace 'distributions'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$zip = Join-Path $destination ($name + '-' + $stamp + '.zip')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($root, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$hash = (Get-FileHash -LiteralPath $zip).Hash
Set-Content ($zip + '.sha256') ($hash + '  ' + (Split-Path $zip -Leaf)) -Encoding ASCII
Write-Output $zip
Write-Output ('SHA256: ' + $hash)
