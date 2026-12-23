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
Add-ReviewImage 'front' 40 730 450 556 @(374.1,383.1,747.1,940)
Add-ReviewImage 'aligned' 500 730 450 556 @(390.6,384.1,744.5,940)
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
    Add-ReviewImage 'portrait/front' 40 730 450 556 @(373.9,409.1,821.6,940)
    Add-ReviewImage 'portrait/aligned' 500 730 450 556 @(368.1,410.2,818.7,940)
    Add-ReviewImage 'portrait/left90' 960 730 450 556 @(379.2,413.9,798.3,940)
    $canvas.DrawString('Верхний ряд — портреты из А4.1.1. Нижний — та же сетка, что в head.blend, с пробным освещением, кожей и волосами.',$caption,$ink,36,1306)
    $canvas.DrawString('Риски отмечают уровень зрачков и низ подбородка. Нос сохранён по модели А0.2.',$caption,$ink,36,1342)
    Write-ReviewPage 'likeness'

    if (Test-Path -LiteralPath (Join-Path $views 'portrait/near_profile.png')) {
        New-ReviewPage 'Как щека перекрывает крыло носа' 802
        Add-RowLabels 121 @('Утверждённый профиль','Поворот 81°','Строгий профиль 90°')
        Add-ReviewImage '../../concept/profile' 40 158 450 556 @(526,567,1121,1448)
        Add-ReviewImage 'portrait/near_profile' 500 158 450 556 @(370,411,802,940)
        Add-ReviewImage 'portrait/left90' 960 158 450 556 @(379.2,413.9,798.3,940)
        $canvas.DrawString('В центре и справа одна модель. Сравните ноздрю и край крыла. Точный угол исходного портрета неизвестен.',$caption,$ink,36,744)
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
            $text = @('До правки    /    d5a7b49','После правки')[$i]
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
        foreach ($pen in $oldPen,$newPen,$rimPen) { $pen.Dispose() }
    }
}
foreach ($resource in $ink,$rust,$line,$caption,$label,$heading) { $resource.Dispose() }
