# Rebuild only the review files from the captured portrait frames.
param([string]$FFmpeg="ffmpeg")
$ErrorActionPreference = 'Stop'
$root = "$PWD/Game/Logs/A22"
$out = "$PSScriptRoot/views"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$font = "fontfile='C\:/Windows/Fonts/segoeui.ttf'"
$encode = @('-c:v','libx264','-preset','veryfast','-threads','6','-pix_fmt','yuv420p','-movflags','+faststart')
function Write-ReviewClip($name,$take,$track='game',$rate=60,$label='',$crf=17) {
    $path = "$root/capture/$take/$track"
    $files = @(Get-ChildItem "$path-*.tga" | Sort-Object Name)
    $start = [int]($files[0].BaseName.Split('-')[-1])
    $vf = 'format=yuv420p'
    if ($label) {
        $vf = "pad=720:1180:0:100:0x171C23,drawtext=${font}:text='$label':x=28:y=12:fontsize=30:fontcolor=white"
        $last = ''
        foreach ($row in Import-Csv "$root/$take.csv") {
            if ($row.id -ne '1') { continue }
            $stats = "Счёт  $($row.score)     На ткани по событию  $($row.pickups)"
            if ($last -eq $stats) { continue }
            if ($last) {
                $vf += ",drawtext=${font}:text='$last':x=28:y=58:fontsize=23:fontcolor=0xE2BBA0:enable='between(n,$at,$([int]$row.frame-1))'"
            }
            $at = [int]$row.frame
            $last = $stats
        }
        $vf += ",drawtext=${font}:text='$last':x=28:y=58:fontsize=23:fontcolor=0xE2BBA0:enable='gte(n,$at)'"
    }
    & $FFmpeg -v error -y -framerate $rate -start_number $start -i "$path-%04d.tga" -frames:v $files.Count -vf $vf @encode -crf $crf "$out/$name.mp4"
    if ($LASTEXITCODE) { throw $name }
    Write-Output "$name $($files.Count) frames at $rate"
}
Write-ReviewClip wing 3-45-60
Write-ReviewClip slow 3-45-60 game 15
Write-ReviewClip bridge 1-45-60
Write-ReviewClip tip 2-45-60
Write-ReviewClip underside 3-45-60 under 60
Write-ReviewClip pickup 3-45-60 contact 15
Write-ReviewClip section 3-45-60 profile 15
Write-ReviewClip both both-60 game 60 'Два ID за мазок и обратный проход' 19
Write-ReviewClip pair pair-60 game 60 'Сначала Tip, затем Wing' 19
Write-ReviewClip release release-60 game 60 'Быстрый мазок до отпускания' 19
Write-ReviewClip rapid rapid-60 game 60 'Два ID между кадрами' 19
Write-ReviewClip fold fold-60 game 60 'Вдоль складки крыла' 19
Write-ReviewClip miss miss-60 game 60 'Промах у кончика носа' 19
Write-ReviewClip cancel cancel-60 game 60 'Отмена до отрыва и после подбора' 19
Write-ReviewClip switch switch-60 game 60 'Смена инструмента и возврат к ткани' 19
Write-ReviewClip stack stack-60 game 60 'Два совпадающих места контакта' 19

# Same clock after release, different light and lens. Accepted take above the game.
$inputs = @('-i',"$PSScriptRoot/../plug/views/landing.mp4")
$graph = '[0:v]trim=start_frame=36:end_frame=92,setpts=PTS-STARTPTS,crop=1872:780:0:0[top];'
foreach ($id in 1,2,3) {
    $inputs += @('-framerate','60','-start_number','50','-i',"$root/capture/$id-45-60/game-%04d.tga")
    $graph += "[$id"+":v]trim=end_frame=56,setpts=PTS-STARTPTS,crop=720:900:0:90,scale=624:780[v$id];"
}
$graph += "[v1][v2][v3]hstack=inputs=3[bottom];[top][bottom]vstack=inputs=2,drawbox=y=780:w=iw:h=60:c=0x090D12:t=fill,drawtext=${font}:text='Unity   /   Nose     ·     45°':x=(w-tw)/2:y=790:fontsize=36:fontcolor=white,setpts=6*PTS"
& $FFmpeg -v error -y @inputs -filter_complex $graph -r 10 -frames:v 56 @encode -crf 16 "$out/landing.mp4"
if ($LASTEXITCODE) { throw 'Comparison' }

foreach ($id in 1,2,3) {
    $inputs = @()
    foreach ($frame in '0064','0085','0550') {
        foreach ($angle in '00','45','60') {
            $inputs += @('-i',"$root/capture/$id-$angle-60/game-$frame.tga")
        }
    }
    $graph = ''
    for ($i=0; $i -lt 9; $i++) {
        $graph += "[$i"+":v]crop=720:720,scale=500:500[v$i];"
    }
    $graph += '[v0][v1][v2]hstack=inputs=3[a];[v3][v4][v5]hstack=inputs=3[b];[v6][v7][v8]hstack=inputs=3[c];[a][b][c]vstack=inputs=3,pad=1500:1570:0:70:0x171C23'
    $i=0
    foreach ($angle in '0°','45°','60°') {
        $graph += ",drawtext=${font}:text='$angle':x=$($i*500+250)-tw/2:y=15:fontsize=36:fontcolor=white"
        $i++
    }
    & $FFmpeg -v error -y @inputs -filter_complex $graph -frames:v 1 -q:v 2 "$out/angles-$id.jpg"
    if ($LASTEXITCODE) { throw "Angles $id" }
}
& $FFmpeg -v error -y -i "$root/capture/3-45-60/under-0550.tga" -frames:v 1 -q:v 1 "$out/detail.jpg"
if ($LASTEXITCODE) { throw 'Detail' }
