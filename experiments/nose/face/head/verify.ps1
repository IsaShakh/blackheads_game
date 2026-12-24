#requires -Version 7.0
# Validate review images and the local links used in README.md.
using namespace System.Drawing
param([switch]$Fresh)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$views = Join-Path $PSScriptRoot 'views'
$gray = @(Get-ChildItem -LiteralPath $views -File -Filter '*.png')
$color = @(Get-ChildItem -LiteralPath (Join-Path $views 'portrait') -File -Filter '*.png')
$prints = @(Get-ChildItem -LiteralPath (Join-Path $views 'portrait/large') -File -Filter '*.png')
if (($prints.BaseName | Sort-Object) -join ',' -ne 'front,left90,portrait31') { throw 'Проверьте крупные портреты' }
$plates = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.png')
if ($gray.Count -ne 28 -or $color.Count -ne 20 -or $plates.Count -ne 34) {
    throw "Неполный набор. Скульптура $($gray.Count), портрет $($color.Count), листы $($plates.Count)"
}

$headTime = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'head.blend')).LastWriteTimeUtc
$portraitTime = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'portrait.blend')).LastWriteTimeUtc
$lastFrame = ($gray + $color + $prints | Sort-Object LastWriteTimeUtc | Select-Object -Last 1).LastWriteTimeUtc
$large = 'match','lips','near_profile','right45','front','aligned','left90','side85','portrait31','eyes'
foreach ($file in ($gray + $color + $prints + $plates)) {
    $bmp = [Image]::FromFile($file.FullName)
    $name = $file.BaseName
    try {
        if ($file.DirectoryName -eq $PSScriptRoot) {
            if ($bmp.Width -ne 1450 -or $bmp.Height -lt 650) { throw "Размер листа $name" }
            $sourceTime = $lastFrame
        } else {
            $print = $file.Directory.Name -eq 'large'
            $portrait = $print -or $file.Directory.Name -eq 'portrait'
            $sourceTime = if ($portrait) { $portraitTime } else { $headTime }
            $size = if ($print) { 2700 } elseif ($portrait -and $large -contains $name) { 1800 } else { 1500 }
            $w = $size * .8
            $h = $size
            if ($name -eq 'eyes') { $w = $size; $h = $size/2 }
            if ($name -match '^(nose|source-nose|ear|behind|tie|cheeks|lips|below|overhead)') { $w = $size }
            if ($name.StartsWith('silhouette-')) { $w = 840; $h = 1050 }
            if ($bmp.Width -ne $w -or $bmp.Height -ne $h) { throw "$name $($bmp.Width) × $($bmp.Height)" }
        }
        if ($Fresh -and $file.LastWriteTimeUtc -lt $sourceTime) { throw "Устаревший кадр $file" }
        $pix = [Collections.Generic.HashSet[int]]::new()
        for ($i=1; $i -lt 15; $i++) {
            for ($j=1; $j -lt 15; $j++) {
                [void]$pix.Add($bmp.GetPixel($i*$bmp.Width/16,$j*$bmp.Height/16).ToArgb())
            }
        }
        if ($pix.Count -lt 2) { throw "Пустой кадр $file" }
    } finally { $bmp.Dispose() }
}

$readme = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Raw -Encoding utf8
$links = [regex]::Matches($readme,'\]\((?!https?://)([^)#]+)')
foreach ($m in $links) {
    $target = $m.Groups[1].Value
    if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot $target))) { throw "Ссылка $target" }
}
"PASS $($gray.Count) neutral, $($color.Count) portrait, $($prints.Count) large, $($plates.Count) sheets, $($links.Count) local links"
