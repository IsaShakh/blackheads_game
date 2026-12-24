#requires -Version 7.0
param(
    [ValidateSet('Export','Build','Evidence','Unity','All')] [string] $Part = 'Export',
    [string] $Blender = 'D:/apps/Blender 5.2/blender.exe',
    [string] $Unity = 'D:/apps/Unity/6000.3.31f1/Editor/Unity.exe'
)
$ErrorActionPreference = 'Stop'
$previousPythonPath = $env:PYTHONPATH
$previousUtf8 = $env:PYTHONUTF8

function Invoke-FacePython([string] $ScriptName, [string[]] $Options = @()) {
    python -B "$ScriptName.py" @Options
    if ($LASTEXITCODE -ne 0) { throw "$ScriptName.py $LASTEXITCODE" }
}

function Invoke-FaceBlender([string] $ScriptName, [string[]] $Options = @()) {
    $settings = @('-b','--factory-startup','--python-exit-code','1')
    if ($ScriptName -in 'mesh','export','rebuild') { $settings += @('-t','1') }
    & $Blender @settings -P "$PSScriptRoot/$ScriptName.py" -- @Options
    if ($LASTEXITCODE -ne 0) { throw "Blender $ScriptName $LASTEXITCODE" }
}

function Invoke-FaceUnity([string] $Tag, [string[]] $Options) {
    $project = (Resolve-Path '../../../../Game').Path
    $log = "$project/Logs/$Tag.log"
    $settings = @('-batchmode','-nographics','-projectPath', ('"' + $project + '"'),
        '-logFile',('"' + $log + '"')) + $Options
    $process = Start-Process -FilePath $Unity -WindowStyle Hidden -ArgumentList $settings -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Unity $Tag, see $log" }
}

Push-Location $PSScriptRoot
try {
    $env:PYTHONUTF8 = '1'
    $env:PYTHONPATH = "$PSScriptRoot/cache/lib"
    if ($Part -in 'Build','All') {
        Invoke-FaceBlender source
        foreach ($scriptName in 'topology','refine','unwrap','pack') { Invoke-FacePython $scriptName }
        foreach ($scriptName in 'topology','refine','unwrap','pack') { Invoke-FacePython $scriptName repeat }
        Invoke-FaceBlender mesh
        Invoke-FacePython measure
        Invoke-FacePython projection
        Invoke-FaceBlender bake
        Invoke-FaceBlender bake repeat
        Invoke-FacePython layout
        Copy-Item export/Anchors.json cache/primary.json
        Copy-Item export/Eligibility.bytes cache/primary.bytes
        Invoke-FacePython layout
        foreach ($pair in @(@('Anchors','json'),@('Eligibility','bytes'))) {
            if ((Get-FileHash "export/$($pair[0]).$($pair[1])").Hash -ne
                (Get-FileHash "cache/primary.$($pair[1])").Hash) { throw "Repeat $pair" }
        }
        Invoke-FacePython textures
        Invoke-FaceBlender studio build
    }
    if ($Part -in 'Build','All','Export','Unity') { Invoke-FaceBlender export }
    if ($Part -in 'Build','All') { Invoke-FaceBlender rebuild }
    if ($Part -in 'Evidence','All') {
        Invoke-FacePython variants
        Invoke-FacePython contact
        Invoke-FacePython seating
        Invoke-FacePython diagnostics
        Invoke-FacePython seams
        Invoke-FaceBlender studio macro
        Invoke-FaceBlender capture @('portraits','neutral','rakeL','rakeR','coarse','turn','zoom','left','right')
        Invoke-FaceBlender roundtrip
        Invoke-FaceBlender edges
        Invoke-FacePython quality
        Invoke-FacePython relief_check
        Invoke-FacePython compare
        Invoke-FacePython movies
    }
    if ($Part -in 'Unity','All') {
        Invoke-FacePython stage '--copy'
        Invoke-FaceUnity A415 @('-quit','-executeMethod','Blackheads.Face.Editor.Variant02Check.Run')
        foreach ($mode in 'EditMode','PlayMode') {
            $filter = if ($mode -eq 'EditMode') {
                'Blackheads.Tests.FaceScaleTests;Blackheads.Tests.NoseLayoutTests'
            } else { 'Blackheads.Tests.CharacterProfileTests' }
            $logs = (Resolve-Path '../../../../Game/Logs').Path
            Invoke-FaceUnity "A415-$mode" @('-runTests','-testPlatform',$mode,'-testFilter',$filter,
                '-testResults',('"' + "$logs/A415-$mode.xml" + '"'))
        }
        Invoke-FacePython budget
        Invoke-FacePython verify
    }
}
finally {
    Pop-Location
    $env:PYTHONPATH = $previousPythonPath
    $env:PYTHONUTF8 = $previousUtf8
}
