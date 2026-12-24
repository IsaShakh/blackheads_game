#requires -Version 7.4
param(
    [ValidateSet('build','before','stills','layers','check','motion','review','all')]
    [string] $Stage = 'all',
    [string] $Blender = 'D:/apps/Blender 5.2/blender.exe'
)
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$Head = Join-Path $Root '../head'
$Portrait = Join-Path $Head 'portrait.blend'
$Skin = Join-Path $Root 'skin.blend'
$Cache = Join-Path $Root 'cache'
$null = New-Item -Path $Cache -ItemType Directory -Force

function Invoke-SkinBlender($Scene, $Script, [string[]]$Options) {
    & $Blender -b --factory-startup --python-exit-code 1 $Scene -P $Script '--' @Options
    if ($LASTEXITCODE) { throw "Blender $Script ($LASTEXITCODE)" }
}

function Invoke-SkinPython($Script, [string[]]$Options) {
    & python -B "$Root/$Script" @Options
    if ($LASTEXITCODE) { throw "Python $Script ($LASTEXITCODE)" }
}

if ($Stage -in 'all','build') {
    Invoke-SkinBlender $Portrait "$Root/build.py" @('save')
}
if ($Stage -in 'all','before') {
    foreach ($Series in 'macro','neutral','a23') {
        Invoke-SkinBlender $Portrait "$Root/render.py" @($Series)
    }
    foreach ($Light in 'rakeL','rakeR') {
        Invoke-SkinBlender $Portrait "$Root/render.py" @($Light,'pathL','pathR')
    }
    # Two more controls, front and left90, already exist at 2160 × 2700.
    Invoke-SkinBlender $Portrait "$Root/render.py" @('portraits','right45','left45','right90','aligned')
}
if ($Stage -in 'all','stills') {
    foreach ($Series in 'macro','neutral','portraits') {
        Invoke-SkinBlender $Skin "$Root/render.py" @($Series)
    }
    foreach ($Light in 'rakeL','rakeR') {
        Invoke-SkinBlender $Skin "$Root/render.py" @($Light,'pathL','pathR')
    }
}
if ($Stage -in 'all','layers') {
    Invoke-SkinBlender $Skin "$Root/passes.py" @()
}
if ($Stage -in 'all','check') {
    Invoke-SkinBlender $Portrait "$Root/build.py" @('repeat')
    Invoke-SkinBlender $Skin "$Root/verify.py" @()
    Invoke-SkinBlender $Skin "$Head/check.py" @('--portrait','--compare',$Portrait,'--baseline',"$Head/head.blend")
    Invoke-SkinBlender $Skin "$Root/controls.py" @()
}
$Previous = $env:PYTHONPATH
try {
    $env:PYTHONPATH = "$Cache/lib"
    if ($Stage -in 'all','motion') {
        Invoke-SkinBlender $Skin "$Root/motion.py" @('turn','zoom','left','right')
        Invoke-SkinPython 'encode.py' @('--encode')
    }
    if ($Stage -in 'all','review') {
        if ($Stage -eq 'review') { Invoke-SkinPython 'encode.py' @() }
        Invoke-SkinPython 'measure.py' @()
        Invoke-SkinPython 'sheets.py' @()
        Invoke-SkinPython 'inventory.py' @()
    }
} finally {
    $env:PYTHONPATH = $Previous
}
