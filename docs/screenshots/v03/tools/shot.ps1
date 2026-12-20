# Снимок живого окна ShiftNote.Client: обрезка по прямоугольнику окна (CopyFromScreen).
# Опционально -CropX/-CropY/-CropW/-CropH — область внутри окна (пиксели относительно левого верхнего угла окна).
param(
    [Parameter(Mandatory=$true)][string]$Name,
    [int]$CropX = 0, [int]$CropY = 0, [int]$CropW = 0, [int]$CropH = 0,
    [int]$SettleMs = 350
)
. (Join-Path $PSScriptRoot "uia-lib.ps1")

$outDir = Split-Path -Parent $PSScriptRoot
$outPath = Join-Path $outDir ($Name + ".png")

$proc = @(Get-Process -Name "ShiftNote.Client" -ErrorAction SilentlyContinue) | Select-Object -First 1
if (-not $proc) { Write-Output "client process not found"; exit 1 }
$h = $proc.MainWindowHandle
if ($h -eq [IntPtr]::Zero -or -not [SnW32]::IsWindowVisible($h)) { Write-Output "main window not visible"; exit 1 }

[void](Focus-SnWindow $h)
Start-Sleep -Milliseconds $SettleMs

$rc = New-Object SnW32+RECT
if (-not [SnW32]::GetWindowRect($h, [ref]$rc)) { Write-Output "GetWindowRect failed"; exit 1 }
$winW = $rc.Right - $rc.Left
$winH = $rc.Bottom - $rc.Top

$x = $rc.Left; $y = $rc.Top; $w = $winW; $hgt = $winH
if ($CropW -gt 0 -and $CropH -gt 0) {
    $x = $rc.Left + $CropX; $y = $rc.Top + $CropY; $w = $CropW; $hgt = $CropH
}
$res = Save-SnScreenshotRegion $outPath $x $y $w $hgt
Write-Output ("{0} | window={1}x{2} at {3},{4}" -f $res, $winW, $winH, $rc.Left, $rc.Top)
