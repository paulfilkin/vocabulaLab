# Makes vocabulaLab Help.pdf from vocabulaLab Help.md: Pandoc turns the Markdown into one HTML file with the
# stylesheet and pictures inside it, and Edge prints that to PDF.  Needs Pandoc (pandoc.org) and Microsoft Edge.
# Run it from anywhere: .\Docs\Help\build-pdf.ps1
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$pandoc = (Get-Command pandoc -ErrorAction SilentlyContinue)?.Source ?? "$env:LOCALAPPDATA\Pandoc\pandoc.exe"
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not (Test-Path $pandoc)) { throw 'Pandoc is not installed: get it from pandoc.org.' }
if (-not $edge) { throw 'Microsoft Edge is not installed.' }

$html = Join-Path ([IO.Path]::GetTempPath()) 'vocabulaLab Help.html'
$pdf = Join-Path $here 'vocabulaLab Help.pdf'
Push-Location $here
try {
    # The Markdown's own heading is left out: the title block carries the title, and the contents start at section 1.
    $markdown = (Get-Content 'vocabulaLab Help.md' -Encoding utf8 | Select-Object -Skip 1) -join "`n"
    $markdown | & $pandoc --from markdown -o $html --standalone --embed-resources --resource-path=$here --toc --toc-depth=2 `
        --css help.css --metadata title='vocabulaLab help' `
        --metadata subtitle='Checking documents and translations against a vocabula termbase' `
        --metadata date="© multifarious $((Get-Date).Year)" --metadata lang=en-GB
    if ($LASTEXITCODE -ne 0) { throw 'Pandoc failed.' }
}
finally { Pop-Location }

$edgeData = Join-Path ([IO.Path]::GetTempPath()) 'vocabulaLab-pdf-edge'
& $edge --headless --disable-gpu --no-pdf-header-footer --user-data-dir="$edgeData" --print-to-pdf="$pdf" ([Uri]$html).AbsoluteUri | Out-Null
Start-Sleep -Seconds 1
if (-not (Test-Path $pdf)) { throw 'Edge did not write the PDF.' }
Remove-Item $html
Write-Host "Wrote $pdf"
