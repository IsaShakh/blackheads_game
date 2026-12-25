#requires -Version 7
param(
    [string]$Unity = 'D:/apps/Unity/6000.3.31f1/Editor/Unity.exe',
    [string]$FFmpeg,
    [switch]$Player
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path "$PSScriptRoot/../../../../Game").Path
$work = "$game/Logs/A42"
New-Item -ItemType Directory -Force $work | Out-Null

function Invoke-BladeCheck([string]$Name) {
    $log = "$game/Logs/A42-$Name.log"
    $xml = "$game/Logs/A42-$Name.xml"
    $options = "-batchmode -force-d3d11 -buildTarget Win64 -projectPath `"$game`" -logFile `"$log`""
    if ($Name -eq 'Build') {
        $options += ' -quit -executeMethod Blackheads.Face.SpatulaProbe.Build'
    } else {
        $mode = if ($Name -eq 'EditMode') { 'EditMode' } else { 'PlayMode' }
        $options += " -runTests -testPlatform $mode -testResults `"$xml`""
        if ($Name -eq 'Replay') {
            $options += ' -testFilter Blackheads.Tests.SpatulaViewTests.MovingAndStationaryEdgeOnBothCheeks -captureBlade'
        }
    }
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -ArgumentList $options -Wait -PassThru
    if ($proc.ExitCode -or (Select-String -Quiet -Path $log -Pattern 'error CS\d+|Shader error in')) { throw "Check $log" }
    if ($Name -eq 'Build') { return }
    $result = ([xml](Get-Content -Raw -Encoding utf8 $xml)).'test-run'
    if ($result.result -ne 'Passed' -or [int]$result.passed -lt 1) { throw "Check $xml" }
    Write-Output "$Name $($result.passed) passed"
}

Invoke-BladeCheck EditMode
Invoke-BladeCheck PlayMode
Invoke-BladeCheck Replay
if ($Player) {
    Invoke-BladeCheck Build
    $folder = "$work/player"
    New-Item -ItemType Directory -Force $folder | Out-Null
    $argsList = "-bladeProbe -screen-fullscreen 0 -screen-width 720 -screen-height 1280 -force-d3d11 -logFile `"$folder/Face.log`""
    $proc = Start-Process -FilePath "$game/Builds/A42/Face.exe" -WindowStyle Hidden -WorkingDirectory $folder -ArgumentList $argsList -Wait -PassThru
    if ($proc.ExitCode -or !(Select-String -Quiet -Path "$folder/Face.log" -Pattern 'onBlade=4 score=4')) {
        throw "Check $folder/Face.log"
    }
}
& "$PSScriptRoot/encode.ps1" -FFmpeg $FFmpeg -Player:$Player
