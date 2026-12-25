#requires -Version 7
param([string]$FFmpeg,[switch]$Player)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$work = (Resolve-Path "$PSScriptRoot/../../../../Game/Logs/A42").Path
if (!$FFmpeg) {
    $FFmpeg = (Get-ChildItem "$PSScriptRoot/../game/cache/lib/imageio_ffmpeg/binaries/ffmpeg*.exe" |
        Select-Object -First 1).FullName
}
$inputOptions = @('-loglevel','error','-y','-f','rawvideo','-pixel_format','rgb24','-video_size','900x1200')
foreach ($side in 'left','right') {
    $movie = "$work/$side.rgb"
    if ((Get-Item $movie).Length -ne 103*900*1200*3) { throw "Incomplete replay $side" }
    & $FFmpeg @inputOptions -framerate 30 -i $movie -vf vflip -an -c:v libx264 -preset fast -crf 14 -pix_fmt yuv420p -movflags +faststart "$PSScriptRoot/$side.mp4"
    & $FFmpeg -loglevel error -xerror -i "$PSScriptRoot/$side.mp4" -f null -
    foreach ($view in 'fold','loaded','hold','fold-side','loaded-side','hold-side') {
        $filter = if ($view.EndsWith('-side')) { 'vflip,crop=900:432' } else { 'vflip' }
        $key = "$side-$view"
        & $FFmpeg @inputOptions -i "$work/$key.rgb" -vf $filter -frames:v 1 -q:v 1 -pix_fmt yuvj444p "$PSScriptRoot/$key.jpg"
    }
    if ($Player) {
        $sign = if ($side -eq 'left') { 1 } else { -1 }
        $record = Select-String -Path "$work/player/Face.log" -Pattern 'A42 (\d+x\d+) side=' | Select-Object -First 1
        $size = $record.Matches[0].Groups[1].Value
        foreach ($step in -1,15,30) {
            $stage = switch ($step) { -1 { 'before' } 15 { 'middle' } 30 { 'after' } }
            & $FFmpeg -loglevel error -y -f rawvideo -pixel_format rgb24 -video_size $size -i "$work/player/blade-$sign-$step.rgb" -vf vflip -frames:v 1 -q:v 1 -pix_fmt yuvj444p "$PSScriptRoot/$side-player-$stage.jpg"
        }
    }
}
