<#
.SYNOPSIS
  Renders every hymn deck through LibreOffice into .pptx - the independent oracle that
  verify_decks.py compares the app against.

.DESCRIPTION
  LibreOffice's PowerPoint import shares no code with SDAHymns' readers, so where the two
  agree on a slide's words, the app is reading the deck correctly; where they disagree,
  one of them is wrong and the report shows which words. Output is cached: a deck is only
  converted again when it is newer than its .pptx.

.EXAMPLE
  ./convert-oracle.ps1 -Resurse "D:\Coding\SDAHymns\Imnuri Azs\Resurse" -Out D:\tmp\sdahymns-oracle
#>
param(
    [Parameter(Mandatory)] [string] $Resurse,
    [Parameter(Mandatory)] [string] $Out,
    [string] $Soffice = "C:\Program Files\LibreOffice\program\soffice.com",
    [int] $BatchSize = 40
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Soffice)) { throw "LibreOffice not found at $Soffice" }

# A private profile, so a LibreOffice window he has open cannot block the conversion.
$profileDir = Join-Path $Out '.lo-profile'
$profileUri = 'file:///' + ($profileDir -replace '\\', '/')

foreach ($category in Get-ChildItem -LiteralPath $Resurse -Directory | Sort-Object Name) {
    $target = Join-Path $Out $category.Name
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    $decks = Get-ChildItem -LiteralPath (Join-Path $category.FullName 'ppt') -File |
        Where-Object { $_.Extension -match '^\.(ppt|pps|pptx)$' } |
        Where-Object {
            $done = Join-Path $target ($_.BaseName + '.pptx')
            -not (Test-Path -LiteralPath $done) -or (Get-Item -LiteralPath $done).LastWriteTime -lt $_.LastWriteTime
        }
    "{0,-22} {1,4} to convert" -f $category.Name, @($decks).Count
    for ($i = 0; $i -lt @($decks).Count; $i += $BatchSize) {
        # @(...) keeps a one-deck batch an array; a bare string splats differently and the
        # last deck of crestine (921 = 23 x 40 + 1) was silently never converted.
        $batch = @(@($decks)[$i..([Math]::Min($i + $BatchSize, @($decks).Count) - 1)] | ForEach-Object { $_.FullName })
        & $Soffice "-env:UserInstallation=$profileUri" --headless --norestore --convert-to pptx --outdir $target @batch | Out-Null
    }

    # Anything a batch did not produce gets one more try on its own, then is reported.
    foreach ($deck in @($decks)) {
        $done = Join-Path $target ($deck.BaseName + '.pptx')
        if (-not (Test-Path -LiteralPath $done)) {
            & $Soffice "-env:UserInstallation=$profileUri" --headless --norestore --convert-to pptx --outdir $target $deck.FullName | Out-Null
            if (-not (Test-Path -LiteralPath $done)) { "NOT CONVERTED: " + $deck.FullName }
        }
    }
}
"converted: " + (Get-ChildItem -LiteralPath $Out -Recurse -Filter *.pptx).Count
