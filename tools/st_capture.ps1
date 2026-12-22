param([string]$ProcName = 'SpatialTheater', [string]$Out = 'C:\Windows\Temp\s2.png')
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Drawing
$src = @'
using System;
using System.Runtime.InteropServices;
public class PW {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@
Add-Type -TypeDefinition $src
$p = Get-Process $ProcName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if ($null -eq $p) { "no window"; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object PW+RECT
[PW]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
if ($w -le 0 -or $ht -le 0) { "bad rect $w x $ht"; exit 1 }
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [PW]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc); $g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
# report mean brightness to detect black capture
$sum = 0; $n = 0
for ($y = 0; $y -lt $ht; $y += 24) { for ($x = 0; $x -lt $w; $x += 24) { $c = $bmp.GetPixel($x, $y); $sum += ($c.R + $c.G + $c.B); $n += 3 } }
$bmp.Dispose()
"pw ok=$ok hwnd=$h size=$w x $ht meanBright=" + [Math]::Round($sum / [Math]::Max(1,$n), 1) + " -> $Out"
