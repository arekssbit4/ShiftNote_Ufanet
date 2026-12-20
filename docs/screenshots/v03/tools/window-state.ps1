param([string]$Out = "")
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class W32 {
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
  [DllImport("user32.dll", EntryPoint="GetWindowLongPtr")] public static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll", EntryPoint="GetWindowLong")] public static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
  public static long ExStyle(IntPtr h) { return IntPtr.Size == 8 ? GetWindowLongPtr64(h, -20).ToInt64() : GetWindowLong32(h, -20).ToInt64(); }
  public static string Title(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }
  public static uint PidOf(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
}
"@
$lines = New-Object System.Collections.Generic.List[string]
$timestamp = (Get-Date).ToString("yyyy-MM-ddTHH:mm:sszzz")
$lines.Add("timestamp: $timestamp")
$fg = [W32]::GetForegroundWindow()
$fgPid = [W32]::PidOf($fg)
$fgProc = try { (Get-Process -Id $fgPid -ErrorAction Stop).ProcessName } catch { "?" }
$lines.Add("foreground: hwnd=$fg title=`"$([W32]::Title($fg))`" pid=$fgPid process=$fgProc")
$procs = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue)
$lines.Add("shiftnote_processes: " + $procs.Count)
foreach ($p in $procs) {
  $h = $p.MainWindowHandle
  $vis = if ($h -ne [IntPtr]::Zero) { [W32]::IsWindowVisible($h) } else { $false }
  $ico = if ($h -ne [IntPtr]::Zero) { [W32]::IsIconic($h) } else { $false }
  $ex = if ($h -ne [IntPtr]::Zero) { [W32]::ExStyle($h) } else { 0 }
  $top = (($ex -band 0x8) -ne 0)
  $lines.Add("process: pid=$($p.Id) mainWindowHandle=$h title=`"$([W32]::Title($h))`" visible=$vis minimized=$ico topmost=$top exstyle=0x$($ex.ToString('X'))")
}
$text = ($lines -join "`n")
if ($Out -ne "") { Set-Content -Path $Out -Value $text -Encoding UTF8 }
Write-Output $text
