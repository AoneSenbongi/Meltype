$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'NativeGuiCommon.ps1')
$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Host-NativeControlPanel.ps1'),[ref]$tokens,[ref]$errors)
if($errors){throw 'GUI parse failed'}
$tick=$ast.Find({param($n) $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -eq 'Add_Tick'},$true)
function Get-NativeGuiContext {return @{Installed=$script:fixtureInstalled}}
function Test-NativeUpdateRequired {return $false}
function Get-ItemProperty {if($script:fixtureAuto){return [pscustomobject]@{MeltypeNativeGoogle="fixture"}};return $null}
function Test-Path {param($LiteralPath) return $script:fixtureRunning}
function Test-NativeBrokerRunning {param($UserSid) return $script:fixtureRunning}
$script:fixtureInstalled=$true; $workspace='fixture'; $sid='fixture'; $script:actionProcess=$null
$showEvent=[pscustomobject]@{}; $showEvent|Add-Member ScriptMethod WaitOne {param($timeout) return $false}
$status=[pscustomobject]@{Text=''}
$buttons=@{}
foreach($key in @('Install','Update','Start','Stop','Enable','Disable')){$buttons[$key]=[pscustomobject]@{Enabled=$true;Text=''}}
foreach($running in @($true,$false)){
 $script:fixtureRunning=$running
 & $tick.Arguments[0].ScriptBlock.GetScriptBlock()
 if($buttons.Start.Enabled -eq $running -or $buttons.Stop.Enabled -ne $running){throw "Start/Stop buttons do not match running=$running"}
}
$autoToggle=[pscustomobject]@{Enabled=$true;Checked=$false}
foreach($installed in @($true,$false)){
 foreach($auto in @($true,$false)){
  $script:fixtureInstalled=$installed; $script:fixtureAuto=$auto
  $buttons.Uninstall=[pscustomobject]@{Enabled=$true;Text=''}
  & $tick.Arguments[0].ScriptBlock.GetScriptBlock()
  if($autoToggle.Enabled -ne $installed -or $autoToggle.Checked -ne ($installed -and $auto) -or $buttons.Uninstall.Enabled -ne $installed){throw 'Auto-start toggle/uninstall do not follow installed state'}
 }
}
$script:fixtureInstalled=$true
$script:toggleCalls=[Collections.Generic.List[string]]::new()
function Start-Action([string]$Action){$script:toggleCalls.Add($Action)}
$changed=$ast.FindAll({param($n) $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -eq 'Add_CheckedChanged'},$true)
if (@($changed | Where-Object { $_.Expression.VariablePath.UserPath -in 'autoToggle','directToggle','tabToggle' }).Count -ne 3){throw 'Auto-start and two input features must be setting toggles'}
$autoChanged=@($changed|Where-Object {$_.Expression.VariablePath.UserPath -eq 'autoToggle'})
if($autoChanged.Count -ne 1){throw 'Auto-start handler is missing'}
foreach($checked in @($true,$false)){
 $autoToggle.Checked=$checked
 & $autoChanged[0].Arguments[0].ScriptBlock.GetScriptBlock()
}
if($script:toggleCalls -join ',' -ne 'Enable,Disable'){throw 'Toggle actions are routed incorrectly'}
$script:toggleCalls.Clear();$script:refreshingAutoStart=$true
foreach($event in $autoChanged){& $event.Arguments[0].ScriptBlock.GetScriptBlock()}
if($script:toggleCalls.Count){throw 'Refreshing state triggered a setting change'}
$script:refreshingAutoStart=$false
$errorText="Protected package operation did not return a result.`n発生場所 C:\fixture.ps1:44`n+ throw failure`nFullyQualifiedErrorId: failure"
$human=Get-NativeGuiErrorMessage $errorText
if($human -match 'Protected package|FullyQualified|発生場所|throw' -or $human -notmatch '管理者' -or $human -notmatch '確認'){throw 'Raw protected package failure remains in user message'}
$cancel=Get-NativeGuiErrorMessage 'The operation was canceled by the user. (1223)'
if($cancel -notmatch 'キャンセル'){throw 'Cancellation is not explained'}
$cancelJapanese=Get-NativeGuiErrorMessage 'Start-Process : このコマンドは、次のエラーのため実行できません: この操作はユーザーによって取り消されました。'
if($cancelJapanese -notmatch '管理者' -or $cancelJapanese -notmatch 'キャンセル'){throw 'Japanese Windows cancellation is not explained'}
$unknown=Get-NativeGuiErrorMessage 'unexpected technical failure'
if($unknown -match 'unexpected' -or $unknown -notmatch 'もう一度'){throw 'Unknown failure is not actionable'}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$layout=[Windows.Forms.TableLayoutPanel]::new()
try{
 $dictionary=$ast.Find({param($n) $n -is [Management.Automation.Language.ForEachStatementAst] -and $n.Extent.Text -like '*word_register_dialog*' -and $n.Extent.Text -like '*$layout.Controls.Add*'},$true)
 & ([scriptblock]::Create($dictionary.Extent.Text))
 foreach($button in $layout.Controls){
  if($button.FlatStyle -ne [Windows.Forms.FlatStyle]::Flat -or $button.FlatAppearance.BorderColor.ToArgb() -ne [Drawing.Color]::LightGray.ToArgb() -or -not $button.TabStop){throw 'Dictionary buttons still have default blue focus styling or lost keyboard access'}
 }
}finally{$layout.Dispose()}
Write-Output 'PASS: start/stop actions, auto-start setting, uninstall availability, Japanese guidance and dictionary styling'
