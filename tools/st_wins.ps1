$ProgressPreference = 'SilentlyContinue'
$src = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class LW {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public struct RECT { public int Left, Top, Right, Bottom; }
  public static string List() {
    var sb = new StringBuilder();
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var t = new StringBuilder(256); GetWindowTextW(h, t, 256);
      RECT r; GetWindowRect(h, out r);
      uint pid; GetWindowThreadProcessId(h, out pid);
      string title = t.ToString();
      if (title.Length == 0) return true;
      sb.AppendLine(h + "|pid=" + pid + "|" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + "|" + title);
      return true;
    }, IntPtr.Zero);
    return sb.ToString();
  }
}
'@
Add-Type -TypeDefinition $src
[LW]::List() | Out-File -FilePath 'C:\Windows\Temp\st_wins.txt' -Encoding UTF8
"procs:"
Get-Process SpatialTheater -ErrorAction SilentlyContinue | ForEach-Object { "pid=" + $_.Id + " title='" + $_.MainWindowTitle + "' hwnd=" + $_.MainWindowHandle + " session=" + $_.SessionId }
