param([string]$In, [string]$Out)
$ErrorActionPreference='Stop'
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
try {
  $doc = $word.Documents.Open($In, $false, $true)
  # 17 = wdFormatPDF
  $doc.ExportAsFixedFormat($Out, 17)
  $pages = $doc.ComputeStatistics(2)  # wdStatisticPages
  Write-Output "pages=$pages"
  $doc.Close(0)
} finally {
  $word.Quit()
  [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($word)
}
