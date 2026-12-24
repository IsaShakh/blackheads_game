# Run from sheets.ps1. Each row is registered by a single similarity
# transform with no rotation. Samples come directly from original PNGs.
using namespace System.Drawing

$baseline = '../preview/77a6c56/views/portrait'
$poses = @(
    @{ source = 'front'; camera = 'front'; ref = @(558,590,1168,1448); model = @(373.9,409.9,821.6,940) }
    @{ source = 'three-quarter'; camera = 'aligned'; ref = @(585,590,1165,1448); model = @(378.3,410.8,818.7,940) }
    @{ source = 'profile'; camera = 'left90'; ref = @(526,567,1121,1448); model = @(379.04,413.91,798.32,940) }
)

function Get-ReviewSources($pose) {
    "../../concept/$($pose.source)", "$baseline/$($pose.camera)", "portrait/$($pose.camera)"
}

function Add-ReviewColumns {
    Add-RowLabels 117 @('А4.1.1    /    Оригинал','Blender    /    77a6c56','Blender    /    Новая версия')
}

function Add-ReviewDetail($row,$index,$cx,$cy,$span,$height) {
    $pose = $poses[$index]
    $names = Get-ReviewSources $pose
    $top = 157 + ($height+12)*$row
    for ($i=0; $i -lt 3; $i++) {
        $img = [Image]::FromFile((Join-Path $views ($names[$i]+'.png')))
        try {
            $anchor = if ($i) { $pose.model } else { $pose.ref }
            $factor = $img.Height/$anchor[3]
            $scale = $factor*($anchor[2]-$anchor[1])/($pose.ref[2]-$pose.ref[1])
            $sx = $factor*$anchor[0]+$scale*($cx-$pose.ref[0]-.5*$span)
            $sy = $factor*$anchor[1]+$scale*($cy-$pose.ref[1]-.5*$height*$span/450)
            $rect = [Rectangle]::new((40+460*$i),$top,450,$height)
            $canvas.DrawImage($img,$rect,[single]$sx,[single]$sy,[single]($scale*$span),
                              [single]($scale*$span*$height/450),[GraphicsUnit]::Pixel)
        } finally { $img.Dispose() }
    }
}

New-ReviewPage 'Портрет до и после доработки' 1926
Add-ReviewColumns
for ($j=0; $j -lt 3; $j++) {
    $pose = $poses[$j]
    $names = Get-ReviewSources $pose
    for ($i=0; $i -lt 3; $i++) {
        $anchor = if ($i) { $pose.model } else { $pose.ref }
        Add-ReviewImage $names[$i] (40+460*$i) (157+568*$j) 450 556 $anchor
    }
}
$canvas.DrawString('Риски отмечают уровень глаз и подбородок. Обе версии сняты при одном свете с камер 0°, 28,7° и 90°.',$caption,$ink,36,1870)
Write-ReviewPage 'review'

New-ReviewPage 'Взгляд и края век' 1357
Add-ReviewColumns
Add-ReviewDetail 0 0 561 566 634 266
Add-ReviewDetail 1 0 722 558 335 266
Add-ReviewDetail 2 1 545 559 346 266
Add-ReviewDetail 3 2 239 539 345 266
$canvas.DrawString('Один масштаб внутри строки. Поворот меняет видимую часть радужки и положение блика на роговице.',$caption,$ink,36,1291)
Write-ReviewPage 'review-eyes'

New-ReviewPage 'Переносица, подглазничная область и крылья носа' 1361
Add-ReviewColumns
Add-ReviewDetail 0 0 560 681 432 370
Add-ReviewDetail 1 1 414 677 445 370
Add-ReviewDetail 2 2 251 683 484 370
$canvas.DrawString('Положение и профиль носа на защищённом участке заданы моделью А0.2.',$caption,$ink,36,1299)
Write-ReviewPage 'review-bridge'

New-ReviewPage 'Виски, щёки и уши' 1603
Add-ReviewColumns
Add-ReviewDetail 0 0 845 685 452 444
Add-ReviewDetail 1 1 775 691 596 444
Add-ReviewDetail 2 2 681 661 543 444
$canvas.DrawString('В каждом ряду сохранён масштаб от линии глаз до нижней точки подбородка.',$caption,$ink,36,1539)
Write-ReviewPage 'review-cheeks'

New-ReviewPage 'Губы, челюсть и подбородок' 1357
Add-ReviewColumns
Add-ReviewDetail 0 0 561 970 647 370
Add-ReviewDetail 1 1 512 987 681 370
Add-ReviewDetail 2 2 348 925 664 370
$canvas.DrawString('Для обеих сцен использованы одни и те же границы фрагмента.',$caption,$ink,36,1296)
Write-ReviewPage 'review-mouth'

New-ReviewPage 'Скульптура без волос и цвета' 1380
Add-RowLabels 118 @('Анфас','Три четверти   ·   28,7°','Профиль')
Add-RowLabels 741 @('С противоположной стороны','Затылок   ·   180°','Свод черепа')
for ($i=0; $i -lt 3; $i++) {
    Add-ReviewImage @('front','aligned','left90')[$i] (40+460*$i) 154 450 562
    Add-ReviewImage @('right60','rear','crown')[$i] (40+460*$i) 779 450 562
}
Write-ReviewPage 'review-sculpt'
