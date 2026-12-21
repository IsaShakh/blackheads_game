param([switch]$Long)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../../../Game").Path
$work = "$root/Logs/A23/player"
New-Item -ItemType Directory -Force $work | Out-Null
foreach ($variant in 'controls','combined','instances') {
    $log = "$work/$variant.log"
    $arguments = "-denseBench -$variant -screen-fullscreen 0 -screen-width 720 -screen-height 960 -force-d3d11 -logFile `"$log`""
    if ($Long -and $variant -eq 'instances') { $arguments += ' -endurance' }
    $player = Start-Process -FilePath "$root/Builds/A23/Nose.exe" -WorkingDirectory $work -WindowStyle Hidden -ArgumentList $arguments -PassThru
    if (!$player.WaitForExit(300000) -or $player.ExitCode) { throw "Check $log" }
    Select-String -LiteralPath $log -Pattern 'A23 |Exception:|Shader error' | ForEach-Object Line
    if (!(Test-Path "$work/$variant-wipe1.csv")) { throw "Probe did not finish" }
}
