$ProgressPreference = 'SilentlyContinue'
$src = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class ZO {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
  public struct RECT { public int Left, Top, Right, Bottom; }
  public static string List() {
    var sb = new StringBuilder();
    int n = 0;
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var t = new StringBuilder(256); GetWindowTextW(h, t, 256);
      var c = new StringBuilder(256); GetClassNameW(h, c, 256);
      RECT r; GetWindowRect(h, out r);
      uint pid; GetWindowThreadProcessId(h, out pid);
      sb.AppendLine((n++) + " hwnd=" + h + " pid=" + pid + " exstyle=0x" + ((long)GetWindowLongPtr(h, -20)).ToString("X") +
        " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + " class=" + c + " title=" + t);
      return true;
    }, IntPtr.Zero);
    return sb.ToString();
  }
  [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
}
'@
Add-Type -TypeDefinition $src
[ZO]::List() | Out-File -FilePath 'C:\Windows\Temp\st_zorder.txt' -Encoding UTF8
Get-Content 'C:\Windows\Temp\st_zorder.txt' -Encoding UTF8 | Select-Object -First 14
"--- procs"
Get-Process SpatialTheater -ErrorAction SilentlyContinue | ForEach-Object { "SpatialTheater pid=" + $_.Id + " hwnd=" + $_.MainWindowHandle }
