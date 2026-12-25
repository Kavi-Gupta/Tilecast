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
$ok = $true
foreach ($i in 1..12) {
  $r = Rect $h; $x = $r.L + 300; $y = $r.T + 16
  [void][U]::SetCursorPos($x,$y); Start-Sleep -Milliseconds 80
  [U]::mouse_event(2,0,0,0,[IntPtr]::Zero); Start-Sleep -Milliseconds 80
  $dx = if ($i % 2) { 4 } else { -4 }
  foreach ($s in 1..45) { [void][U]::SetCursorPos($x+$dx*$s,$y+$s); Start-Sleep -Milliseconds 12 }
  foreach ($s in 45..1) { [void][U]::SetCursorPos($x+$dx*45,$y+$s); Start-Sleep -Milliseconds 6 }
  [U]::mouse_event(4,0,0,0,[IntPtr]::Zero)
  $n = Rect $h
  if (-not (Alive "drag $i ($($r.L),$($r.T) -> $($n.L),$($n.T))")) { $ok = $false; break }
}
if ($ok) { foreach ($i in 1..400) { [void][U]::SetWindowPos($h,[IntPtr]::Zero,($i*7)%400,($i*3)%200,0,0,0x15); Start-Sleep -Milliseconds 5 }; $ok = Alive 'SetWindowPos' }
Shot after
$t = Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'Tilecast-*' | Select-Object -First 1
if ($t) { Get-ChildItem $t.FullName -Recurse -Include *.log,launcher.* | % { "== $($_.FullName)"; Get-Content $_.FullName -ErrorAction SilentlyContinue } }
Start-Sleep 5
Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=$start} -ErrorAction SilentlyContinue | Where-Object ProviderName -match 'Application Error|\.NET|Windows Error|Hang' | % { "== $($_.ProviderName) $($_.Id)"; $_.Message }
Get-ChildItem $out
