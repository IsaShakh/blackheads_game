#requires -Version 7.0
# Collect only the historical inputs needed by the review sheets. Leave
# existing files alone. Run in a checkout with the full task history.
param([string]$Blender = 'D:\apps\Blender 5.2\blender.exe')
$ErrorActionPreference = 'Stop'
$h = 'experiments/nose/face/head'
$repo = (Resolve-Path "$PSScriptRoot/../../../..").Path

function Invoke-ArchivedBlender {
    & $Blender -b --factory-startup --python-exit-code 1 @args
    if ($LASTEXITCODE) { throw "Blender завершился с кодом $LASTEXITCODE" }
}

function Test-ArchivedPortrait($revision, $file) {
    $oid = git show "$revision`:$h/portrait.blend" | Select-String '^oid sha256:([a-f0-9]+)$'
    $hash = (Get-FileHash -LiteralPath $file).Hash
    if (!$oid -or $hash -ne $oid.Matches[0].Groups[1].Value) {
        throw "Проверьте фильтр Git LFS и GIT_LFS_SKIP_SMUDGE. Не совпал SHA-256 файла $file"
    }
}

function Get-ArchiveInputs($revision, $frames, $scenes = @()) {
    $base = "$h/preview/$($revision.Substring(0,7))"
    $files = @($frames | ForEach-Object { "views/$_.png" }) + $scenes
    $missing = @($files | Where-Object { !(Test-Path -LiteralPath "$base/$_") })
    if ($missing.Count) {
        New-Item -ItemType Directory -Force -Path "$base/views/portrait" | Out-Null
        $paths = $missing | ForEach-Object { "$h/$_" }
        if ($missing -contains 'portrait.blend') {
            git lfs fetch origin $revision --include="$h/portrait.blend"
            if ($LASTEXITCODE) { throw "Git LFS $revision" }
        }
        git archive --format=zip --output="$base/inputs.zip" $revision -- $paths
        if ($LASTEXITCODE) { throw "Нет исходников $revision" }
        Expand-Archive -LiteralPath "$base/inputs.zip" -DestinationPath "$base/source" -Force
        if ($missing -contains 'portrait.blend') {
            Test-ArchivedPortrait $revision "$base/source/$h/portrait.blend"
        }
        foreach ($file in $missing) {
            Copy-Item -LiteralPath "$base/source/$h/$file" -Destination "$base/$file"
        }
    }
    if ($scenes -contains 'portrait.blend') {
        Test-ArchivedPortrait $revision "$base/portrait.blend"
    }
}

Push-Location -LiteralPath $repo
try {
    Get-ArchiveInputs '77a6c5691bccc6b6af5fefe7755923c09de6629e' `
        @('portrait/front','portrait/aligned','portrait/left90') @('head.blend','portrait.blend')
    Get-ArchiveInputs 'df2d337a74e15932bbe863d3f0269d790d24ee88' `
        @('front','aligned','left60','portrait/front','portrait/aligned') @('head.blend')
    Get-ArchiveInputs 'd448df464ed01672703bb7a326b7e22c25af9445' `
        @('portrait/portrait31','portrait/front','portrait/left90','eyes','aligned','left60')
    Get-ArchiveInputs '998aef6c189f9434cde25e4be490edc318c346a2' `
        @('front','eyes','portrait/front','portrait/aligned','portrait/left90')
    Get-ArchiveInputs '2bde1f043b6aef7ae3be2dae91e0bda1709a4241' @('portrait/front','portrait/aligned')
    Get-ArchiveInputs 'ec5cd6585cd526b9dd25b2e8b366745c0a2400c0' @('left90','portrait/left90')

    # This first portrait predates the checked-in LFS scene.
    $old = 'd5a7b498b27e2078b3ae5223642f60ef59e79792'
    $previous = "$h/preview/d5a7b49"
    if (!(Test-Path -LiteralPath "$previous/portrait.blend")) {
        $source = "$previous/source"
        New-Item -ItemType Directory -Force -Path $source,"$previous/views" | Out-Null
        git archive --format=zip --output="$previous/source.zip" $old -- experiments/nose/sculpt.py "$h/*.py" "$h/head.blend" "$h/views/front.png" "$h/views/match.png" "$h/views/left90.png"
        if ($LASTEXITCODE) { throw 'Не удалось прочитать предыдущую версию' }
        Expand-Archive -LiteralPath "$previous/source.zip" -DestinationPath $source -Force
        Copy-Item "$source/$h/head.blend" -Destination $previous
        Copy-Item "$source/$h/views/*.png" -Destination "$previous/views"
        Invoke-ArchivedBlender "$previous/head.blend" -P "$source/$h/render.py" '--' --portrait --save-portrait --preview --size 200 --samples 1 front
        Copy-Item "$source/$h/portrait.blend" -Destination $previous
    }
    'PASS historical inputs'
} finally { Pop-Location }
