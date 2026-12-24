#requires -Version 7.0
# Contact sheets for the default Cycles renders. Run on Windows.
using namespace System.Drawing
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$views = Join-Path $PSScriptRoot 'views'
$paper = [ColorTranslator]::FromHtml('#F7F6F2')
$ink = [SolidBrush]::new([ColorTranslator]::FromHtml('#1B2729'))
$rust = [SolidBrush]::new([ColorTranslator]::FromHtml('#AC4325'))
$line = [Pen]::new([ColorTranslator]::FromHtml('#AC4325'), 2)
$caption = [Font]::new('Segoe UI',21,[FontStyle]::Regular,[GraphicsUnit]::Pixel)
$label = [Font]::new('Segoe UI',20,[FontStyle]::Bold,[GraphicsUnit]::Pixel)
$heading = [Font]::new('Segoe UI',37,[FontStyle]::Bold,[GraphicsUnit]::Pixel)

function New-ReviewPage($title,$height) {
    $script:sheet = [Bitmap]::new(1450,$height)
    $script:canvas = [Graphics]::FromImage($sheet)
    $canvas.Clear($paper)
    $canvas.InterpolationMode = [Drawing2D.InterpolationMode]::HighQualityBicubic
    $canvas.TextRenderingHint = [Text.TextRenderingHint]::AntiAliasGridFit
    $canvas.DrawString('BLACKHEADS     /     А4.1.2     /     ОБРАЗ 02',$label,$rust,36,21)
    $canvas.DrawString($title,$heading,$ink,35,53)
}

function Write-ReviewPage($name) {
    $sheet.Save((Join-Path $PSScriptRoot "$name.png"),[Imaging.ImageFormat]::Png)
    $canvas.Dispose()
    $sheet.Dispose()
}

function Add-ReviewImage($name,$x,$y,$w,$h,$alignment=$null) {
    $file = Join-Path $views "$name.png"
    $img = [Image]::FromFile($file)
    $dest = [Rectangle]::new($x,$y,$w,$h)
    if ($alignment) {
        # Landmark coordinates measured on the source portrait or 940 px preview.
        # Apply translation and ONE uniform scale using pupil line and menton.
        $cx,$eye,$chin,$height = $alignment
        $scale = $img.Height/$height
        $step = ($chin-$eye)*$scale/259
        $sx = $cx*$scale - .5*$w*$step
        $sy = $eye*$scale - 255*$step
        $canvas.DrawImage($img,$dest,[single]$sx,[single]$sy,[single]($w*$step),[single]($h*$step),[GraphicsUnit]::Pixel)
        foreach ($level in 255,514) {
            $canvas.DrawLine($line,$x-6,$y+$level,$x+8,$y+$level)
            $canvas.DrawLine($line,$x+$w-8,$y+$level,$x+$w+6,$y+$level)
        }
    } else {
        $scale = [math]::Min($w/$img.Width,$h/$img.Height)
        $rw = $scale*$img.Width
        $rh = $scale*$img.Height
        $box = [RectangleF]::new(($x+($w-$rw)/2),($y+($h-$rh)/2),$rw,$rh)
        $canvas.DrawImage($img,$box)
    }
    $img.Dispose()
}

function Add-RowLabels($y,$titles) {
    for ($i=0; $i -lt 3; $i++) {
        $canvas.DrawString($titles[$i],$label,$ink,(36+460*$i),$y)
    }
}

New-ReviewPage 'Портрет и скульптура' 1390
Add-RowLabels 121 @('Анфас','Три четверти','Профиль')
Add-ReviewImage '../../concept/front' 40 158 450 556 @(558,590,1168,1448)
Add-ReviewImage '../../concept/three-quarter' 500 158 450 556 @(585,590,1165,1448)
Add-ReviewImage '../../concept/profile' 960 158 450 556 @(526,567,1121,1448)
Add-ReviewImage 'front' 40 730 450 556 @(374.1,383.8,747.1,940)
Add-ReviewImage 'aligned' 500 730 450 556 @(399.6,384.6,744.5,940)
Add-ReviewImage 'left90' 960 730 450 556 @(378.9,387.3,726.5,940)
$canvas.DrawString('Сверху — утверждённые виды. Снизу — камеры Blender 0°, 28,7° и 90°. Углы портретов приблизительные.',$caption,$ink,36,1306)
$canvas.DrawString('Риски отмечают уровень зрачков и низ подбородка. Масштаб по ширине и высоте одинаковый.',$caption,$ink,36,1342)
Write-ReviewPage 'portrait'

if ((Test-Path -LiteralPath (Join-Path $views 'portrait/front.png')) -and
    (Test-Path -LiteralPath (Join-Path $views 'portrait/aligned.png')) -and
    (Test-Path -LiteralPath (Join-Path $views 'portrait/left90.png'))) {
    New-ReviewPage 'Утверждённый образ и рендер в Cycles' 1390
    Add-RowLabels 121 @('Анфас','Три четверти','Профиль')
    Add-ReviewImage '../../concept/front' 40 158 450 556 @(558,590,1168,1448)
    Add-ReviewImage '../../concept/three-quarter' 500 158 450 556 @(585,590,1165,1448)
    Add-ReviewImage '../../concept/profile' 960 158 450 556 @(526,567,1121,1448)
    # Same viewpoint as the clay, with a tighter crop and a vertical lens shift.
    Add-ReviewImage 'portrait/front' 40 730 450 556 @(373.9,409.9,821.6,940)
    Add-ReviewImage 'portrait/aligned' 500 730 450 556 @(378.3,410.8,818.7,940)
    Add-ReviewImage 'portrait/left90' 960 730 450 556 @(379.04,413.91,798.32,940)
    $canvas.DrawString('Верхний ряд — портреты из А4.1.1. Нижний — та же сетка, что в head.blend, с пробным освещением, кожей и волосами.',$caption,$ink,36,1306)
    $canvas.DrawString('Риски отмечают уровень зрачков и низ подбородка. Нос сохранён по модели А0.2.',$caption,$ink,36,1342)
    Write-ReviewPage 'likeness'

    if ((Test-Path -LiteralPath (Join-Path $views 'portrait/near_profile.png')) -and
        (Test-Path -LiteralPath (Join-Path $views 'portrait/side85.png'))) {
        New-ReviewPage 'Как щека перекрывает крыло носа' 936
        # Identical separation between cornea and chin across all four panels.
        # Include the entire muzzle and a second detail at double scale.
        $crops = @(@(526,567,1121,1448),@(381.95,412.74,801.83,940),@(379.36,414.35,799.1,940),@(379.04,413.91,798.32,940))
        $fitPath = Join-Path $PSScriptRoot 'preview/contours.json'
        if (Test-Path -LiteralPath $fitPath) {
            $anchors = (Get-Content -LiteralPath $fitPath -Raw | ConvertFrom-Json).current.profile_anchors
            if ($anchors.side85) {
                $crops[1] = @($anchors.near_profile) + 940
                $crops[2] = @($anchors.side85) + 940
                $crops[3] = @($anchors.left90) + 940
            }
        }
        $names = '../../concept/profile','portrait/near_profile','portrait/side85','portrait/left90'
        for ($i=0; $i -lt 4; $i++) {
            $left = 40+346*$i
            $title = @('Утверждённый профиль','81°    /    102 мм','85°    /    131 мм','90°    /    102 мм')[$i]
            $canvas.DrawString($title,$label,$ink,($left-4),121)
            $img = [Image]::FromFile((Join-Path $views ($names[$i]+'.png')))
            $cx,$eye,$chin,$height = $crops[$i]
            $unit = $img.Height/$height
            $step = ($chin-$eye)*$unit/198
            $tip = $cx*$unit - 454*$step*198/554
            $canvas.DrawImage($img,[Rectangle]::new($left,158,332,440),
                [single]($tip-27*$step),[single]($eye*$unit-196*$step),
                [single](332*$step),[single](440*$step),[GraphicsUnit]::Pixel)
            $canvas.DrawImage($img,[Rectangle]::new($left,610,332,229),
                [single]($tip-12*$step),[single]($eye*$unit+20*$step),
                [single](166*$step),[single](114.5*$step),[GraphicsUnit]::Pixel)
            $img.Dispose()
        }
        $canvas.DrawString('Одна сетка во всех трёх камерах. Внизу двукратное увеличение. Угол и объектив оригинала неизвестны.',$caption,$ink,36,867)
        Write-ReviewPage 'profile'
    }

    # Keep the optional historical plate independent of a Git checkout.
    $previous = Join-Path $PSScriptRoot 'preview/relit'
    if ((Test-Path -LiteralPath (Join-Path $previous 'match.png')) -and
        (Test-Path -LiteralPath (Join-Path $previous 'eyes.png')) -and
        (Test-Path -LiteralPath (Join-Path $views 'portrait/eyes.png'))) {
        New-ReviewPage 'Изменения портрета в Cycles' 1464
        $canvas.DrawString('До доработки    /    d5a7b49',$label,$ink,36,117)
        $canvas.DrawString('После доработки',$label,$ink,734,117)
        Add-ReviewImage '../preview/relit/match' 40 158 672 840
        Add-ReviewImage 'portrait/match' 738 158 672 840
        Add-ReviewImage '../preview/relit/eyes' 40 1016 672 336
        Add-ReviewImage 'portrait/eyes' 738 1016 672 336
        $canvas.DrawString('Обе версии заново сняты с одинаковым светом. Сверху объектив 102 мм при 32°, снизу 90 мм при 9°.',$caption,$ink,36,1385)
        Write-ReviewPage 'progress'
    }
}

# Pupil height and distance to the chin set one common scale in both axes.
# Hold the window fixed between the two Cycles generations. The concept
# view has its own uniform scale because its original lens is unknown.
function Add-TempleCrop($name,$x,$y,$anchors,$width=450,$height=610) {
    $cx,$cy,$scale,$sourceHeight,$above = $anchors
    $im = [Image]::FromFile((Join-Path $views "$name.png"))
    try {
        $factor = $im.Height/$sourceHeight
        $step = $scale*$factor
        $left = $cx*$factor - .5*$width*$step
        $top = $cy*$factor - $above*$step
        if ($left -lt 0 -or $top -lt 0 -or $left+$width*$step -gt $im.Width -or
            $top+$height*$step -gt $im.Height) { throw "Область вне кадра $name" }
        $canvas.DrawImage($im,[Rectangle]::new($x,$y,$width,$height),
            [single]$left,[single]$top,[single]($width*$step),[single]($height*$step),[GraphicsUnit]::Pixel)
    } finally { $im.Dispose() }
}

# Paired windows across both zygomatic arches, registered on the
# corneal plane and chin. One scale per image. Do not mirror the crops.
$archBase = '../preview/df2d337/views'
$archFrames = 'front','aligned','left60','portrait/front','portrait/aligned'
if (!($archFrames | Where-Object { !(Test-Path (Join-Path $views "$archBase/$_.png")) })) {
    New-ReviewPage 'Скулы перед ушами' 1518
    Add-RowLabels 121 @('А4.1.1    /    Оригинал','До    /    df2d337','После    /    Cycles')
    $column = 0
    foreach ($base in '../../concept',"$archBase/portrait",'portrait') {
        $x = 40+460*$column
        $c,$eye,$scale,$refH = if ($column -eq 0) { 561,590,1,1448 } else { 376,409.9,(411.7/578),940 }
        Add-TempleCrop "$base/front" $x 158 @($c,$eye,(2.06*$scale),$refH,188) 450 505
        foreach ($side in -1,1) {
            $y = if ($side -lt 0) { 712 } else { 1102 }
            $title = if ($side -lt 0) { 'Слева в кадре' } else { 'Справа в кадре' }
            $canvas.DrawString($title,$label,$ink,($x-4),($y-36))
            Add-TempleCrop "$base/front" $x $y @(($c+278*$side*$scale),$eye,(.92*$scale),$refH,64) 450 340
        }
        $column++
    }
    $canvas.DrawString('В центре и справа одинаковые камера, свет и окно кадра. Масштаб задан по высоте от линии глаз до подбородка.',$caption,$ink,36,1462)
    Write-ReviewPage 'arch'

    New-ReviewPage 'Переход от скулы к щеке при повороте' 1710
    $col = 0
    foreach ($base in $archBase,'.') {
        $x = 40+698*$col
        $version = @('До    /    df2d337','После')[$col]
        $canvas.DrawString("$version    /    Cycles    /    28,7°",$label,$ink,($x-4),117)
        Add-TempleCrop "$base/portrait/aligned" $x 158 @(391,410.8,.99,940,116) 672 468
        $canvas.DrawString("$version    /    Скульптура    /    0°",$label,$ink,($x-4),639)
        Add-TempleCrop "$base/front" $x 676 @(376,383.8,1,940,106) 672 414
        $canvas.DrawString("$version    /    Скульптура    /    60°",$label,$ink,($x-4),1102)
        Add-TempleCrop "$base/left60" $x 1140 @(359,385,.89,940,116) 672 490
        $col++
    }
    $canvas.DrawString('В каждой паре сохранены положение головы и условия съёмки. На серой скульптуре видна форма без пигментации.',$caption,$ink,36,1650)
    Write-ReviewPage 'arch-form'
}

$archFile = Join-Path $PSScriptRoot 'preview/contours.json'
if (Test-Path $archFile) {
    $data = Get-Content -Raw -Encoding utf8 -LiteralPath $archFile | ConvertFrom-Json
    if ($data.'arch-before' -and $data.current.front.scores.arch) {
        New-ReviewPage 'Контуры скул без ушных раковин' 927
        Add-RowLabels 121 @('Анфас    /    Слева в кадре','Анфас    /    Справа в кадре','Поворот    /    Дальняя щека')
        $oldEdge = [Pen]::new([ColorTranslator]::FromHtml('#FFAD44'),3.5)
        $oldEdge.DashPattern = [single[]]@(3,2)
        $newEdge = [Pen]::new([ColorTranslator]::FromHtml('#00E1D2'),3.5)
        $underEdge = [Pen]::new([Color]::FromArgb(190,22,32,38),5.5)
        $canvas.SmoothingMode = [Drawing2D.SmoothingMode]::AntiAlias
        foreach ($col in 0,1,2) {
            $x = 40+460*$col
            $cx = @(247,880,231)[$col]
            $ref = @('front','front','three-quarter')[$col]
            Add-TempleCrop "../../concept/$ref" $x 158 @($cx,590,.52,1448,92) 450 590
            $ix = @(1,2,1)[$col]
            foreach ($set in $data.'arch-before',$data.current) {
                $m = if ($col -eq 2) { $set.aligned.scores.far } else { $set.front.scores.arch }
                $pen = if ($set -eq $data.current) { $newEdge } else { $oldEdge }
                $points = [PointF[]]@($m.sample | ForEach-Object {
                    [PointF]::new(($x+225+($_[$ix]-$cx)/.52),(250+($_[0]-590)/.52))
                })
                $canvas.DrawLines($underEdge,$points)
                $canvas.DrawLines($pen,$points)
            }
        }
        $canvas.DrawLine($oldEdge,40,785,120,785)
        $canvas.DrawString('До    /    df2d337',$label,$ink,133,771)
        $canvas.DrawLine($newEdge,500,785,580,785)
        $canvas.DrawString('После',$label,$ink,592,771)
        $canvas.DrawString('Проекции на портреты А4.1.1. Десять сечений через 20 пикселей. Строки 640–820 в исходных изображениях.',$caption,$ink,36,819)
        $canvas.DrawString('Контур перед ушами приблизительный. Часть границы на анфасе закрыта волосами.',$caption,$ink,36,857)
        $oldEdge.Dispose()
        $newEdge.Dispose()
        $underEdge.Dispose()
        Write-ReviewPage 'arch-fit'
    }
}

$priorSide = '../preview/d448df4/views'
$sideFrames = 'portrait/portrait31','portrait/front','portrait/left90','eyes','aligned','left60'
if (!($sideFrames | Where-Object { !(Test-Path (Join-Path $views "$priorSide/$_.png")) })) {
    New-ReviewPage 'Наружный уголок глаза, висок и скула' 2125
    $row = 0
    foreach ($pair in @(
        @('three-quarter','portrait31','Три четверти','31°',@(685,590,.94,1448,150),@(842,796,1.173,1800,150)),
        @('front','front','Анфас','0°',@(790,590,.94,1448,150),@(538,409.9,.665,940,150)),
        @('profile','left90','Профиль','90°',@(401,567,.94,1448,150),@(292,413.91,.652,940,150))
    )) {
        $ref,$name,$view,$angle,$original,$shot = $pair
        $top = 158+655*$row
        Add-RowLabels ($top-38) @("А4.1.1    /    $view","До    /    d448df4    /    $angle","После    /    $angle")
        Add-TempleCrop "../../concept/$ref" 40 $top $original
        Add-TempleCrop "$priorSide/portrait/$name" 500 $top $shot
        Add-TempleCrop "portrait/$name" 960 $top $shot
        $row++
    }
    $canvas.DrawString('Слева утверждённые портреты. В каждой паре Cycles совпадают настройки камеры, свет и окно кадра.',$caption,$ink,36,2085)
    Write-ReviewPage 'temple'

    New-ReviewPage 'От наружного уголка глаза до края щеки' 856
    Add-RowLabels 120 @('А4.1.1    /    Три четверти','До    /    d448df4    /    31°','После    /    31°')
    # Include the iris next to the selected temple. Both Cycles crops
    # are native pixels starting at (606, 678), with no resampling.
    Add-TempleCrop '../../concept/three-quarter' 40 158 @(676,590,.8014,1448,118) 450 626
    foreach ($pair in @(@("$priorSide/portrait/portrait31",500),@('portrait/portrait31',960))) {
        $im = [Image]::FromFile((Join-Path $views ($pair[0]+'.png')))
        try {
            if ($im.Height -ne 1800) { throw 'Для сравнения в масштабе 1:1 нужен кадр высотой 1800 пикселей' }
            $canvas.DrawImage($im,[Rectangle]::new($pair[1],158,450,626),606,678,450,626,[GraphicsUnit]::Pixel)
        } finally { $im.Dispose() }
    }
    $canvas.DrawString('В центре и справа одинаковый участок кадра Cycles в исходном разрешении. Угол и масштаб оригинала приблизительные.',$caption,$ink,36,804)
    Write-ReviewPage 'temple-detail'
    # Average 21 by 21 pixels in each panel. Use fixed positions,
    # including the temporal end of the crease and the cheek highlight.
    $im = [Bitmap]::new((Join-Path $PSScriptRoot 'temple-detail.png'))
    try {
        foreach ($x0 in 40,500,960) {
            foreach ($offY in 121,203,248,340) {
                $tones = foreach ($offX in 95,140,185,230,275) {
                    $sum = 0.
                    foreach ($j in -10..10) {
                        foreach ($i in -10..10) {
                            $px = $im.GetPixel(($x0+$offX+$i),(158+$offY+$j))
                            $sum += .2126*$px.R+.7152*$px.G+.0722*$px.B
                        }
                    }
                    [int]($sum/441)
                }
                Write-Output "temple-detail column x=$x0 y=$offY Y' at 95 140 185 230 275 px = $($tones -join ' ')"
            }
        }
    } finally { $im.Dispose() }

    New-ReviewPage 'Переход от края века к скуле без материалов кожи' 1590
    $col = 0
    foreach ($base in $priorSide,'.') {
        $x = 40 + 698*$col
        $labelText = @('До    /    d448df4','После')[$col]
        $canvas.DrawString("$labelText    /    Камера 9°",$label,$ink,($x-4),117)
        Add-TempleCrop "$base/eyes" $x 158 @(1120,371,1.1,750,186) 672 454
        $canvas.DrawString("$labelText    /    Поворот 28,7°",$label,$ink,($x-4),622)
        Add-TempleCrop "$base/aligned" $x 660 @(454,384.6,.718,940,139) 672 405
        $canvas.DrawString("$labelText    /    Поворот 60°",$label,$ink,($x-4),1075)
        Add-TempleCrop "$base/left60" $x 1113 @(359,385,.82,940,139) 672 405
        $col++
    }
    $canvas.DrawString('Геометрия головы и глаз та же, что в цветной сцене. Во всех трёх парах свет остаётся на месте.',$caption,$ink,36,1540)
    Write-ReviewPage 'temple-form'
}

# One uniform magnification per frame, matching the frontal pupil separation.
# Retain foreshortening in the oblique view. Use the same window for both renders.
function Add-RootView($name,$x,$y,$anchors,$width=672,$displaySpan=518) {
    $cx,$eye,$span,$height = $anchors
    $im = [Image]::FromFile((Join-Path $views "$name.png"))
    try {
        $factor = $im.Height/$height
        $step = $span*$factor/$displaySpan
        $left = $cx*$factor - .5*$width*$step
        $top = $eye*$factor - 261*$step
        $canvas.DrawImage($im,[Rectangle]::new($x,$y,$width,438),
            [single]$left,[single]$top,[single]($width*$step),[single](438*$step),[GraphicsUnit]::Pixel)
    } finally { $im.Dispose() }
}

# Measure left and right patches on the original files, before drawing the sheet.
# This is a tonal comparison of encoded PNG samples, not incident light intensity.
function Measure-RootTone($name,$cx,$eye,$span,$height) {
    $im = [Image]::FromFile((Join-Path $views "$name.png"))
    try {
        $factor = $im.Height/$height
        $step = $span*$factor/322
        foreach ($offset in 0,40) {
            $levels = foreach ($dx in 0,30,50,60,70) {
                $sum = 0
                foreach ($side in -1,1) {
                    foreach ($dy in -4..4) {
                        foreach ($i in -4..4) {
                            $p = $im.GetPixel([int]($cx*$factor+$step*($dx*$side+$i)),
                                              [int]($eye*$factor+$step*($offset+$dy)))
                            $sum += .2126*$p.R+.7152*$p.G+.0722*$p.B
                        }
                    }
                }
                [int]($sum/162)
            }
            Write-Output "$name  y+$offset  Y' at |x| 0 30 50 60 70 px = $($levels -join ' ')"
        }
    } finally { $im.Dispose() }
}

$priorRoot = '../preview/998aef6/views/portrait'
if ((Test-Path -LiteralPath (Join-Path $views "$priorRoot/front.png")) -and
    (Test-Path -LiteralPath (Join-Path $views "$priorRoot/aligned.png"))) {
    New-ReviewPage 'Переносица и внутренние уголки глаз' 1630
    $canvas.DrawString('А4.1.1    /    Анфас',$label,$ink,36,117)
    $canvas.DrawString('А4.1.1    /    Три четверти',$label,$ink,734,117)
    Add-RootView '../../concept/front' 40 158 @(561,590,322,1448)
    Add-RootView '../../concept/three-quarter' 738 158 @(397,590,322,1448)
    $row = 0
    foreach ($base in $priorRoot,'portrait') {
        $y = 646 + 488*$row
        $title = @('До    /    998aef6','После')[$row]
        $canvas.DrawString("$title    /    0°",$label,$ink,36,($y-36))
        $canvas.DrawString("$title    /    28,7°",$label,$ink,734,($y-36))
        Add-RootView "$base/front" 40 $y @(376,409.9,227.77,940)
        Add-RootView "$base/aligned" 738 $y @(244.9,410.8,227.3,940)
        $row++
    }
    $canvas.DrawString('В двух сериях Cycles совпадают камеры, свет и границы фрагмента. Оптика оригинала известна приближённо.',$caption,$ink,36,1583)
    Write-ReviewPage 'root'
    Measure-RootTone '../../concept/front' 561 590 322 1448
    Measure-RootTone "$priorRoot/front" 376 409.9 227.77 940
    Measure-RootTone 'portrait/front' 376 409.9 227.77 940
}

$priorMesh = '../preview/998aef6/views'
if ((Test-Path -LiteralPath (Join-Path $views "$priorMesh/portrait/left90.png")) -and
    (Test-Path -LiteralPath (Join-Path $views "$priorMesh/front.png")) -and
    (Test-Path -LiteralPath (Join-Path $views "$priorMesh/eyes.png"))) {
    New-ReviewPage 'Корень носа в профиль и на серой скульптуре' 1630
    Add-RowLabels 117 @('А4.1.1    /    Профиль','До    /    998aef6','После    /    90°')
    # The scale of the profile follows the distances from cornea to chin.
    Add-RootView '../../concept/profile' 40 158 @(206,567,554,1448) 450 711
    Add-RootView "$priorMesh/portrait/left90" 500 158 @(156.86,413.91,384.41,940) 450 711
    Add-RootView 'portrait/left90' 960 158 @(156.86,413.91,384.41,940) 450 711
    $col = 0
    foreach ($base in $priorMesh,'.') {
        $x = 40 + 698*$col
        $labelText = @('До    /    998aef6','После')[$col]
        $canvas.DrawString("$labelText    /    Анфас",$label,$ink,($x-4),610)
        Add-RootView "$base/front" $x 646 @(376,383.8,201.1,940)
        $canvas.DrawString("$labelText    /    Поворот 9°",$label,$ink,($x-4),1098)
        Add-RootView "$base/eyes" $x 1134 @(746,370,766,750) 672 560
        $col++
    }
    $canvas.DrawString('Вверху совмещение по роговице и подбородку. Ниже две пары кадров при одинаковом свете без волос и текстур.',$caption,$ink,36,1583)
    Write-ReviewPage 'root-profile'
}

# The same crop is used on the two generations of Cycles frames.
function Add-CheekView($name,$x,$y,$landmarks) {
    $cx,$eye,$chin,$height = $landmarks
    $im = [Image]::FromFile((Join-Path $views "$name.png"))
    try {
        $factor = $im.Height/$height
        $step = ($chin-$eye)*$factor/466
        $left = $cx*$factor - 336*$step
        $top = $eye*$factor - 136*$step
        $canvas.DrawImage($im,[Rectangle]::new($x,$y,672,460),
            [single]$left,[single]$top,[single](672*$step),[single](460*$step),[GraphicsUnit]::Pixel)
        $canvas.DrawLine($line,$x-6,$y+136,$x+8,$y+136)
        $canvas.DrawLine($line,$x+664,$y+136,$x+678,$y+136)
    } finally { $im.Dispose() }
}

$previousPortrait = '../preview/2bde1f0/views/portrait'
if ((Test-Path -LiteralPath (Join-Path $views "$previousPortrait/front.png")) -and
    (Test-Path -LiteralPath (Join-Path $views "$previousPortrait/aligned.png"))) {
    New-ReviewPage 'Средняя часть лица в двух ракурсах' 1712
    $canvas.DrawString('А4.1.1    /    Анфас',$label,$ink,36,117)
    $canvas.DrawString('А4.1.1    /    Три четверти',$label,$ink,734,117)
    Add-CheekView '../../concept/front' 40 158 @(558,590,1168,1448)
    Add-CheekView '../../concept/three-quarter' 738 158 @(585,590,1165,1448)
    $row = 0
    foreach ($base in $previousPortrait,'portrait') {
        $y = 664 + 506*$row
        $title = @('До доработки    /    2bde1f0','После доработки')[$row]
        $canvas.DrawString("$title    /    0°",$label,$ink,36,($y-36))
        $canvas.DrawString("$title    /    28,7°",$label,$ink,734,($y-36))
        Add-CheekView "$base/front" 40 $y @(373.9,409.9,821.6,940)
        Add-CheekView "$base/aligned" 738 $y @(378.3,410.8,818.7,940)
        $row++
    }
    $canvas.DrawString('Масштаб задан по расстоянию от уровня глаз до подбородка. Угол и оптика исходных портретов известны приближённо.',$caption,$ink,36,1650)
    Write-ReviewPage 'cheek-reference'
}

# Matched front views of the glabella and the two malar surfaces.
$midBefore = Join-Path $PSScriptRoot 'preview/2bde1f0/views/portrait/front.png'
if (Test-Path -LiteralPath $midBefore) {
    New-ReviewPage 'Переносица, нижние веки и щёки' 1608
    $canvas.DrawString('До доработки    /    2bde1f0',$label,$ink,36,117)
    $canvas.DrawString('После доработки',$label,$ink,734,117)
    $i = 0
    foreach ($file in $midBefore,(Join-Path $views 'portrait/front.png')) {
        $im = [Image]::FromFile($file)
        if ($im.Width -ne 1440 -or $im.Height -ne 1800) { throw "Неверный размер $file" }
        $left = 40+698*$i
        $canvas.DrawImage($im,[Rectangle]::new($left,158,672,498),48,361,1344,996,[GraphicsUnit]::Pixel)
        $canvas.DrawImage($im,[Rectangle]::new($left,670,672,413),384,542,672,413,[GraphicsUnit]::Pixel)
        $canvas.DrawImage($im,[Rectangle]::new($left,1097,330,423),170,831,330,423,[GraphicsUnit]::Pixel)
        $canvas.DrawImage($im,[Rectangle]::new(($left+342),1097,330,423),940,831,330,423,[GraphicsUnit]::Pixel)
        $im.Dispose()
        $i++
    }
    $canvas.DrawString('Одинаковые камеры и свет. Сверху масштаб 1:2. В двух нижних рядах фрагменты рендера в масштабе 1:1.',$caption,$ink,36,1546)
    Write-ReviewPage 'midface'
}

$lateralLight = Join-Path $PSScriptRoot 'preview/raking'
if ((Test-Path (Join-Path $lateralLight 'before/aligned.png')) -and
    (Test-Path (Join-Path $lateralLight 'after/aligned.png'))) {
    New-ReviewPage 'Форма скул и переносицы при боковом свете' 1275
    $canvas.DrawString('До доработки    /    77a6c56',$label,$ink,36,117)
    $canvas.DrawString('После доработки',$label,$ink,734,117)
    $i = 0
    foreach ($version in 'before','after') {
        $left = 40+698*$i
        Add-ReviewImage "../preview/raking/$version/front" $left 158 672 504
        Add-ReviewImage "../preview/raking/$version/aligned" $left 676 672 504
        $i++
    }
    $canvas.DrawString('Верхний ряд — анфас, нижний — поворот 28,7°. Положение обоих источников и экспозиция совпадают.',$caption,$ink,36,1208)
    Write-ReviewPage 'raking'
}

$oldClay = Join-Path $PSScriptRoot 'preview/ec5cd65/views/left90.png'
if (Test-Path -LiteralPath $oldClay) {
    New-ReviewPage 'Профиль скульптуры при одинаковом свете' 1460
    $canvas.DrawString('До доработки    /    ec5cd65',$label,$ink,36,117)
    $canvas.DrawString('После доработки',$label,$ink,734,117)
    $i = 0
    foreach ($file in $oldClay,(Join-Path $views 'left90.png')) {
        $im = [Image]::FromFile($file)
        $left = 40+698*$i
        $canvas.DrawImage($im,[Rectangle]::new($left,158,672,840))
        $canvas.DrawImage($im,[Rectangle]::new($left,1013,672,365),113,830,672,365,[GraphicsUnit]::Pixel)
        $im.Dispose()
        $i++
    }
    $canvas.DrawString('Внизу губы, подбородок и переход к горлу в масштабе 1:1. У обеих камер поворот 90° и объектив 90 мм.',$caption,$ink,36,1402)
    Write-ReviewPage 'profile-sculpt'
}

# Two raw 90 degree portraits, identical 102 mm lens and 728 mm distance.
$oldProfile = Join-Path $PSScriptRoot 'preview/ec5cd65/views/portrait/left90.png'
if (Test-Path -LiteralPath $oldProfile) {
    New-ReviewPage 'Строгий профиль при одном освещении' 1433
    $canvas.DrawString('До доработки    /    ec5cd65',$label,$ink,36,117)
    $canvas.DrawString('После доработки',$label,$ink,734,117)
    $i = 0
    foreach ($file in $oldProfile,(Join-Path $views 'portrait/left90.png')) {
        $im = [Image]::FromFile($file)
        $left = 40+698*$i
        $canvas.DrawImage($im,[Rectangle]::new($left,158,672,840))
        $canvas.DrawImage($im,[Rectangle]::new($left,1013,672,328),64,606,672,328,[GraphicsUnit]::Pixel)
        $im.Dispose()
        $i++
    }
    $canvas.DrawString('Сверху полные кадры. Снизу одинаковые фрагменты глазницы в исходном разрешении.',$caption,$ink,36,1366)
    Write-ReviewPage 'profile-progress'
}

New-ReviewPage 'Форма носа до и после интеграции' 1160
Add-RowLabels 122 @('0°    ·    Анфас','45°    ·    Крыло','60°    ·    Спинка')
for ($i=0; $i -lt 3; $i++) {
    $view = @('nose00','nose45','nose60')[$i]
    Add-ReviewImage "source-$view" (40+460*$i) 161 450 450
    Add-ReviewImage $view (40+460*$i) 623 450 450
}
$canvas.DrawString('Верхний ряд — Nose из А0.2. Нижний — Head. Одинаковые свет, серый материал, объектив 90 мм и дистанция 146 мм.',$caption,$ink,36,1098)
Write-ReviewPage 'nose'

New-ReviewPage 'Ортографические силуэты' 793
Add-RowLabels 121 @('0°','45°','90°')
for ($i=0; $i -lt 3; $i++) {
    $view = @('front','left45','left90')[$i]
    Add-ReviewImage "silhouette-$view" (40+460*$i) 160 450 562
}
$canvas.DrawString('Один масштаб по высоте. Плоскость среза шеи проходит на Z = −116 мм.',$caption,$ink,36,741)
Write-ReviewPage 'silhouettes'

New-ReviewPage 'Проверка формы при повороте' 1365
Add-RowLabels 121 @('−45°','Анфас','+45°')
Add-RowLabels 745 @('−60°','Сзади под углом','+60°')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('right45','front','left45')[$i] (40+460*$i) 155 450 562
    Add-ReviewImage @('right60','back','left60')[$i] (40+460*$i) 778 450 562
}
Write-ReviewPage 'turn'

New-ReviewPage 'Веки, основание носа и губы' 1365
Add-ReviewImage 'eyes' 40 122 1370 685
Add-RowLabels 831 @('Вид снизу','Крылья и щёки','Губы и подбородок')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('below','cheeks','lips')[$i] (40+460*$i) 870 450 450
}
Write-ReviewPage 'details'

New-ReviewPage 'Низкий хвост и затылок' 1386
Add-RowLabels 121 @('Слева сзади   ·   137°','Строго сзади','Справа сзади   ·   −137°')
Add-RowLabels 744 @('Профиль целиком','Сверху','Стягивание прядей')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('portrait/rear_left','portrait/rear','portrait/rear_right')[$i] (40+460*$i) 155 450 562
    Add-ReviewImage @('portrait/full_profile','portrait/overhead','portrait/tie')[$i] (40+460*$i) 776 450 562
}
Write-ReviewPage 'hair'

if ((Test-Path -LiteralPath (Join-Path $PSScriptRoot 'preview/relit/rear.png')) -and
    (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'preview/relit/rear_left.png')) -and
    (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'preview/relit/full_profile.png'))) {
    New-ReviewPage 'Затылок и хвост до и после доработки' 1394
    Add-RowLabels 121 @('Строго сзади','Слева сзади   ·   137°','Профиль целиком')
    for ($i=0; $i -lt 3; $i++) {
        $view = @('rear','rear_left','full_profile')[$i]
        Add-ReviewImage "../preview/relit/$view" (40+460*$i) 159 450 562
        Add-ReviewImage "portrait/$view" (40+460*$i) 733 450 562
    }
    $canvas.DrawString('Сверху — сцена d5a7b49. Снизу — новая причёска. Обе версии сняты одними камерами при одинаковом освещении.',$caption,$ink,36,1323)
    Write-ReviewPage 'hair-progress'
}

New-ReviewPage 'За ушами и у основания хвоста' 688
Add-RowLabels 121 @('Левое ухо','Основание хвоста','Правое ухо')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('portrait/behind_left','portrait/tie','portrait/behind_right')[$i] (40+460*$i) 155 450 450
}
$canvas.DrawString('Все три вида сняты с одной причёской. Утверждённый образ задаёт профиль, вид сзади реконструирован.',$caption,$ink,36,628)
Write-ReviewPage 'hair-details'

New-ReviewPage 'Веки, кожа и губы в Cycles' 1365
Add-ReviewImage 'portrait/eyes' 40 122 1370 685
Add-RowLabels 831 @('Нос','Кожа и переход к щеке','Губы')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('portrait/nose00','portrait/cheeks','portrait/lips')[$i] (40+460*$i) 870 450 450
}
Write-ReviewPage 'macro'

$earlier = Join-Path $PSScriptRoot 'preview/d5a7b49/views'
if ((Test-Path -LiteralPath (Join-Path $earlier 'front.png')) -and
    (Test-Path -LiteralPath (Join-Path $earlier 'match.png')) -and
    (Test-Path -LiteralPath (Join-Path $earlier 'left90.png'))) {
    New-ReviewPage 'Как изменилась форма головы' 1394
    Add-RowLabels 121 @('Анфас','Три четверти   ·   32°','Профиль   ·   90°')
    for ($i=0; $i -lt 3; $i++) {
        $view = @('front','match','left90')[$i]
        Add-ReviewImage "../preview/d5a7b49/views/$view" (40+460*$i) 159 450 562
        Add-ReviewImage $view (40+460*$i) 733 450 562
    }
    $canvas.DrawString('Сверху — скульптура d5a7b49. Снизу — новая форма. Одинаковые камеры, свет и масштаб без подгонки изображений.',$caption,$ink,36,1323)
    Write-ReviewPage 'skull'
}

# Geometric comparison on the original concept views. Reuses sheet
# typography and canvas. Projected mesh coordinates come from fit.py.
$fitFile = Join-Path $PSScriptRoot 'preview/contours.json'
if (Test-Path -LiteralPath $fitFile) {
    $fit = Get-Content -LiteralPath $fitFile -Raw | ConvertFrom-Json
    if ($fit.before) {
        $oldPen = [Pen]::new([ColorTranslator]::FromHtml('#FFAD44'), 2.4)
        $oldPen.DashPattern = [single[]]@(3,2)
        $newPen = [Pen]::new([ColorTranslator]::FromHtml('#00E1D2'), 2.4)
        $rimPen = [Pen]::new([Color]::FromArgb(172,15,28,37), 4.4)
        function Add-ProjectedOutline($frame,$pen,$left,$top,$scale) {
            # Skip discontinuities where an ear ends or the neck appears.
            $paths = [Collections.Generic.List[Drawing2D.GraphicsPath]]::new()
            foreach ($edge in 1,2,3) {
                $points = if ($edge -eq 3) { $frame.under } else { $frame.full }
                $path = [Drawing2D.GraphicsPath]::new()
                $prev = $null
                foreach ($row in $points) {
                    if ($edge -eq 3) { $x,$y = $row[0],$row[2] }
                    else { $x,$y = $row[$edge],$row[0] }
                    $pt = [PointF]::new(($left+$x*$scale),($top+$y*$scale))
                    if ($null -ne $prev) {
                        $dist = [math]::Abs($pt.X-$prev.X) + [math]::Abs($pt.Y-$prev.Y)
                        if ($dist -lt 68*$scale) { $path.AddLine($prev,$pt) }
                        else { $path.StartFigure() }
                    }
                    $prev = $pt
                }
                $paths.Add($path)
            }
            # Join the two sides at the topmost occupied five-pixel band.
            $first = $frame.full[0]
            if ($first[0] -gt 0) {
                $cap = [Drawing2D.GraphicsPath]::new()
                $cap.AddLine([single]($left+$first[1]*$scale),[single]($top+$first[0]*$scale),
                             [single]($left+$first[2]*$scale),[single]($top+$first[0]*$scale))
                $paths.Add($cap)
            }
            foreach ($path in $paths) {
                $canvas.DrawPath($rimPen,$path)
                $canvas.DrawPath($pen,$path)
                $path.Dispose()
            }
        }

        New-ReviewPage 'Контуры скульптуры на утверждённых портретах' 1374
        $canvas.SmoothingMode = [Drawing2D.SmoothingMode]::AntiAlias
        Add-RowLabels 117 @('Анфас','Три четверти   ·   28,7°','Профиль   ·   90°')
        for ($i=0; $i -lt 3; $i++) {
            $name = @('front','aligned','left90')[$i]
            $ref = @('front','three-quarter','profile')[$i]
            $x0 = 40+460*$i
            Add-ReviewImage "../../concept/$ref" $x0 153 450 600
            $canvas.SetClip([Rectangle]::new($x0,153,450,600))
            Add-ProjectedOutline $fit.before.$name $oldPen $x0 153 (450/1086)
            Add-ProjectedOutline $fit.current.$name $newPen $x0 153 (450/1086)
            $canvas.ResetClip()
        }
        $front = [Image]::FromFile((Join-Path $PSScriptRoot '../concept/front.png'))
        $i = 0
        foreach ($version in 'before','current') {
            $left = 40+698*$i
            $pen = @($oldPen,$newPen)[$i]
            $text = @('До правки    /    77a6c56','После правки')[$i]
            $canvas.DrawLine($rimPen,$left,790,$left+48,790)
            $canvas.DrawLine($pen,$left,790,$left+48,790)
            $canvas.DrawString($text,$label,$ink,($left+60),775)
            $dest = [Rectangle]::new($left,819,672,413)
            $canvas.DrawImage($front,$dest,130,741,864,([single](413*864/672)),[GraphicsUnit]::Pixel)
            $canvas.SetClip($dest)
            $scale = 672/864
            Add-ProjectedOutline $fit.$version.front $pen ($left-130*$scale) (819-741*$scale) $scale
            $canvas.ResetClip()
            $i++
        }
        $front.Dispose()
        $canvas.DrawString('Линии показывают проекцию сетки без волос. Масштаб задан расстоянием от уровня глаз до нижней точки подбородка.',$caption,$ink,36,1257)
        $canvas.DrawString('Под волосами контур свода оценочный. На обоих увеличенных фрагментах один исходный портрет.',$caption,$ink,36,1297)
        Write-ReviewPage 'contours'
        New-ReviewPage 'Профиль на утверждённом портрете' 1338
        $canvas.SmoothingMode = [Drawing2D.SmoothingMode]::AntiAlias
        $ref = [Image]::FromFile((Join-Path $PSScriptRoot '../concept/profile.png'))
        $i = 0
        foreach ($version in 'before','current') {
            $left = 40+698*$i
            $pen = @($oldPen,$newPen)[$i]
            $text = @('До правки    /    77a6c56','После правки')[$i]
            $canvas.DrawLine($rimPen,$left,133,$left+48,133)
            $canvas.DrawLine($pen,$left,133,$left+48,133)
            $canvas.DrawString($text,$label,$ink,($left+60),117)
            $dest = [Rectangle]::new($left,161,672,1080)
            $canvas.DrawImage($ref,$dest,0,208,672,1080,[GraphicsUnit]::Pixel)
            $canvas.SetClip($dest)
            $frame = $fit.$version.left90
            Add-ProjectedOutline $frame $pen $left (161-208) 1
            $xp = $left + $frame.scores.cornea_x
            $canvas.DrawEllipse($rimPen,[single]($xp-5),[single]515,10,10)
            $canvas.DrawEllipse($pen,[single]($xp-5),[single]515,10,10)
            $canvas.ResetClip()
            $i++
        }
        $ref.Dispose()
        $canvas.DrawString('Один и тот же оригинал в обоих фрагментах. Линия показывает проекцию сетки без волос, кружок — вершину роговицы.',$caption,$ink,36,1268)
        Write-ReviewPage 'profile-fit'
        foreach ($pen in $oldPen,$newPen,$rimPen) { $pen.Dispose() }
    }
}
. (Join-Path $PSScriptRoot 'review.ps1')
foreach ($resource in $ink,$rust,$line,$caption,$label,$heading) { $resource.Dispose() }
