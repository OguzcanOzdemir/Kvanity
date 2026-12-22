# Runs both real apps on Windows. The Sender shows a file, pictures of the screen stand in for the
# camera, and the file the Receiver saves must match the original. Screenshots go to shots/.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public struct Rect { public int L, T, R, B; }
public static class Mouse {
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out Rect r, int size);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
}
'@
$root = Split-Path $PSScriptRoot
$shots = New-Item -ItemType Directory -Force "$root\shots"
$cam = New-Item -ItemType Directory -Force "$env:TEMP\Webcam"
if (Get-Command Set-DisplayResolution -ErrorAction SilentlyContinue) { Set-DisplayResolution -Width 1920 -Height 1080 -Force -ErrorAction SilentlyContinue; Start-Sleep 2 }

# The whole screen, or only the window of $p with $margin pixels around it
function Grab($path, $p, $margin = 0) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  if ($p) {
    $r = New-Object Rect
    [void][Mouse]::DwmGetWindowAttribute((Get-Process -Id $p.Id).MainWindowHandle, 9, [ref]$r, 16)
    $b = [System.Drawing.Rectangle]::Intersect($b, [System.Drawing.Rectangle]::FromLTRB($r.L - $margin, $r.T - $margin, $r.R + $margin, $r.B + $margin))
  }
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
  $format = if ("$path" -like '*.bmp') { [System.Drawing.Imaging.ImageFormat]::Bmp } else { [System.Drawing.Imaging.ImageFormat]::Png }
  $bmp.Save($path, $format); $g.Dispose(); $bmp.Dispose()
}
function Theme($app, $name, $extra) {
  $d = New-Item -ItemType Directory -Force "$env:APPDATA\Kvanity"
  Set-Content "$d\$app.ini" (@("theme=$name") + $extra)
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

# Sends a random file of $size bytes with one of the "Codes at once" settings (0 = 1 code, 3 = 8 codes)
function Transfer($name, $size, $codes, $senderTheme, $receiverTheme) {
  $src = "$env:TEMP\$name"
  $bytes = New-Object byte[] $size
  (New-Object Random 7).NextBytes($bytes)
  [IO.File]::WriteAllBytes($src, $bytes)
  $dst = Join-Path $env:USERPROFILE "Downloads\$name"
  Remove-Item $dst, "$cam\*" -ErrorAction SilentlyContinue
  $tag = [IO.Path]::GetFileNameWithoutExtension($name)

  Theme Sender $senderTheme "codesAtOnce=$codes"
  $s = Start-App Sender "`"$src`""
  Grab "$shots\$tag-1-ready.png" $s
  Press $s 'Start sending'
  $until = (Get-Date).AddSeconds(28); $i = 0
  while ((Get-Date) -lt $until) { Grab ("$cam\{0:000}.bmp" -f $i++) $s 40; Start-Sleep -Milliseconds 60 }
  Write-Host "$name : $i camera frames"
  Grab "$shots\$tag-2-sending.png" $s
  Stop-Process $s

  $env:KVANITY_TEST_CAMERA = "$cam"
  Theme Receiver $receiverTheme
  $r = Start-App Receiver
  Grab "$shots\$tag-3-receiving.png" $r
  Press $r 'Save' 60
  Grab "$shots\$tag-4-saved.png" $r
  Stop-Process $r
  if ((Get-FileHash $src).Hash -ne (Get-FileHash $dst).Hash) { throw "$name differs" }
  Write-Host "$name : received file is identical"
}

try {
  Theme Sender Light
  $s = Start-App Sender
  Press $s 'Fine-tune'
  Grab "$shots\options.png" $s
  $null = Find $s 'Codes at once'
  Stop-Process $s

  Transfer 'Project notes.zip' 14000 0 Light Light
  Transfer 'Holiday photos.zip' 50000 3 Dark Dark

  # No camera at all
  $env:KVANITY_TEST_CAMERA = ''
  Theme Receiver Dark
  $r = Start-App Receiver
  Grab "$shots\no-camera.png"
  Stop-Process $r
}
finally {
  Grab "$shots\end.png"
  Get-Process KvanitySender, KvanityReceiver -ErrorAction SilentlyContinue | Stop-Process
}
