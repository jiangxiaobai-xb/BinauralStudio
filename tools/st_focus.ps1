param([string]$ProcName = 'SpatialTheater', [switch]$Topmost, [switch]$UnTopmost)
$ProgressPreference = 'SilentlyContinue'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class W {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte sc, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
$p = Get-Process $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $p) { "no process $ProcName"; exit 0 }
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { "no main window handle"; exit 0 }

if ($UnTopmost) {
  [W]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) | Out-Null
  "untopmost hwnd=$h"; exit 0
}
if ($Topmost) {
  [W]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0013) | Out-Null
  "topmost hwnd=$h title='$($p.MainWindowTitle)'"; exit 0
}

[W]::keybd_event(0x12, 0, 0, [IntPtr]::Zero)
[W]::keybd_event(0x12, 0, 2, [IntPtr]::Zero)
[W]::ShowWindow($h, 9) | Out-Null
[W]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) | Out-Null
[W]::BringWindowToTop($h) | Out-Null
[W]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 350
[W]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) | Out-Null
$r = New-Object W+RECT
[W]::GetWindowRect($h, [ref]$r) | Out-Null
"focused hwnd=$h title='$($p.MainWindowTitle)' rect=$($r.Left),$($r.Top),$($r.Right),$($r.Bottom)"
