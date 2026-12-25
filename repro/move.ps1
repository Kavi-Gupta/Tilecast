$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory out -Force | Out-Null
$out = (Resolve-Path out).Path
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\Windows Error Reporting\LocalDumps\Tilecast.exe'
New-Item $key -Force | Out-Null
Set-ItemProperty $key DumpFolder $out; Set-ItemProperty $key DumpType 1 -Type DWord
Add-Type @'
using System; using System.Runtime.InteropServices;
public struct R { public int L,T,Rt,B; }
public static class U {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f,int x,int y,uint d,IntPtr e);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out R r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int hh,uint f);
}
'@
function App { Get-Process Tilecast -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*\Tilecast-*\Tilecast.exe' } }
function Rect($h) { $r = New-Object R; [void][U]::GetWindowRect($h, [ref]$r); $r }
function Shot($n) { Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $m=[Drawing.Bitmap]::new($b.Width,$b.Height); [Drawing.Graphics]::FromImage($m).CopyFromScreen(0,0,0,0,$m.Size); $m.Save("$out\$n.jpg",[Drawing.Imaging.ImageFormat]::Jpeg) }
$start = Get-Date
Start-Process (Resolve-Path app/Tilecast.exe)
$d = (Get-Date).AddSeconds(60); do { Start-Sleep -Milliseconds 300; $p = App | Where-Object MainWindowHandle -ne 0 } until ($p -or (Get-Date) -gt $d)
Start-Sleep 4
$h = $p.MainWindowHandle; [void][U]::SetForegroundWindow($h); Shot before
function Alive($what) { Start-Sleep -Milliseconds 300; $a = [bool](App); Write-Host "$(if($a){'alive'}else{'DEAD '}) after $what"; $a }

$folder = Split-Path $p.Path
Get-ChildItem $folder | Select-Object Name, Length | Format-Table -AutoSize | Out-String -Width 160
$mods = Join-Path $out 'mods'; New-Item -ItemType Directory $mods -Force | Out-Null
Copy-Item "$folder\*.dll","$folder\*.exe" $mods
$n = 0
foreach ($pos in @(@(63,80),@(100,100),@(200,150),@(300,200),@(0,0),@(-50,20),@(400,300),@(62,80))) {
  [void][U]::SetWindowPos($h,[IntPtr]::Zero,$pos[0],$pos[1],0,0,0x15); $n++
  if (-not (Alive "single move $n to $($pos -join ',')")) { break }
}
if (App) { foreach ($i in 1..400) { [void][U]::SetWindowPos($h,[IntPtr]::Zero,($i*7)%400,($i*3)%200,0,0,0x15); if (-not (App)) { "died at fast move $i"; break } } }
Start-Sleep 6
$c = 'C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe'
$f = (Get-ChildItem out\*.dmp | Select-Object -First 1).FullName
if ($f) {
  $o = & $c -z $f -i $mods -y 'srv*C:\sym*https://msdl.microsoft.com/download/symbols' -c '.exr -1; .ecxr; kn 80; .echo RAWSTACK; dps @rsp L900; .echo MODS; lmv m Microsoft_UI*; q' 2>&1
  $i = [array]::FindIndex([string[]]$o, [Predicate[string]]{ param($l) $l -match 'ExceptionAddress' })
  $o[$i..($o.Count-1)] | Where-Object { $_ -notmatch '^[0-9a-f`]+\s+[0-9a-f`]+\s*$' }
}
Remove-Item $mods -Recurse
