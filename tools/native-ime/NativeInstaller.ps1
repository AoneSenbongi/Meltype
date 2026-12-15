function Assert-NativeInstallerUser([string]$ExpectedSid) {
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ($sid -ne $ExpectedSid) { throw '管理者確認には、セットアップを開始したWindowsアカウントを使用してください。' }
}

function Invoke-NativeInstallerElevation([string]$Root,[string]$Action) {
    $result=Join-Path $Root ('experimental-build/setup-result-'+[Guid]::NewGuid().ToString('N')+'.json')
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $hostExe=Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe'
    $arguments='-NoProfile -ExecutionPolicy Bypass -File '+(ConvertTo-NativeGuiArgument (Join-Path $Root 'tools/native-ime/Invoke-NativeSetup.ps1'))+
        ' -ElevatedAction '+$Action+' -ExpectedSid '+$sid+' -ResultFile '+(ConvertTo-NativeGuiArgument $result)
    $process=Start-Process $hostExe -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
    try {
        if (-not (Test-Path -LiteralPath $result)) { throw ('Protected package operation did not return a result. Exit code: '+$process.ExitCode) }
        $completed=Get-Content -LiteralPath $result -Raw|ConvertFrom-Json
        if (-not $completed.Success -or $process.ExitCode -ne 0) { throw $completed.Output }
    } finally {
        $process.Dispose()
        if(Test-Path -LiteralPath $result){Remove-Item -LiteralPath $result}
    }
}

function Install-NativeGoogleDependency {
    $ProgressPreference='SilentlyContinue'
    $url='https://dl.google.com/release2/misc/njkgqollpaugzbfmdwdhbz7vqu_3.35.6350.0/GoogleJapaneseInput64-3.35.6350.0.msi'
    $expectedHash='7CCFA2691DD57C3B63C76815F3A95B9706AB3ACAD574C0124FAF198E4CAB619D'
    $package=Join-Path ([IO.Path]::GetTempPath()) ('GoogleJapaneseInput-'+[Guid]::NewGuid().ToString('N')+'.msi')
    try {
        Invoke-WebRequest -Uri $url -UseBasicParsing -OutFile $package -TimeoutSec 120
        $signature=Get-AuthenticodeSignature -LiteralPath $package
        if((Get-FileHash -LiteralPath $package).Hash -ne $expectedHash -or
            $signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Google LLC,'){
            throw 'Google Japanese Input installer verification failed.'
        }
        $msiexec=Join-Path $env:WINDIR 'System32/msiexec.exe'
        $arguments='/i '+(ConvertTo-NativeGuiArgument $package)+' /passive /norestart'
        $process=Start-Process $msiexec -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        $code=$process.ExitCode
        $process.Dispose()
        if($code -ne 0 -and $code -ne 3010){throw "Google Japanese Input installer exited with code $code."}
    } finally {
        if(Test-Path -LiteralPath $package){Remove-Item -LiteralPath $package}
    }
}

function Invoke-NativeInstaller([string]$Root,[string]$Mode,[bool]$Desktop) {
    $context=Get-NativeGuiContext $Root
    if($Mode -eq 'Uninstall') {
        if($context.Installed){Invoke-NativeInstallerElevation $Root 'Uninstall'}
        & (Join-Path $Root 'tools/native-ime/Set-NativeShortcuts.ps1') -WorkspaceRoot $Root -Remove
        return
    }
    try { $googleTool=Get-NativeGoogleTool } catch {
        Install-NativeGoogleDependency
        $googleTool=Get-NativeGoogleTool
        $converter=Join-Path (Split-Path -Parent $googleTool) 'GoogleIMEJaConverter.exe'
        $sessionId=(Get-Process -Id $PID).SessionId
        if(-not (Get-Process GoogleIMEJaConverter -ErrorAction SilentlyContinue | Where-Object SessionId -EQ $sessionId)){
            Start-Process -FilePath $converter -WindowStyle Hidden
        }
        $deadline=[DateTime]::UtcNow.AddSeconds(30)
        do {
            if([IO.Directory]::GetFiles('\\.\pipe\') | Where-Object { [IO.Path]::GetFileName($_) -like 'googlejapaneseinput.*.session' }){break}
            if([DateTime]::UtcNow -ge $deadline){throw 'Google conversion service did not become ready within 30 seconds.'}
            Start-Sleep -Milliseconds 250
        } while($true)
    }
    $previousPanelRoot=Get-NativePanelShortcutRoot
    $previousVersion=$context.State.NativeVersion
    Assert-NativeUpdatePackage (Join-Path $Root 'experimental-build/native-ime-package')|Out-Null
    if($context.Installed) {
        & (Join-Path $Root 'tools/native-ime/Update-NativeIme.ps1') -NoRestartPanel
    } else {
        Invoke-NativeInstallerElevation $Root 'Install'
    }
    $context=Get-NativeGuiContext $Root
    if(-not $context.Installed){throw 'IMEの登録を確認できませんでした。管理画面からインストールをやり直してください。'}
    & (Join-Path $Root 'tools/native-ime/Set-NativeShortcuts.ps1') -WorkspaceRoot $Root -NoDesktop:(-not $Desktop)
    & (Join-Path $context.Scripts 'Start-NativeIme.ps1')
    Restart-NativeControlPanel $Root $context.Root $previousPanelRoot $previousVersion
}
