param([Parameter(Mandatory)][string]$Stage,[Parameter(Mandatory)][string]$ModelAssets,
    [Parameter(Mandatory)][string]$RuntimeDllRoot)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$config=Get-Content (Join-Path $root 'native/tsf/context-model.json') -Raw|ConvertFrom-Json
$files=@()
foreach($asset in $config.Assets){
    $name=[IO.Path]::GetFileName($asset.Path)
    $source=Join-Path $ModelAssets $name
    if((Get-FileHash -LiteralPath $source).Hash -ne $asset.SHA256){throw ('Bundled model checksum mismatch: '+$name)}
    Copy-Item -LiteralPath $source -Destination (Join-Path $Stage $name)
    $asset.Path=$name
    $files+=$name
}
$config.ServerPath=[IO.Path]::GetFileName($config.ServerPath)
$config.ModelPath=[IO.Path]::GetFileName($config.ModelPath)
# These x64 MSVC/OpenMP DLLs are loaded by the bundled llama-server and ggml.
# Ship them beside the executable and verify them as part of the model manifest.
foreach($name in @('msvcp140.dll','msvcp140_codecvt_ids.dll','vcruntime140.dll','vcruntime140_1.dll','vcomp140.dll')){
    $source=Join-Path $RuntimeDllRoot $name
    $signature=Get-AuthenticodeSignature -LiteralPath $source
    if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(?:^|, )O=Microsoft Corporation(?:,|$)'){
        throw "Invalid Microsoft runtime DLL signature: $source"
    }
    $bytes=[IO.File]::ReadAllBytes($source)
    $peOffset=[BitConverter]::ToInt32($bytes,0x3c)
    if([BitConverter]::ToUInt16($bytes,$peOffset+4) -ne 0x8664){throw "Expected an x64 runtime DLL: $source"}
    Copy-Item -LiteralPath $source -Destination (Join-Path $Stage $name) -Force
    $config.Assets+=@{Path=$name;SHA256=(Get-FileHash -LiteralPath $source).Hash}
    $files+=$name
}
$config|Add-Member NoteProperty RequireAvx2 $true -Force
$config|ConvertTo-Json -Depth 5|Set-Content (Join-Path $Stage 'context-model.json') -Encoding utf8
$files+='context-model.json'
. (Join-Path $PSScriptRoot 'NativeContextModel.ps1')
Get-NativeVerifiedContextModel $Stage | Out-Null
foreach($name in @('ZENZ-APACHE-2.0.txt','LLAMA-MIT.txt','ZENZ-NOTICE.txt')){
    Copy-Item -LiteralPath (Join-Path $root ('licenses/'+$name)) -Destination (Join-Path $Stage $name)
    $files+=$name
}
foreach($name in $files){@{Name=$name;SHA256=(Get-FileHash -LiteralPath (Join-Path $Stage $name)).Hash}}
