# Run profile.py in Blender after both captures, then this from the repo root.
param([string]$FFmpeg="ffmpeg")
$ErrorActionPreference = 'Stop'
$root = "$PWD/Game/Logs/A22"
$out = "$PSScriptRoot/views"
$font = "fontfile='C\:/Windows/Fonts/segoeui.ttf'"
$inputs = @()
foreach ($take in 'before','after') {
    $inputs += @('-framerate','60','-i',"$root/capture/contour/$take-0-60/game-%04d.tga",
                 '-f','rawvideo','-pix_fmt','rgb24','-s','720x432','-framerate','60','-i',"$root/contour/$take.rgb")
}
$graph = '[0:v]crop=720:720[v0];[2:v]crop=720:720[v2];[v0][1:v]vstack=inputs=2[a];[v2][3:v]vstack=inputs=2[b];'
$graph += '[a][b]hstack=inputs=2,pad=1440:1296:0:80:0x141C25,drawbox=x=718:y=0:w=4:h=1232:c=0x141C25:t=fill'
$graph += ",drawtext=${font}:text='До':x=32:y=20:fontsize=36:fontcolor=0xD6E4ED"
$graph += ",drawtext=${font}:text='После':x=752:y=20:fontsize=36:fontcolor=0xD6E4ED"
$graph += ",drawtext=${font}:text='Кожа':x=32:y=1248:fontsize=27:fontcolor=0xFF9B71"
$graph += ",drawtext=${font}:text='Слои салфетки':x=165:y=1248:fontsize=27:fontcolor=0xE0F2FA"
$graph += ",drawtext=${font}:text='Поперечный разрез     ·     1 клетка = 1 мм':x=w-tw-32:y=1248:fontsize=27:fontcolor=0xB6C5D0"
& $FFmpeg -v error -y @inputs -filter_complex $graph -frames:v 360 -c:v libx264 -preset veryfast -crf 16 -pix_fmt yuv420p -movflags +faststart "$out/contour.mp4"
if ($LASTEXITCODE) { throw 'Comparison' }
& $FFmpeg -v error -y -i "$out/contour.mp4" -vf "select='eq(n,103)'" -frames:v 1 -q:v 2 "$out/contour.jpg"
if ($LASTEXITCODE) { throw 'Still' }
