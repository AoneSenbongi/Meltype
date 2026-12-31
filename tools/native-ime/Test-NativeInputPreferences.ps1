$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NativeGuiCommon.ps1')
$fixtureRoot = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) ('experimental-build/preferences-test-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixtureRoot) | Out-Null
$script:fixturePath = Join-Path $fixtureRoot 'input-preferences.json'
function Get-NativeInputPreferencesPath { return $script:fixturePath }
try {
    Save-NativeInputPreferences '，' '．' $true -DirectModeAutoDetect $false -TabConversion $false
    Save-NativeInputPreferences '、' '。' $false -ConversionEngine Microsoft
    if ((Get-NativeInputPreferences).DirectModeAutoDetect -or (Get-NativeInputPreferences).TabConversion) { throw 'Other preferences saves lost feature switches.' }
    Save-NativeInputPreferences '，' '．' $false -DirectModeAutoDetect $true -TabConversion $true
    if (-not (Get-NativeInputPreferences).DirectModeAutoDetect -or -not (Get-NativeInputPreferences).TabConversion) { throw 'Feature switches did not round-trip.' }
    foreach ($engine in @('Google','Microsoft','CoreV2')) {
        Save-NativeInputPreferences '，' '．' $true -ConversionEngine $engine
        if ((Get-NativeInputPreferences).ConversionEngine -ne $engine) { throw 'Engine selection did not round-trip.' }
        Save-NativeInputPreferences '、' '。' $false
        if ((Get-NativeInputPreferences).ConversionEngine -ne $engine) { throw 'Punctuation save lost engine selection.' }
    }
    foreach ($comma in @('、','，',',')) {
        foreach ($period in @('。','．','.')) {
            foreach ($learning in @($false,$true)) {
                Save-NativeInputPreferences $comma $period $learning
                $actual = Get-NativeInputPreferences
                if ($actual.Comma -cne $comma -or $actual.Period -cne $period -or $actual.LearningEnabled -ne $learning) { throw 'Preferences did not round-trip.' }
            }
        }
    }
    [IO.File]::WriteAllText($script:fixturePath,'{"Comma":"、","Period":"。","LearningEnabled":true,"FutureOption":"keep"}')
    Save-NativeInputPreferences -ConversionEngine Microsoft
    Save-NativeInputPreferences -ContextAssist Nazuna
    Save-NativeInputPreferences -Options @{ CursorIntoBrackets=$true }
    Save-NativeInputPreferences -DirectModeAutoDetect $false -TabConversion $false
    $saved=Get-Content $script:fixturePath -Raw | ConvertFrom-Json
    if ($saved.Comma -ne '、' -or $saved.Period -ne '。' -or !$saved.LearningEnabled -or
        $saved.ConversionEngine -ne 'Microsoft' -or $saved.ContextAssist -ne 'Nazuna' -or !$saved.NazunaEnabled -or
        !$saved.CursorIntoBrackets -or $saved.DirectModeAutoDetect -or $saved.TabConversion -or $saved.FutureOption -ne 'keep') {
        throw 'Partial preference updates lost existing values.'
    }
    Save-NativeInputPreferences -ContextAssist None -LearningEnabled $false
    $saved=Get-NativeInputPreferences
    if ($saved.NazunaEnabled -or $saved.LearningEnabled) { throw 'Explicitly disabled options were ignored.' }
    Write-Output 'PASS: partial saves retain other preferences and unknown fields, including explicit false values'
    [IO.File]::WriteAllText($script:fixturePath,'broken')
    if ((Get-NativeInputPreferences).LearningEnabled) { throw 'Invalid settings must stop learning.' }
    Write-Output 'PASS: punctuation combinations, learning stop/resume, invalid settings'
} finally {
    if ([IO.File]::Exists($script:fixturePath)) { [IO.File]::Delete($script:fixturePath) }
    [IO.Directory]::Delete($fixtureRoot)
}
