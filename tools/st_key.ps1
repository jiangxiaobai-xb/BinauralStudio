param([string]$ProcName = 'SpatialTheater', [string]$Key = 'D', [int]$Ms = 800, [switch]$KeyUpOnly)
$ProgressPreference = 'SilentlyContinue'
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class PK {
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
}
"@
$p = Get-Process $ProcName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if ($null -eq $p) { "no window"; exit 0 }
$h = $p.MainWindowHandle
$vk = [byte][char]$Key.ToUpper()[0]
$down = 0x0100; $up = 0x0101
$lpDown = [IntPtr]1
$lpUp = [IntPtr](0xC0000001)
if (-not $KeyUpOnly) {
  [PK]::PostMessage($h, $down, [IntPtr]$vk, $lpDown) | Out-Null
  Start-Sleep -Milliseconds $Ms
  [PK]::PostMessage($h, $down, [IntPtr]$vk, [IntPtr]0x40000001) | Out-Null
  Start-Sleep -Milliseconds 60
}
[PK]::PostMessage($h, $up, [IntPtr]$vk, $lpUp) | Out-Null
"posted key=$Key vk=$vk ms=$Ms hwnd=$h"
