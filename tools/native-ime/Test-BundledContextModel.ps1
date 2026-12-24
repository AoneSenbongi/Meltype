param([Parameter(Mandatory)][string]$ModelAssets)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $PSScriptRoot 'NativeContextModel.ps1')
$fixture=Join-Path $root ('experimental-build/bundled model test '+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixture|Out-Null
$files=@(& (Join-Path $PSScriptRoot 'Add-BundledContextModel.ps1') -Stage $fixture -ModelAssets $ModelAssets)
$config=Get-Content (Join-Path $fixture 'context-model.json') -Raw|ConvertFrom-Json
# b4846 depends on the C++ runtime and OpenMP even on a machine without a system-wide redist.
$runtime=@('msvcp140.dll','msvcp140_codecvt_ids.dll','vcruntime140.dll','vcruntime140_1.dll','vcomp140.dll')
foreach($name in $runtime){
    if($name -notin $files.Name -or $name -notin $config.Assets.Path){throw "Missing bundled runtime: $name"}
    $hash=(Get-FileHash -LiteralPath (Join-Path $fixture $name)).Hash
    if(($files|Where-Object Name -eq $name).SHA256 -ne $hash){throw "Runtime manifest mismatch: $name"}
}
$model=$null
try {
    # Old implementation fails here: absolute paths were required even for bundled files.
    $model=Start-NativeContextModel $fixture $fixture
    $request=@{prompt="`u{EE02}川を渡る。`u{EE00}ハシ`u{EE01}";grammar='root ::= "橋" | "箸"';n_predict=16;temperature=0;seed=0}
    $response=Invoke-RestMethod ($model.Endpoint+'completion') -Method Post -ContentType 'application/json' -Body ([Text.Encoding]::UTF8.GetBytes(($request|ConvertTo-Json)))
    if($response.content -notin @('橋','箸')){throw 'Model response is outside candidates'}
    $modules=(Get-Process -Id $model.Process.Id).Modules
    foreach($name in $runtime){
        if((Join-Path $fixture $name) -notin $modules.FileName){throw "Model did not load its own runtime: $name"}
    }
    $ownedId=$model.Process.Id
    Stop-NativeContextModel $model;$model=$null
    if(Get-Process -Id $ownedId -ErrorAction SilentlyContinue){throw 'Bundled model process did not stop'}
    $relocated=$fixture+' relocated'
    # Both checked targets remain inside this worktree's experimental-build directory.
    if(-not [IO.Path]::GetFullPath($relocated).StartsWith([IO.Path]::GetFullPath((Join-Path $root 'experimental-build'))+[IO.Path]::DirectorySeparatorChar)){throw 'Invalid test destination'}
    Move-Item -LiteralPath $fixture -Destination $relocated
    $fixture=$relocated
    $model=Start-NativeContextModel $fixture $fixture
    Stop-NativeContextModel $model;$model=$null
    foreach($badPath in @('../llama-server.exe','..\llama-server.exe','C:llama-server.exe','sub/llama-server.exe')){
        $bad=$config|ConvertTo-Json -Depth 5|ConvertFrom-Json
        $bad.ServerPath=$badPath;$bad.Assets[0].Path=$badPath
        $bad|ConvertTo-Json -Depth 5|Set-Content (Join-Path $fixture 'context-model.json') -Encoding utf8
        $rejected=$false
        try{Start-NativeContextModel $fixture $fixture|Out-Null}catch{$rejected=$_.Exception.Message -like '*path*'}
        if(-not $rejected){throw ('Invalid bundled path accepted: '+$badPath)}
    }
    $config.Assets[0].SHA256='0'*64
    $config|ConvertTo-Json -Depth 5|Set-Content (Join-Path $fixture 'context-model.json') -Encoding utf8
    $rejected=$false
    try{Start-NativeContextModel $fixture $fixture|Out-Null}catch{$rejected=$_.Exception.Message -like '*checksum*'}
    if(-not $rejected){throw 'Tampered bundled model asset accepted'}
    'PASS: verified app-local VC runtime; relative bundled assets; real inference; owned shutdown; relocated package; traversal rejected; tampering rejected'
}finally{if($model){Stop-NativeContextModel $model}}
