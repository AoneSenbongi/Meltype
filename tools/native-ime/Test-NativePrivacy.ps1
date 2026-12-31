param([ValidateSet('All','Private','Typed')][string]$Mode='All', [ValidateSet('Microsoft','CoreV2')][string]$Engine='Microsoft')
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$build=Join-Path $root 'experimental-build'
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.Core.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $build 'Meltype.dll'))|Out-Null
$fixture=Join-Path $build ('privacy-fixture-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $fixture|Out-Null
[IO.File]::WriteAllText((Join-Path $fixture 'config.json'),'{"showTypedKeys":true}')
[IO.File]::WriteAllText((Join-Path $fixture 'input-preferences.json'),(@{ConversionEngine=$Engine;LearningEnabled=$true} | ConvertTo-Json))
$broker = & (Join-Path $PSScriptRoot 'New-NativeBrokerFixture.ps1') -Fixture $fixture
$refs=@((Join-Path $build 'Meltype.Core.dll'),(Join-Path $build 'Meltype.dll'))+@(Get-ChildItem (Join-Path $PSHOME 'ref') -Filter '*.dll'|ForEach-Object FullName)
Add-Type -Path @($broker,(Join-Path $PSScriptRoot 'NativePrivacyTransportTest.cs')) -ReferencedAssemblies $refs
[NativePrivacyTransportTest]::Run($fixture,$Mode).GetAwaiter().GetResult()
Write-Output "PASS: isolated $Engine broker privacy/normal learning, typed keys and legacy response contract"
