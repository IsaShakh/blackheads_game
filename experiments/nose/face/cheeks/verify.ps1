#requires -Version 7.4
using namespace System.Drawing
param([switch]$Fresh)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$checks = @{
    'identity' = @(1960,1410)
    'cheeks'   = @(1960,2034)
    'folds'    = @(1960,1870)
    'raking'   = @(1960,1976)
    'motion'   = @(1960,1756)
}
foreach ($name in 'front','left45','right45','left60','right60') {
    $checks["views/$name"] = @(2304,1344)
}
foreach ($side in 'left','right') {
    foreach ($angle in '-30','+0','+30') {
        $checks["views/rake-$side$angle"] = @(1728,1008)
    }
}
if ($Fresh) {
    foreach ($frame in 0..240) {
        $checks[('cache/frames/{0:000}' -f $frame)] = @(1440,840)
    }
}
foreach ($name in $checks.Keys) {
    $bitmap = [Bitmap]::new((Join-Path $PSScriptRoot "$name.png"))
    try {
        $width,$height = $checks[$name]
        if ($bitmap.Width -ne $width -or $bitmap.Height -ne $height) { throw "Размер $name" }
        $pixels = [Collections.Generic.HashSet[int]]::new()
        foreach ($i in 1..15) {
            foreach ($j in 1..15) {
                [void]$pixels.Add($bitmap.GetPixel($i*$width/16,$j*$height/16).ToArgb())
            }
        }
        if ($pixels.Count -lt 16) { throw "Пустой кадр $name" }
    } finally { $bitmap.Dispose() }
}
$doc = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Raw -Encoding utf8
$links = [regex]::Matches($doc,'\]\((?!https?://)([^)#]+)')
foreach ($link in $links) {
    $path = $link.Groups[1].Value
    if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot $path))) { throw "Ссылка $path" }
}
"PASS $($checks.Count) PNG, $($links.Count) local links"
