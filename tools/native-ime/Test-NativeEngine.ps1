$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
foreach($name in @('Meltype.Core','Meltype.Core.Tests','Meltype','Meltype.Tests')) {
    $assembly=[Reflection.Assembly]::LoadFrom((Join-Path $root ('experimental-build/'+$name+'.dll')))
}
$runner=$assembly.GetType('Meltype.Tests.TestRunner').GetMethod('Main')
foreach($filter in @('NativeEngine','Google')) {
    $arguments=[object[]]::new(1); $arguments[0]=[string[]]@($filter)
    if($runner.Invoke($null,$arguments) -ne 0){throw "Conversion tests failed: $filter"}
}
foreach ($engine in 'Microsoft','CoreV2') {
    & (Join-Path $PSScriptRoot 'Generate-NativeCompositionTrace.ps1') -Engine $engine
    $trace = if ($engine -eq 'CoreV2') { 'native-v2-trace.bin' } else { 'native-microsoft-trace.bin' }
    & (Join-Path $root 'experimental-build/native-composition-test.exe') (Join-Path $root "experimental-build/$trace")
    if ($LASTEXITCODE -ne 0) { throw "$engine conversion trace -> TSF verification failed" }
}
