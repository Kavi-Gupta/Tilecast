param($Source)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$exe="$env:SystemDrive\lt\Tilecast.exe"; New-Item -ItemType Directory (Split-Path $exe) | Out-Null; Copy-Item $Source $exe
$A=[Windows.Automation.AutomationElement]; $C=[Windows.Automation.Condition]::TrueCondition
function Folder { Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'Tilecast-*' | Select-Object -First 1 }
function App { Get-Process Tilecast -ErrorAction SilentlyContinue | ? { $_.Path -like '*\Tilecast-*\Tilecast.exe' } }
function Db($m) { $f=Get-ChildItem "$((Folder).FullName)\data" -Recurse -Filter '*.sqlite' | Select-Object -First 1; python cmd/tilecast/test/seed.py $f.FullName $m; if($LASTEXITCODE){throw 'db'} }
function Shot($n) { $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $m=[Drawing.Bitmap]::new($b.Width,$b.Height); [Drawing.Graphics]::FromImage($m).CopyFromScreen(0,0,0,0,$m.Size)
  $s=[IO.MemoryStream]::new(); $m.Save($s,[Drawing.Imaging.ImageFormat]::Jpeg); $t=[Convert]::ToBase64String($s.ToArray()); for($i=0;$i -lt $t.Length;$i+=4000){ "SHOT $n $($t.Substring($i,[Math]::Min(4000,$t.Length-$i)))" | Out-Host } }
function Wins { $p=(App).Id; $A::RootElement.FindAll('Children',[Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty,$p)) }
function Find($name,$type,$s=12) { $d=(Get-Date).AddSeconds($s); do { foreach($w in Wins){ foreach($e in $w.FindAll('Descendants',[Windows.Automation.PropertyCondition]::new($A::NameProperty,$name))){ if(($e.Current.ControlType.ProgrammaticName -eq "ControlType.$type")){ return $e } } }; Start-Sleep -Milliseconds 200 } while((Get-Date) -lt $d)
  Shot 'fail'; foreach($w in Wins){ $w.FindAll('Descendants',$C) | %{ "$($_.Current.ControlType.ProgrammaticName) | $($_.Current.Name)" } | Out-Host }; throw "not found: $type $name" }
function Click($n,$t) { $e=Find $n $t; $p=$null; try{$e.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()}catch{}; try{$e.SetFocus()}catch{}; if($n -eq "Add Login"){Start-Sleep -Milliseconds 500; Shot "logins"}; if($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$p)){$p.Invoke()}else{ $e.SetFocus(); [Windows.Forms.SendKeys]::SendWait('{ENTER}') }; Start-Sleep -Milliseconds 700; if(-not (App)){throw "died after $n"} }
function TypeIn($n,$v) { $e=Find $n 'Edit'; $e.SetFocus(); Start-Sleep -Milliseconds 200; [Windows.Forms.SendKeys]::SendWait($v); Start-Sleep -Milliseconds 300 }
function Menu { $e=Find 'Test Mac' 'ListItem'; $e.SetFocus(); Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait('+{F10}'); Start-Sleep -Milliseconds 900 }
function Start-App { $script:l=Start-Process $exe -PassThru; $d=(Get-Date).AddSeconds(60); while(-not (App | ? MainWindowHandle -ne 0)){ if((Get-Date) -gt $d){throw 'no window'}; Start-Sleep -Milliseconds 300 }; Start-Sleep 4 }
Start-App; Db seed; [void](App).CloseMainWindow(); $l.WaitForExit(20000) | Out-Null
Start-App; "old database opened: $(Db show)"
Menu; Shot 'menu1'; Click 'Edit…' 'MenuItem'; Start-Sleep 1; Shot 'editor1'

$t='Button'; Click 'Add Login' 'Hyperlink'; Start-Sleep 1
TypeIn 'User Name' 'me'; Click 'Add' $t; [void](Find 'This user is already saved for this computer.' 'Text'); 'duplicate refused'
TypeIn 'User Name' '^aadmin'; TypeIn 'Password' 'pw-admin'; Shot 'login'; Click 'Add' $t; Start-Sleep 1; Shot 'editor2'
Click 'Save' $t; Start-Sleep 1; $r=Db show | ConvertFrom-Json; "saved: $($r -join ' | ')"
$x=($r[3] | ConvertFrom-Json); if($x.username -ne 'admin'){throw 'admin not saved'}
Add-Type -AssemblyName System.Security.Cryptography.ProtectedData
$pw=[Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($x.password),$null,'CurrentUser')); if($pw -ne 'pw-admin'){throw "password $pw"}; 'password is encrypted and correct'
[void](App).CloseMainWindow(); $l.WaitForExit(20000) | Out-Null; Start-App; Shot 'home'
Menu; Click 'Edit…' 'MenuItem'; Start-Sleep 1; Click 'admin' 'ListItem'; Start-Sleep 1; Shot 'edit'; Click 'Make Default' $t; Start-Sleep 1; Shot 'editor3'; Click 'Save' $t; Start-Sleep 1
$r=Db show | ConvertFrom-Json; "swapped: $($r -join ' | ')"; if($r[0] -ne 'admin' -or ($r[3]|ConvertFrom-Json).username -ne 'me'){throw 'not swapped'}
foreach($u in 'admin','me','Other User…'){ Menu
  $s=Find 'Connect As' 'MenuItem'; $s.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1; Shot "as-$u"
  Click $u 'MenuItem'; Start-Sleep 2; "after $u windows: $((Wins | %{$_.Current.Name}) -join ', ')"
  if($u -eq 'admin'){ Shot 'session' } }
$names=(Wins | %{$_.Current.Name}) -join ','; if($names -notmatch 'Test Mac – admin' -or $names -notmatch 'Test Mac – me'){throw "titles: $names"}
'ALL DONE'
