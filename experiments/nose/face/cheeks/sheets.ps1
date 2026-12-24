#requires -Version 7.0
using namespace System.Drawing
param([ValidateSet('identity','stills','motion','all')] [string] $Set = 'all')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$paper = [ColorTranslator]::FromHtml('#F7F6F2')
$ink = [SolidBrush]::new([ColorTranslator]::FromHtml('#1B2729'))
$rust = [SolidBrush]::new([ColorTranslator]::FromHtml('#AC4325'))
$caption = [Font]::new('Segoe UI',24,[FontStyle]::Regular,[GraphicsUnit]::Pixel)
$label = [Font]::new('Segoe UI',25,[FontStyle]::Bold,[GraphicsUnit]::Pixel)
$heading = [Font]::new('Segoe UI',45,[FontStyle]::Bold,[GraphicsUnit]::Pixel)

function New-CheekSheet($title,$height,$index) {
    $script:sheet = [Bitmap]::new(1960,$height)
    $script:canvas = [Graphics]::FromImage($sheet)
    $canvas.Clear($paper)
    $canvas.InterpolationMode = [Drawing2D.InterpolationMode]::HighQualityBicubic
    $canvas.TextRenderingHint = [Text.TextRenderingHint]::AntiAliasGridFit
    $canvas.DrawString('BLACKHEADS     /     А4.1.3     /     ОБРАЗ 02',$label,$rust,44,28)
    $number = "94bc456     /     0$index     —     05"
    $canvas.DrawString($number,$label,$rust,(1916-$canvas.MeasureString($number,$label).Width),28)
    $canvas.DrawString($title,$heading,$ink,42,66)
}

function Write-CheekSheet($name,$note) {
    $canvas.DrawString($note,$caption,$ink,44,($sheet.Height-64))
    $sheet.Save((Join-Path $PSScriptRoot "$name.png"),[Imaging.ImageFormat]::Png)
    $canvas.Dispose()
    $sheet.Dispose()
}

# Dimensions of the source window always use one scale for both axes.
function Add-Frame($path,$x,$y,$w,$h,$cx,$cy,$step) {
    $image = [Image]::FromFile((Join-Path $PSScriptRoot "$path.png"))
    try {
        $sx = $cx-$w*$step/2
        $sy = $cy-$h*$step/2
        if ($sx -lt 0 -or $sy -lt 0 -or $sx+$w*$step -gt $image.Width -or $sy+$h*$step -gt $image.Height) {
            throw "Crop outside $path"
        }
        $dest = [Rectangle]::new($x,$y,$w,$h)
        $canvas.DrawImage($image,$dest,[single]$sx,[single]$sy,[single]($w*$step),
                          [single]($h*$step),[GraphicsUnit]::Pixel)
    } finally { $image.Dispose() }
}

function Add-PairLabels($y,$first,$second) {
    $canvas.DrawString($first,$label,$ink,44,$y)
    $canvas.DrawString($second,$label,$ink,984,$y)
}

if ($Set -in 'all','identity') {
    # Anchors from head/sheets.ps1. X, eye line, chin and calibration height.
    $views = @(
        @('front','front',@(558,590,1168,1448),@(374.1,383.8,747.1,940),@(373.9,409.9,821.6,940)),
        @('three-quarter','aligned',@(585,590,1165,1448),@(399.6,384.6,744.5,940),@(378.3,410.8,818.7,940)),
        @('profile','left90',@(526,567,1121,1448),@(378.9,387.3,726.5,940),@(379.04,413.91,798.32,940))
    )
    New-CheekSheet 'Щёки в оригинале, на скульптуре и в портрете' 1410 1
    for ($i=0; $i -lt 3; $i++) {
        $x = 48+626*$i
        $canvas.DrawString(@('Образ А4.1.1','Серая форма','Портрет Cycles')[$i],$label,$ink,($x-4),139)
        for ($j=0; $j -lt 3; $j++) {
            $view = $views[$j]
            $path = @("../concept/$($view[0])","../head/views/$($view[1])","../head/views/portrait/$($view[1])")[$i]
            $cx,$eye,$chin,$height = $view[$i+2]
            $factor = @(1448,1500,1800)[$i]/$height
            $step = ($chin-$eye)*$factor/380
            $center = $cx*$factor+@(0,12,-30)[$j]*$step
            Add-Frame $path $x (184+382*$j) 612 368 $center ($eye*$factor+95*$step) $step
        }
    }
    Write-CheekSheet 'identity' 'Камеры Blender 0°, 28,7° и 90°. Масштаб задан по линии глаз и подбородку. Углы исходных портретов приблизительные.'
}

if ($Set -in 'all','stills') {
    New-CheekSheet 'От нижнего века к щеке и крылу носа' 2034 2
    Add-PairLabels 137 'Правая щека     /     0°' 'Левая щека     /     0°'
    for ($i=0; $i -lt 2; $i++) {
        $side = @('right','left')[$i]
        $sign = 2*$i-1
        $x = 48+940*$i
        Add-Frame 'views/front' $x 180 924 552 (1152+380*$sign) 671 1.65
        foreach ($a in 45,60) {
            $top = if ($a -eq 45) { 790 } else { 1400 }
            $name = @('Правая','Левая')[$i]
            $canvas.DrawString("$name щека     /     $a°",$label,$ink,($x-4),($top-43))
            Add-Frame "views/$side$a" $x $top 924 552 (1152+($a -eq 45 ? 15 : -64)*$sign) 645 1.65
        }
    }
    Write-CheekSheet 'cheeks' 'Стороны указаны по персонажу. Один масштаб и свет, объектив 90 мм. В анфас окна перекрываются в области носа.'

    New-CheekSheet 'Складки у крыльев носа' 1870 3
    for ($row=0; $row -lt 3; $row++) {
        $a = @(0,45,60)[$row]
        $y = 180+550*$row
        Add-PairLabels ($y-43) "Правая сторона     /     $a°" "Левая сторона     /     $a°"
        for ($i=0; $i -lt 2; $i++) {
            $side = @('right','left')[$i]
            $view = if ($a) { "$side$a" } else { 'front' }
            $cx = 1152+(2*$i-1)*@(324,-122,-262)[$row]
            Add-Frame "views/$view" (48+940*$i) $y 924 494 $cx 838 1
        }
    }
    Write-CheekSheet 'folds' 'Фрагменты кадров 2304 × 1344 без увеличения и отражения. Нижний край складки виден до перехода к верхней губе.'

    New-CheekSheet 'Скользящий свет с двух сторон' 1976 4
    for ($row=0; $row -lt 3; $row++) {
        $a = @('0','−30','+30')[$row]
        $angle = @('+0','-30','+30')[$row]
        $y = 180+588*$row
        Add-PairLabels ($y-43) "$a°     /     Свет со стороны −X" "$a°     /     Свет со стороны +X"
        Add-Frame "views/rake-right$angle" 48 $y 924 539 864 504 (1728/924)
        Add-Frame "views/rake-left$angle" 988 $y 924 539 864 504 (1728/924)
    }
    Write-CheekSheet 'raking' 'В каждой строке камера неподвижна. Источники переставлены зеркально. Поворот −30° показывает правую щёку, +30° — левую.'
}

if ($Set -in 'all','motion') {
    New-CheekSheet 'Поворот от правого профиля к левому' 1756 5
    for ($i=0; $i -lt 15; $i++) {
        $frame = @(0,20,40,60,80,100,110,120,130,140,160,180,200,220,240)[$i]
        $x = 48+626*($i%3)
        $y = 182+303*[math]::Floor($i/3)
        $angle = (-90+0.75*$frame).ToString('0.#',[cultureinfo]'ru-RU')
        $canvas.DrawString("$angle°     /     Кадр $frame",$label,$ink,($x-4),($y-41))
        Add-Frame ('cache/frames/{0:000}' -f $frame) $x $y 612 250 720 463 (1440/612)
    }
    Write-CheekSheet 'motion' 'Выборка из 241 кадра. Камера проходит 0,75° за кадр. Положение головы и свет в сцене постоянны.'
}
$caption.Dispose()
$label.Dispose()
$heading.Dispose()
$ink.Dispose()
$rust.Dispose()
