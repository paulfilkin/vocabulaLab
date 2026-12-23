# Makes the PDFs that go in the release zip: vocabulaLab Help.pdf from vocabulaLab Help.md, Testing terminology with
# an LLM.pdf from its Markdown, and Installing vocabulaLab.pdf from Docs\Installing vocabulaLab.md, each beside its
# Markdown.  Pandoc turns the Markdown into one
# HTML file with the stylesheet and pictures inside it, and Edge prints that to PDF.  Needs Pandoc (pandoc.org) and
# Microsoft Edge.  Run it from anywhere: .\Docs\Help\build-pdf.ps1
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$pandoc = (Get-Command pandoc -ErrorAction SilentlyContinue)?.Source ?? "$env:LOCALAPPDATA\Pandoc\pandoc.exe"
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not (Test-Path $pandoc)) { throw 'Pandoc is not installed: get it from pandoc.org.' }
if (-not $edge) { throw 'Microsoft Edge is not installed.' }

function Write-Pdf([string]$Markdown, [string]$Title, [string]$Subtitle)
{
    $name = [IO.Path]::GetFileNameWithoutExtension($Markdown)
    $html = Join-Path ([IO.Path]::GetTempPath()) "$name.html"
    $pdf = [IO.Path]::ChangeExtension($Markdown, '.pdf')
    Push-Location $here
    try {
        # The Markdown's own heading is left out: the title block carries the title, and the contents start at section
        # 1.  Raw TeX is off, so a path such as C:\Work\Manual.docx isn't read as a TeX command and dropped.
        $text = (Get-Content $Markdown -Encoding utf8 | Select-Object -Skip 1) -join "`n"
        $text | & $pandoc --from markdown-raw_tex -o $html --standalone --embed-resources --resource-path=$here `
            --toc --toc-depth=2 --css help.css --metadata title=$Title --metadata subtitle=$Subtitle `
            --metadata date="© multifarious $((Get-Date).Year)" --metadata lang=en-GB
        if ($LASTEXITCODE -ne 0) { throw "Pandoc failed on $Markdown." }
    }
    finally { Pop-Location }

    $edgeData = Join-Path ([IO.Path]::GetTempPath()) 'vocabulaLab-pdf-edge'
    if (Test-Path $pdf) { Remove-Item $pdf }
    & $edge --headless --disable-gpu --no-pdf-header-footer --user-data-dir="$edgeData" --print-to-pdf="$pdf" ([Uri]$html).AbsoluteUri | Out-Null
    # msedge.exe can hand the printing to another process and return before the PDF is written: wait until the file
    # is there and Edge has closed it (it opens for exclusive access), for up to a minute.
    $deadline = (Get-Date).AddSeconds(60)
    while ($true) {
        if (Test-Path $pdf) {
            try { [IO.File]::Open($pdf, 'Open', 'Read', 'None').Dispose(); break } catch [IO.IOException] { }
        }
        if ((Get-Date) -gt $deadline) { throw "Edge did not write $pdf within 60 seconds." }
        Start-Sleep -Milliseconds 250
    }
    Remove-Item $html
    Write-Host "Wrote $pdf"
}

Write-Pdf (Join-Path $here 'vocabulaLab Help.md') 'vocabulaLab help' 'Checking documents and translations against a vocabula termbase'
Write-Pdf (Join-Path $here 'Testing terminology with an LLM.md') 'Testing terminology with an LLM' 'An experiment with vocabula and vocabulaLab, step by step'
Write-Pdf (Join-Path (Split-Path $here) 'Installing vocabulaLab.md') 'Installing vocabulaLab' 'Setting up the Lab in vocabula from a release'
