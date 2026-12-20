# Дамп UIA-дерева окна ShiftNote (для отладки автоматизации). Вывод в stdout.
param(
    [int]$Max = 240,
    [string]$Out = ""
)
. (Join-Path $PSScriptRoot "uia-lib.ps1")

$procs = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue)
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("shiftnote_processes: " + $procs.Count)
foreach ($p in $procs) {
    $lines.Add("--- pid=" + $p.Id + " handle=" + $p.MainWindowHandle)
    $win = Get-SnProcessWindow $p.Id
    if ($win -eq $null) { $lines.Add("no UIA window"); continue }
    $lines.Add("window: " + (Format-SnElement $win))
    $i = 0
    foreach ($e in (Get-SnDescendants $win)) {
        $i++
        if ($i -gt $Max) { $lines.Add("... truncated at $Max"); break }
        $lines.Add(("{0,3} {1}" -f $i, (Format-SnElement $e)))
    }
}
$text = ($lines -join "`n")
if ($Out -ne "") { Set-Content -Path $Out -Value $text -Encoding UTF8 }
Write-Output $text
