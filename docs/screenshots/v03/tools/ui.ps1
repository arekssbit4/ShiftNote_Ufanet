# Mini UI-driver for the ShiftNote v0.3 screenshot session (Windows PowerShell 5.1).
# Reads commands from a UTF-8 file, one per line. Real input (mouse/keyboard/clipboard) into the live app.
# Commands:
#   focus
#   click   id=<automationId> | name=<exact> | name~<regex> [| type=Button|Edit|Text|TabItem|ComboBox|ListItem] [| nth=0]
#   clickat <screenX> <screenY>
#   set     id=<automationId> <text>            (UIA ValuePattern.SetValue)
#   type    <text>                              (clipboard paste into focused element; \n = Enter)
#   key     <SendKeys sequence, e.g. ^a or {ENTER} or {BACKSPACE 5}>
#   wheel   <x> <y> <delta>                     (mouse wheel at screen point; + up, - down; one notch = 120)
#   wait    <ms>
#   list    [regex]                             (prints UIA elements matching name/id/type)
param([Parameter(Mandatory=$true)][string]$File)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
. (Join-Path $PSScriptRoot "uia-lib.ps1")

$proc = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue) | Select-Object -First 1
if (-not $proc) { Write-Output "client process not found"; exit 1 }
$handle = $proc.MainWindowHandle
$win = Get-SnProcessWindow $proc.Id
if ($win -eq $null) { Write-Output "no window"; exit 1 }

$script:typeMap = @{
    "Button" = [System.Windows.Automation.ControlType]::Button
    "Edit" = [System.Windows.Automation.ControlType]::Edit
    "Text" = [System.Windows.Automation.ControlType]::Text
    "TabItem" = [System.Windows.Automation.ControlType]::TabItem
    "ComboBox" = [System.Windows.Automation.ControlType]::ComboBox
    "ListItem" = [System.Windows.Automation.ControlType]::ListItem
    "CheckBox" = [System.Windows.Automation.ControlType]::CheckBox
    "RadioButton" = [System.Windows.Automation.ControlType]::RadioButton
    "Slider" = [System.Windows.Automation.ControlType]::Slider
    "Document" = [System.Windows.Automation.ControlType]::Document
}

function Get-AllElements($typeName) {
    $cond = [System.Windows.Automation.Condition]::TrueCondition
    if ($typeName -ne "" -and $script:typeMap.ContainsKey($typeName)) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $script:typeMap[$typeName])
    }
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $list = @(); foreach ($e in $all) { $list += $e }
    return $list
}

function Find-One([string]$spec) {
    $id = ""; $nameExact = ""; $nameRegex = ""; $type = ""; $nth = 0
    foreach ($tok in ($spec -split '\|')) {
        $t = $tok.Trim()
        if ($t -eq "") { continue }
        if ($t.StartsWith("id=")) { $id = $t.Substring(3) }
        elseif ($t.StartsWith("name~")) { $nameRegex = $t.Substring(5) }
        elseif ($t.StartsWith("name=")) { $nameExact = $t.Substring(5) }
        elseif ($t.StartsWith("type=")) { $type = $t.Substring(5) }
        elseif ($t.StartsWith("nth=")) { $nth = [int]$t.Substring(4) }
    }
    $found = @()
    foreach ($e in (Get-AllElements $type)) {
        try {
            $n = [string]$e.Current.Name
            $aid = [string]$e.Current.AutomationId
            $ok = $true
            if ($id -ne "" -and $aid -ne $id) { $ok = $false }
            if ($ok -and $nameExact -ne "" -and $n -ne $nameExact) { $ok = $false }
            if ($ok -and $nameRegex -ne "" -and ($n -notmatch $nameRegex)) { $ok = $false }
            if ($ok) { $found += $e }
        } catch { }
    }
    if ($found.Count -eq 0) { return $null }
    if ($nth -ge $found.Count) { return $null }
    return $found[$nth]
}

function Ensure-Foreground {
    if ([SnW32]::GetForegroundWindow() -ne $handle) { [void](Focus-SnWindow $handle) }
}

$lines = Get-Content -Path $File -Encoding UTF8
$i = 0
foreach ($line in $lines) {
    $i++
    # Demo credentials come from env only; command files never contain them.
    $line = $line.Replace('${SN_LOGIN}', [string]$env:SN_LOGIN).Replace('${SN_PASS}', [string]$env:SN_PASS)
    $l = $line.Trim()
    if ($l -eq "" -or $l.StartsWith("#")) { continue }
    $sp = $l.IndexOf(" ")
    $cmd = if ($sp -lt 0) { $l } else { $l.Substring(0, $sp) }
    $rest = if ($sp -lt 0) { "" } else { $l.Substring($sp + 1).Trim() }
    try {
        switch ($cmd) {
            "focus" { $f = Focus-SnWindow $handle; Write-Output ("focus ok={0}" -f $f) }
            "click" {
                $el = Find-One $rest
                if ($el -eq $null) { Write-Output ("click NOTFOUND: " + $rest); continue }
                Ensure-Foreground
                Invoke-SnElementClick $el 1
                Write-Output ("click ok: " + (Format-SnElement $el))
            }
            "clickat" {
                $p = $rest -split '\s+'
                Ensure-Foreground
                Send-SnMouseClick ([int]$p[0]) ([int]$p[1]) 1
                Write-Output ("clickat ok: " + $rest)
            }
            "set" {
                $idx = $rest.IndexOf(" ")
                $spec = $rest.Substring(0, $idx); $text = $rest.Substring($idx + 1)
                $el = Find-One $spec
                if ($el -eq $null) { Write-Output ("set NOTFOUND: " + $spec); continue }
                $vp = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $vp.SetValue($text)
                Write-Output ("set ok: " + $spec + " len=" + $text.Length)
            }
            "type" {
                Ensure-Foreground
                $text = $rest.Replace('\n', "`n")
                $parts = $text -split "`n"
                for ($k = 0; $k -lt $parts.Count; $k++) {
                    if ($parts[$k].Length -gt 0) { Send-SnPasteText $parts[$k] }
                    if ($k -lt $parts.Count - 1) { [System.Windows.Forms.SendKeys]::SendWait("{ENTER}"); Start-Sleep -Milliseconds 80 }
                }
                Write-Output ("type ok: len=" + $text.Length)
            }
            "key" {
                Ensure-Foreground
                [System.Windows.Forms.SendKeys]::SendWait($rest)
                Write-Output ("key ok: " + $rest)
            }
            "wheel" {
                $p = $rest -split '\s+'
                Ensure-Foreground
                [void][SnW32]::SetCursorPos([int]$p[0], [int]$p[1])
                Start-Sleep -Milliseconds 120
                $deltaBytes = [BitConverter]::GetBytes([int]$p[2])
                [SnW32]::mouse_event(0x0800, 0, 0, [BitConverter]::ToUInt32($deltaBytes, 0), [UIntPtr]::Zero)
                Start-Sleep -Milliseconds 150
                Write-Output ("wheel ok: " + $rest)
            }
            "wait" { Start-Sleep -Milliseconds ([int]$rest) }
            "list" {
                $n = 0
                foreach ($e in (Get-AllElements "")) {
                    $desc = Format-SnElement $e
                    if ($rest -eq "" -or $desc -match $rest) {
                        $n++
                        if ($n -le 120) { Write-Output ("  " + $desc) }
                    }
                }
                Write-Output ("list count=" + $n + " filter=" + $rest)
            }
            default { Write-Output ("unknown cmd: " + $cmd) }
        }
    } catch {
        Write-Output ("ERROR cmd[" + $i + "] " + $cmd + ": " + $_.Exception.Message)
    }
}
Write-Output "done"
