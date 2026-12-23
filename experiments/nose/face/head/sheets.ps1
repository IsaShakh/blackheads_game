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
        $step = ($chin-$eye)*$scale/248
        $sx = $cx*$scale - .5*$w*$step
        $sy = $eye*$scale - 245*$step
        $canvas.DrawImage($img,$dest,[single]$sx,[single]$sy,[single]($w*$step),[single]($h*$step),[GraphicsUnit]::Pixel)
        foreach ($level in 245,493) {
            $canvas.DrawLine($line,$x-6,$y+$level,$x+8,$y+$level)
            $canvas.DrawLine($line,$x+$w-8,$y+$level,$x+$w+6,$y+$level)
        }
    } else {
        $canvas.DrawImage($img,$dest)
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
Add-ReviewImage '../../concept/three-quarter' 500 158 450 556 @(558,590,1165,1448)
Add-ReviewImage '../../concept/profile' 960 158 450 556 @(526,567,1121,1448)
Add-ReviewImage 'front' 40 730 450 556 @(374,385,746,940)
Add-ReviewImage 'match' 500 730 450 556 @(383,385,744,940)
Add-ReviewImage 'left90' 960 730 450 556 @(371,385,726,940)
$canvas.DrawString('Сверху — утверждённые виды. Снизу — камеры Blender 0°, 32° и 90°. Углы портретов приблизительные.',$caption,$ink,36,1306)
$canvas.DrawString('Риски отмечают уровень зрачков и низ подбородка. Масштаб по ширине и высоте одинаковый.',$caption,$ink,36,1342)
Write-ReviewPage 'portrait'

if ((Test-Path -LiteralPath (Join-Path $views 'portrait/front.png')) -and
    (Test-Path -LiteralPath (Join-Path $views 'portrait/match.png')) -and
    (Test-Path -LiteralPath (Join-Path $views 'portrait/left90.png'))) {
    New-ReviewPage 'Утверждённый образ и рендер в Cycles' 1390
    Add-RowLabels 121 @('Анфас','Три четверти','Профиль')
    Add-ReviewImage '../../concept/front' 40 158 450 556 @(558,590,1168,1448)
    Add-ReviewImage '../../concept/three-quarter' 500 158 450 556 @(558,590,1165,1448)
    Add-ReviewImage '../../concept/profile' 960 158 450 556 @(526,567,1121,1448)
    # Same viewpoint as the clay, with a tighter crop and a vertical lens shift.
    Add-ReviewImage 'portrait/front' 40 730 450 556 @(374,411,820,940)
    Add-ReviewImage 'portrait/match' 500 730 450 556 @(382,411,818,940)
    Add-ReviewImage 'portrait/left90' 960 730 450 556 @(370,411,798,940)
    $canvas.DrawString('Верхний ряд — портреты из А4.1.1. Нижний — та же сетка, что в head.blend, с пробным освещением, кожей и волосами.',$caption,$ink,36,1306)
    $canvas.DrawString('Риски отмечают уровень зрачков и низ подбородка. Нос сохранён по модели А0.2.',$caption,$ink,36,1342)
    Write-ReviewPage 'likeness'

    if (Test-Path -LiteralPath (Join-Path $views 'portrait/near_profile.png')) {
        New-ReviewPage 'Как щека перекрывает крыло носа' 802
        Add-RowLabels 121 @('Утверждённый профиль','Поворот 81°','Строгий профиль 90°')
        Add-ReviewImage '../../concept/profile' 40 158 450 556 @(526,567,1121,1448)
        Add-ReviewImage 'portrait/near_profile' 500 158 450 556 @(370,411,802,940)
        Add-ReviewImage 'portrait/left90' 960 158 450 556 @(370,411,798,940)
        $canvas.DrawString('В центре и справа одна модель. Сравните ноздрю и край крыла. Точный угол исходного портрета неизвестен.',$caption,$ink,36,744)
        Write-ReviewPage 'profile'
    }

    # Keep the optional historical plate independent of a Git checkout.
    $previous = Join-Path $PSScriptRoot 'preview/previous'
    if ((Test-Path -LiteralPath (Join-Path $previous 'match.png')) -and
        (Test-Path -LiteralPath (Join-Path $previous 'eyes.png')) -and
        (Test-Path -LiteralPath (Join-Path $views 'portrait/eyes.png'))) {
        New-ReviewPage 'Изменения портрета в Cycles' 1464
        $canvas.DrawString('Первая цветная версия    /    80d6dca',$label,$ink,36,117)
        $canvas.DrawString('После доработки',$label,$ink,734,117)
        Add-ReviewImage '../preview/previous/match' 40 158 672 840
        Add-ReviewImage 'portrait/match' 738 158 672 840
        Add-ReviewImage '../preview/previous/eyes' 40 1016 672 336
        Add-ReviewImage 'portrait/eyes' 738 1016 672 336
        $canvas.DrawString('Камеры и масштаб в каждой паре совпадают. Сравните нижние веки, блики в глазах и переход от виска к волосам.',$caption,$ink,36,1385)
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
Add-RowLabels 745 @('−60°','Вид сзади','+60°')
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
foreach ($resource in $ink,$rust,$line,$caption,$label,$heading) { $resource.Dispose() }
