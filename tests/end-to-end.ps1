# Runs both real apps on Windows. The Sender shows a file, pictures of the screen stand in for the
# camera, and the file the Receiver saves must match the original. Screenshots go to shots/.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Mouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
}
'@
$root = Split-Path $PSScriptRoot
$shots = New-Item -ItemType Directory -Force "$root\shots"
$cam = New-Item -ItemType Directory -Force "$env:TEMP\kvanity-camera"
if (Get-Command Set-DisplayResolution -ErrorAction SilentlyContinue) { Set-DisplayResolution -Width 1920 -Height 1080 -Force -ErrorAction SilentlyContinue; Start-Sleep 2 }

function Grab($path) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save($path); $g.Dispose(); $bmp.Dispose()
}
function Theme($app, $name) {
  $d = New-Item -ItemType Directory -Force "$env:APPDATA\Kvanity"
  Set-Content "$d\$app.ini" "theme=$name"
}
function Start-App($app, $arguments) {
  $exe = "$root\src\$app\bin\Release\net472\Kvanity$app.exe"
  $p = if ($arguments) { Start-Process $exe -ArgumentList $arguments -PassThru } else { Start-Process $exe -PassThru }
  Start-Sleep 5
  if ($p.HasExited) { throw "$app exited" }
  $p
}
function Find($p, $name, $seconds = 10) {
  $c = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
  $until = (Get-Date).AddSeconds($seconds)
  do {
    $w = [System.Windows.Automation.AutomationElement]::FromHandle((Get-Process -Id $p.Id).MainWindowHandle)
    $e = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
    if ($e) { return $e }
    Start-Sleep -Milliseconds 300
  } while ((Get-Date) -lt $until)
  throw "'$name' not found"
}
function Press($p, $name, $seconds = 10) {
  $e = Find $p $name $seconds
  $r = $e.Current.BoundingRectangle
  [void][Mouse]::SetCursorPos($r.X + $r.Width / 2, $r.Y + $r.Height / 2)
  Start-Sleep -Milliseconds 200
  [Mouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Mouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep 1
}

$src = "$env:TEMP\Quarterly plan.bin"
$bytes = New-Object byte[] 6000
(New-Object Random 7).NextBytes($bytes)
[IO.File]::WriteAllBytes($src, $bytes)
$dst = Join-Path $env:USERPROFILE 'Downloads\Quarterly plan.bin'
Remove-Item $dst -ErrorAction SilentlyContinue

try {
  Theme Sender Light
  $s = Start-App Sender
  Grab "$shots\1-sender-text.png"
  Press $s 'Fine-tune'
  Grab "$shots\2-sender-options.png"
  Stop-Process $s

  Theme Sender Dark
  $s = Start-App Sender "`"$src`""
  Grab "$shots\3-sender-file.png"
  Press $s 'Start sending'
  $until = (Get-Date).AddSeconds(15); $i = 0
  while ((Get-Date) -lt $until) { Grab ("$cam\{0:000}.bmp.png" -f $i++); Start-Sleep -Milliseconds 80 }
  "$i camera frames"
  Grab "$shots\4-sender-sending.png"
  Stop-Process $s

  $env:KVANITY_TEST_CAMERA = "$cam"
  Theme Receiver Light
  $r = Start-App Receiver
  Grab "$shots\5-receiver-receiving.png"
  Press $r 'Save' 60
  Grab "$shots\6-receiver-saved.png"
  if ((Get-FileHash $src).Hash -ne (Get-FileHash $dst).Hash) { throw 'The received file differs' }
  'The received file is identical'
  Stop-Process $r

  Theme Receiver Midnight
  $r = Start-App Receiver
  $null = Find $r 'Save' 60
  Grab "$shots\7-receiver-midnight.png"
  Stop-Process $r

  # No camera at all
  $env:KVANITY_TEST_CAMERA = ''
  Theme Receiver Dark
  $r = Start-App Receiver
  Grab "$shots\8-receiver-no-camera.png"
  Stop-Process $r
}
finally {
  Grab "$shots\9-end.png"
  Get-Process KvanitySender, KvanityReceiver -ErrorAction SilentlyContinue | Stop-Process
}
