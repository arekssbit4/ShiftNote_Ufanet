# Вспомогательная библиотека UI-автоматизации для живых доказательств v0.2 (Windows PowerShell 5.1).
# Только чтение UIA-дерева и физические клики/ввод в тестовое приложение ShiftNote.

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class SnW32 {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
  [DllImport("user32.dll", EntryPoint="GetWindowLongPtr")] public static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll", EntryPoint="GetWindowLong")] public static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  public static long ExStyle(IntPtr h) { return IntPtr.Size == 8 ? GetWindowLongPtr64(h, -20).ToInt64() : GetWindowLong32(h, -20).ToInt64(); }
  public static string Title(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }
  public static uint PidOf(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
}
"@

# Без DPI-awareness координаты UIA (физические пиксели) и SetCursorPos/CopyFromScreen (виртуализованные)
# расходятся при масштабе экрана != 100%: клики промахиваются мимо элементов.
[void][SnW32]::SetProcessDPIAware()

function Get-SnRoot { return [System.Windows.Automation.AutomationElement]::RootElement }

function Get-SnProcessWindow([int]$ProcessId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Get-SnDescendants($Element, $ControlType = $null) {
    if ($Element -eq $null) { return @() }
    $cond = [System.Windows.Automation.Condition]::TrueCondition
    if ($ControlType -ne $null) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $ControlType)
    }
    $all = $Element.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $list = @()
    foreach ($e in $all) { $list += $e }
    return $list
}

function Format-SnElement($Element) {
    $r = $Element.Current.BoundingRectangle
    $rect = if ([double]::IsInfinity($r.X) -or [double]::IsNaN($r.X)) { "rect=none" } else { "rect={0:N0},{1:N0},{2:N0}x{3:N0}" -f $r.X, $r.Y, $r.Width, $r.Height }
    $val = ""
    try {
        $vp = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        if ($vp -ne $null) { $val = " value=`"" + $vp.Current.Value + "`"" }
    } catch { }
    return ("{0} name=`"{1}`" id=`"{2}`" {3} offscreen={4}{5}" -f $Element.Current.ControlType.ProgrammaticName, $Element.Current.Name, $Element.Current.AutomationId, $rect, $Element.Current.IsOffscreen, $val)
}

function Get-SnScreenPoint($Element) {
    $r = $Element.Current.BoundingRectangle
    if ([double]::IsInfinity($r.X) -or [double]::IsNaN($r.X)) { return $null }
    return @{ X = [int]($r.X + $r.Width / 2); Y = [int]($r.Y + $r.Height / 2); Rect = $r }
}

function Send-SnMouseClick([int]$X, [int]$Y, [int]$Count = 1, [switch]$Right) {
    [void][SnW32]::SetCursorPos($X, $Y)
    Start-Sleep -Milliseconds 120
    $down = 0x0002; $up = 0x0004
    if ($Right) { $down = 0x0008; $up = 0x0010 }
    for ($i = 0; $i -lt $Count; $i++) {
        [SnW32]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 40
        [SnW32]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
        if ($i -lt ($Count - 1)) { Start-Sleep -Milliseconds 90 }
    }
}

function Invoke-SnElementClick($Element, [int]$Count = 1, [switch]$Right) {
    $pt = Get-SnScreenPoint $Element
    if ($pt -eq $null) { throw "Элемент без координат" }
    Send-SnMouseClick $pt.X $pt.Y $Count -Right:$Right
}

function Set-SnClipboardText([string]$Text) {
    # STA-поток: используем SetDataObject с копией, чтобы буфер не опустел после выхода
    [System.Windows.Forms.Clipboard]::SetDataObject($Text, $true)
}

function Send-SnPasteText([string]$Text) {
    $old = ""
    try { $old = [System.Windows.Forms.Clipboard]::GetText() } catch { }
    Set-SnClipboardText $Text
    Start-Sleep -Milliseconds 120
    [System.Windows.Forms.SendKeys]::SendWait("^v")
    Start-Sleep -Milliseconds 150
}

function Focus-SnWindow([IntPtr]$Handle) {
    # Обход ограничения foreground-lock: короткое нажатие Alt со стороны автоматизации + SetForegroundWindow
    [SnW32]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [SnW32]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [void][SnW32]::ShowWindow($Handle, 9)
    [void][SnW32]::SetForegroundWindow($Handle)
    Start-Sleep -Milliseconds 300
    return ([SnW32]::GetForegroundWindow() -eq $Handle)
}

function Move-SnWindow([IntPtr]$Handle, [int]$X, [int]$Y) {
    # Переносит окно, не меняя размер и Z-порядок (чтобы окно целиком попадало на экран для скриншотов)
    [void][SnW32]::SetWindowPos($Handle, [IntPtr]::Zero, $X, $Y, 0, 0, 0x0001 -bor 0x0004)
    Start-Sleep -Milliseconds 150
}

function Get-SnTopWindows {
    $root = Get-SnRoot
    $wins = $null
    for ($i = 0; $i -lt 4; $i++) {
        try { $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition); break }
        catch { Start-Sleep -Milliseconds 250 }
    }
    $list = @()
    if ($wins -ne $null) { foreach ($w in $wins) { $list += $w } }
    return $list
}

function Find-SnToastWindow {
    # Windows 11 показывает balloon-тост NotifyIcon как отдельное окно верхнего уровня
    # класса SDL_app с именем notificationtoasts_<N>_desktop
    foreach ($w in (Get-SnTopWindows)) {
        try {
            if ($w.Current.Name -match 'notificationtoasts' -or $w.Current.ClassName -match 'notificationtoasts') { return $w }
        } catch { }
    }
    return $null
}

function Get-SnShiftNoteState {
    $lines = New-Object System.Collections.Generic.List[string]
    $fg = [SnW32]::GetForegroundWindow()
    $fgPid = [SnW32]::PidOf($fg)
    $fgProc = try { (Get-Process -Id $fgPid -ErrorAction Stop).ProcessName } catch { "?" }
    $lines.Add(("foreground: hwnd={0} title=`"{1}`" pid={2} process={3}" -f $fg, [SnW32]::Title($fg), $fgPid, $fgProc))
    $procs = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue)
    $lines.Add("shiftnote_processes: " + $procs.Count)
    foreach ($p in $procs) {
        $h = $p.MainWindowHandle
        $vis = if ($h -ne [IntPtr]::Zero) { [SnW32]::IsWindowVisible($h) } else { $false }
        $ico = if ($h -ne [IntPtr]::Zero) { [SnW32]::IsIconic($h) } else { $false }
        $ex = if ($h -ne [IntPtr]::Zero) { [SnW32]::ExStyle($h) } else { 0 }
        $top = (($ex -band 0x8) -ne 0)
        $rect = ""
        if ($h -ne [IntPtr]::Zero) {
            $rc = New-Object SnW32+RECT
            if ([SnW32]::GetWindowRect($h, [ref]$rc)) { $rect = (" rect={0},{1},{2},{3}" -f $rc.Left, $rc.Top, $rc.Right, $rc.Bottom) }
        }
        $lines.Add(("process: pid={0} mainWindowHandle={1} title=`"{2}`" visible={3} minimized={4} topmost={5} exstyle=0x{6}{7}" -f $p.Id, $h, [SnW32]::Title($h), $vis, $ico, $top, $ex.ToString('X'), $rect))
    }
    return ($lines -join "`n")
}

function Save-SnScreenshot([string]$Path, $Rect = $null) {
    # Full desktop screenshot when $Rect is null; otherwise a crop (Rectangle with X/Y/Width/Height in physical pixels).
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $x = 0; $y = 0; $w = $bounds.Width; $h = $bounds.Height
    if ($Rect -ne $null) {
        $x = [int]$Rect.X; $y = [int]$Rect.Y; $w = [int]$Rect.Width; $h = [int]$Rect.Height
    }
    $x = [Math]::Max(0, [Math]::Min($x, $bounds.Width - 1))
    $y = [Math]::Max(0, [Math]::Min($y, $bounds.Height - 1))
    if ($x + $w -gt $bounds.Width) { $w = $bounds.Width - $x }
    if ($y + $h -gt $bounds.Height) { $h = $bounds.Height - $y }
    $rect = New-Object System.Drawing.Rectangle($x, $y, $w, $h)
    $bmp = New-Object System.Drawing.Bitmap($rect.Width, $rect.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect.Location, [System.Drawing.Point]::Empty, $rect.Size)
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    return ("saved {0} {1}x{2} at {3},{4}" -f $Path, $rect.Width, $rect.Height, $x, $y)
}

function Save-SnScreenshotRegion([string]$Path, [int]$X, [int]$Y, [int]$W, [int]$H) {
    $r = New-Object System.Drawing.Rectangle($X, $Y, $W, $H)
    return (Save-SnScreenshot $Path $r)
}

function Get-SnCompactState {
    $fg = [SnW32]::GetForegroundWindow()
    $fgPid = [SnW32]::PidOf($fg)
    $fgProc = try { (Get-Process -Id $fgPid -ErrorAction Stop).ProcessName } catch { "?" }
    $p = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue) | Select-Object -First 1
    if (-not $p) { return ("ts={0} fg={1} shiftnote=absent" -f (Get-Date).ToString("HH:mm:ss.fff"), $fgProc) }
    $h = $p.MainWindowHandle
    if ($h -eq [IntPtr]::Zero) { return ("ts={0} fg={1} shiftnote=hidden(handle=0)" -f (Get-Date).ToString("HH:mm:ss.fff"), $fgProc) }
    $vis = [SnW32]::IsWindowVisible($h)
    $ico = [SnW32]::IsIconic($h)
    $ex = [SnW32]::ExStyle($h)
    $top = (($ex -band 0x8) -ne 0)
    return ("ts={0} fg={1} visible={2} minimized={3} topmost={4} exstyle=0x{5}" -f (Get-Date).ToString("HH:mm:ss.fff"), $fgProc, $vis, $ico, $top, $ex.ToString('X'))
}
