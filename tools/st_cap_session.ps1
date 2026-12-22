param([string]$ProcName = 'SpatialTheater', [string]$Out = 'C:\Users\Public\st_cap_out.png')
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Drawing
$src = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class STC {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  public struct RECT { public int Left, Top, Right, Bottom; }
  public static IntPtr Find(uint targetPid) {
    IntPtr best = IntPtr.Zero; int bestArea = 0;
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid != targetPid) return true;
      RECT r; if (!GetWindowRect(h, out r)) return true;
      int w = r.Right - r.Left, hh = r.Bottom - r.Top;
      if (w < 200 || hh < 200) return true;
      if (w * hh > bestArea) { bestArea = w * hh; best = h; }
      return true;
    }, IntPtr.Zero);
    return best;
  }
  public static bool Rect(IntPtr h, out RECT r) { return GetWindowRect(h, out r); }
}
'@
Add-Type -TypeDefinition $src
$p = Get-Process $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $p) { "no process"; exit 1 }
$h = [STC]::Find([uint32]$p.Id)
if ($h -eq [IntPtr]::Zero) { "no window for pid=" + $p.Id; exit 1 }
$r = New-Object STC+RECT
[STC]::Rect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [STC]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc); $g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$sum = 0; $n = 0
for ($y = 0; $y -lt $ht; $y += 24) { for ($x = 0; $x -lt $w; $x += 24) { $c = $bmp.GetPixel($x, $y); $sum += ($c.R + $c.G + $c.B); $n += 3 } }
$bmp.Dispose()
"pw ok=$ok pid=" + $p.Id + " hwnd=$h size=$w x $ht meanBright=" + [Math]::Round($sum / [Math]::Max(1, $n), 1) + " -> $Out"
