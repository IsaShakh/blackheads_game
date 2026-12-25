#requires -Version 7
param(
    [string]$Unity = 'D:/apps/Unity/6000.3.31f1/Editor/Unity.exe',
    [string]$Blender = 'D:/apps/Blender 5.2/blender.exe',
    [switch]$Reinstall,
    [switch]$Movies,
    [switch]$Player
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$game = (Resolve-Path "$PSScriptRoot/../../../../Game").Path
$env:PYTHONPATH = (Resolve-Path "$PSScriptRoot/../game/cache/lib").Path
$env:PYTHONUTF8 = '1'
New-Item -ItemType Directory -Force "$game/Logs/A416" | Out-Null

function Invoke-FaceEditor([string]$Name) {
    $log = "$game/Logs/A416-$Name.log"
    $options = "-batchmode -force-d3d11 -projectPath `"$game`" -logFile `"$log`""
    if ($Name -in 'PlayMode','EditMode') {
        $options += " -runTests -testPlatform $Name -testResults `"$game/Logs/A416-$Name.xml`""
    } else {
        $options += " -quit -executeMethod Blackheads.Face.Editor.$Name"
    }
    $process = Start-Process -FilePath $Unity -WindowStyle Hidden -ArgumentList $options -Wait -PassThru
    if ($process.ExitCode -or (Select-String -Quiet -LiteralPath $log -Pattern 'error CS\d+|Shader error in')) {
        throw "Check $log"
    }
    Write-Output "Passed $Name"
}

& $Blender -b --factory-startup -t 1 --python-exit-code 1 -P "$PSScriptRoot/repeat.py"
python -B "$PSScriptRoot/geometry.py"
if ($Reinstall) {
    & $Blender -b --factory-startup --python-exit-code 1 -P "$PSScriptRoot/fibres.py"
    Invoke-FaceEditor FaceSetup.Light
    Invoke-FaceEditor FaceSetup.Profile
    Invoke-FaceEditor FaceSetup.Install
}
Invoke-FaceEditor DenseReview.Reference416
Invoke-FaceEditor FaceReview.Measures
Invoke-FaceEditor FaceReview.Landings
python -B "$PSScriptRoot/deformation.py"
foreach ($method in 'Plates','Preview','Limits','Masks') {
    Invoke-FaceEditor "FaceReview.$method"
}
if ($Movies) {
    Invoke-FaceEditor FaceReview.Movies
    python -B "$PSScriptRoot/video.py"
} else {
    python -B "$PSScriptRoot/video.py" --check
}
python -B "$PSScriptRoot/quality.py"
Invoke-FaceEditor EditMode
Invoke-FaceEditor PlayMode
python -B "$PSScriptRoot/tests.py"
if ($Player) {
    Invoke-FaceEditor FaceSetup.BuildProbe
    & "$PSScriptRoot/probe.ps1"
    python -B "$PSScriptRoot/performance.py"
}
