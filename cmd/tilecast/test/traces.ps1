# Runs the packed app on a real desktop and checks that it keeps its settings in its own file and
# leaves nothing else: traces.ps1 PATH_TO_TILECAST_EXE [SCREENSHOT_PATH]
param([Parameter(Mandatory)][string]$Source, [string]$Screenshot)
$ErrorActionPreference = 'Stop'

$home2 = Join-Path $env:SystemDrive 'trace-test'
New-Item -ItemType Directory $home2 | Out-Null
$exe = Join-Path $home2 'Tilecast.exe'
Copy-Item $Source $exe
$temp = [IO.Path]::GetTempPath()

function Fail($message) { throw "FAIL: $message" }
function Pass($message) { Write-Host "ok   $message" }

function Snapshot {
    $found = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($root in $env:USERPROFILE, $env:ProgramData, $temp) {
        Get-ChildItem $root -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { [void]$found.Add($_.FullName) }
    }
    Get-ChildItem HKCU:\ -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
        [void]$found.Add($_.Name)
        foreach ($value in $_.GetValueNames()) { [void]$found.Add("$($_.Name) -> $value") }
    }
    Get-CimInstance -Namespace root/StandardCimv2 MSFT_NetFirewallRule -ErrorAction SilentlyContinue |
        ForEach-Object { [void]$found.Add("firewall $($_.DisplayName)") }
    # The comma keeps PowerShell from unrolling the set.
    , $found
}

function Folder { Get-ChildItem $temp -Directory -Filter 'Tilecast-*' | Select-Object -First 1 }
function App { Get-Process Tilecast -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*\Tilecast-*\Tilecast.exe' } }

function WaitFor($what, [scriptblock]$condition, $seconds = 60) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $result = & $condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 250
    }
    Get-Process Tilecast -ErrorAction SilentlyContinue | Format-List Id, Path, MainWindowTitle | Out-Host
    if ($folder = Folder) {
        Get-ChildItem $folder.FullName -Filter 'launcher.*' | Out-Host
        Get-ChildItem $folder.FullName -Recurse -Filter '*.log' | ForEach-Object { Get-Content $_.FullName | Out-Host }
    }
    Fail "timed out waiting for $what"
}

function Open { $launcher = Start-Process $exe -PassThru; [void](WaitWindow); $launcher }
function WaitWindow { WaitFor 'the app window' { App | Where-Object { $_.MainWindowHandle -ne 0 } } }
function Close($launcher) {
    [void](App).CloseMainWindow()
    [void](WaitFor 'the launcher to end' { $launcher.HasExited })
    if ($launcher.ExitCode -ne 0) { Fail "the launcher ended with $($launcher.ExitCode)" }
}
function Marker($name) { Join-Path (Folder).FullName "data\$name" }

$before = Snapshot

$launcher = Open
Start-Sleep 5
if ($Screenshot) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    [Drawing.Graphics]::FromImage($bitmap).CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
    $bitmap.Save($Screenshot, [Drawing.Imaging.ImageFormat]::Jpeg)
}
Pass 'the app opens'
Set-Content (Marker first.txt) 'first'
$second = Start-Process $exe -PassThru
[void](WaitFor 'a second launch to end' { $second.HasExited })
[void](WaitFor 'one app process' { @(App).Count -eq 1 })
Pass 'a second launch joins the running app'
Close $launcher
if (Folder) { Fail 'the temporary folder was left behind' }
if (-not (Get-Item $exe -Stream 'Tilecast.*')) { Fail 'no settings were saved' }
Pass 'closing removes the temporary folder and saves the settings'

$launcher = Open
if (-not (Test-Path (Marker first.txt))) { Fail 'the settings were not restored' }
Pass 'the settings come back'
Set-Content (Marker second.txt) 'second'
Stop-Process -Id $launcher.Id -Force
[void](WaitFor 'the app to end with its launcher' { -not (App) })
$launcher = Open
if (-not (Test-Path (Marker second.txt))) { Fail 'the settings of an interrupted run were lost' }
Pass 'an interrupted run is recovered'

$package = Join-Path $home2 'download.exe'
Copy-Item $Source $package
[IO.File]::WriteAllText((Join-Path (Folder).FullName 'launcher.update'), $package)
Close $launcher
[void](WaitWindow)
if (Test-Path "$exe.old") { Fail 'the previous version was left behind' }
if (-not (Test-Path (Marker second.txt))) { Fail 'the update lost the settings' }
Pass 'an update replaces the file and keeps the settings'
[void](App).CloseMainWindow()
[void](WaitFor 'the updated app to end' { -not (Get-Process Tilecast -ErrorAction SilentlyContinue) })
if (Folder) { Fail 'the update left the temporary folder behind' }

Remove-Item $package, $exe
if (Get-ChildItem $home2 -Force) { Fail 'files were left next to the app' }
Remove-Item $home2
# Explorer translates the names of Windows' own components into these caches at any time.
$noise = '\\MrtCache\\|\\Local Settings\\MuiCache\\'
$left = (Snapshot) | Where-Object { -not $before.Contains($_) -and $_ -notmatch $noise }
Write-Host "-- new since the start, from Windows and everything else on this machine:"
$left | ForEach-Object { Write-Host "  $_" }
# Explorer also caches the display name of every program that shows a window.
$own = $left | Where-Object { $_ -match 'tilecast|screensharing' -and $_ -notmatch '\\Windows\\Shell\\MuiCache -> ' }
if ($own) { Fail "the app left:`n$($own -join "`n")" }
Pass 'nothing of the app is left'
