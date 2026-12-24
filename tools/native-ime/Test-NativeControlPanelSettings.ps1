$ErrorActionPreference='Stop'
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('Meltype-inline-ui-'+[Guid]::NewGuid().ToString('N'))
$oldLocal=$env:LOCALAPPDATA
New-Item -ItemType Directory (Join-Path $fixture 'MeltypeNativeGoogle') -Force|Out-Null
$path=Join-Path $fixture 'MeltypeNativeGoogle/input-preferences.json'
[IO.File]::WriteAllText($path,'{"LearningEnabled":false,"DirectModeAutoDetect":false,"FutureOption":"keep"}')
$scriptPath=Join-Path $PSScriptRoot 'Host-NativeControlPanel.ps1'
$source=[IO.File]::ReadAllText($scriptPath)
$needle='$form.Show(); $form.PerformLayout(); [Windows.Forms.Application]::DoEvents()'
if(-not $source.Contains($needle) -or $source.Contains('Windows.Forms.LinkLabel')){throw 'Inline panel or render hook does not match'}
$source=$source.Replace('$PSScriptRoot',("'"+$PSScriptRoot.Replace("'","''")+"'"))
$source=$source.Replace($needle,('$form.ShowInTaskbar=$false; $form.StartPosition="Manual"; $form.Location=[Drawing.Point]::new(-30000,-30000); '+$needle+"`n"+@'
        $normalSize=$form.Size
        foreach($size in @($normalSize,$form.MinimumSize,$normalSize)){
            if($form.Size -eq $form.MinimumSize){
                foreach($button in @($diagnosticsButton,$punctuationSave)+@($footer.Controls)){
                    $button.Padding=[Windows.Forms.Padding]::new(11,2,11,2)
                }
            }
            $form.Size=$size
            $form.PerformLayout()
            [Windows.Forms.Application]::DoEvents()
            $issues=@()
            foreach($row in @($engineRow,$footer,$punctuationRow,$features)){
                foreach($child in $row.Controls){
                    if($child.Visible -and !$row.ClientRectangle.Contains($child.Bounds)){
                        $issues+="$($child.Text) $($child.Bounds) exceeds $($row.ClientSize)"
                    }
                }
            }
            if($inputScroll.HorizontalScroll.Visible){$issues+="horizontal scroll $($inputScroll.ClientSize) display=$($inputScroll.DisplayRectangle)"}
            if($issues){throw ($issues -join '; ')}
        }
        $commaChoice.SelectedIndex=0
        $periodChoice.SelectedIndex=2
        $punctuationSave.PerformClick()
        $learningButton.PerformClick()
        if (!(Get-NativeInputPreferences).LearningEnabled) { throw 'Learning did not resume.' }
        $learningButton.PerformClick()
        $tabToggle.Checked=$false
        $inputChecks.CalculatorCandidates.Checked=$false
        $inputChecks.EscStepsBack.Checked=$true
        $inputChecks.CursorIntoBrackets.Checked=$true
        $bindingText.Text='T=F6;Y=F7'
        $inputSave.PerformClick()
'@))
try {
    $env:LOCALAPPDATA=$fixture
    & ([scriptblock]::Create($source)) -RenderTo (Join-Path $fixture 'panel.png') -RenderInputBottom
    $saved=Get-Content $path -Raw|ConvertFrom-Json
    if($saved.CalculatorCandidates -or -not $saved.EscStepsBack -or -not $saved.CursorIntoBrackets -or $saved.ControlKeyBindings -ne 'T=F6;Y=F7'){throw 'Inline Save button did not save the selected values'}
    if ($saved.Comma -ne [string][char]0x3001 -or $saved.Period -ne '.' -or $saved.TabConversion -ne $false) {
        throw 'Other panel actions lost punctuation or Tab settings.'
    }
    if($saved.LearningEnabled -or $saved.DirectModeAutoDetect -or $saved.FutureOption -ne 'keep'){throw 'Inline Save lost existing settings'}
    Write-Output 'PASS: main-window inline checkboxes and Control field saved by actual Save handler; existing fields retained; no separate settings link'
} finally {
    $env:LOCALAPPDATA=$oldLocal
    # Keep the small fixture for diagnostic review; it contains synthetic settings only.
}
