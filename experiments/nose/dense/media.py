"""Encode the uncut RenderTexture sequences and derive annotated review views."""
import csv
import subprocess
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
cache = here.parents[2] / "Game/Logs/A23"
views = here / "views"
views.mkdir(exist_ok=True)
ffmpeg = sys.argv[1] if len(sys.argv) > 1 else "ffmpeg"


def run(*args):
    subprocess.run([ffmpeg, "-y", "-loglevel", "error", *map(str, args)], cwd=cache, check=True)


def encode(name, source=None, fps=60, filters="null"):
    take = source or name
    with (cache / (take+".csv")).open() as f:
        n = len(list(csv.DictReader(f)))//2
    assert len(list((cache / take).glob("frame-*.tga"))) == n
    run("-framerate",fps,"-i",f"{take}/frame-%04d.tga","-vf",filters,
        "-c:v","libx264","-preset","fast","-threads",6,"-crf",16,"-pix_fmt","yuv420p",
        "-movflags","+faststart",views / (name+".mp4"))


def overlay():
    # Scene-view paths and projected labels exported at the actual camera pose.
    with (cache / "debug.ass").open("w",encoding="utf-8") as f:
        f.write("""[Script Info]
ScriptType: v4.00+
PlayResX: 720
PlayResY: 960
[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Line,Segoe UI,18,&H00FFFFFF,&H000000FF,&H00120F0D,&H00120F0D,-1,0,0,0,100,100,0,0,1,1.5,0,5,0,0,0,1
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
""")

        def stamp(frame):
            t = round(frame*100/15)
            return f"0:00:{t//100:02d}.{t%100:02d}"

        for line in (cache / "guides.txt").read_text().splitlines():
            k, color, label, coords = line.split("|")
            k = int(k)
            points = list(map(int, coords.split()))
            if label:
                x,y = points
                if label.startswith("#53 ") or label.startswith("#425 "):
                    if "mm" not in label:
                        x, y = 360, 43
                pos = RF"\pos({x},{y})\c&H{color}&"
                payload = "{"+pos+"}"+label
            else:
                d = "m "+" ".join(map(str,points[:2]))+" l "+" ".join(map(str,points[2:]))
                payload = RF"{{\an7\pos(0,0)\p1\1a&HFF&\bord1\3c&H{color}&}}"+d
            f.write(f"Dialogue: {int(bool(label))},{stamp(k)},{stamp(k+1)},Line,,0,0,0,,{payload}\n")


def label(text):
    return ("drawtext=fontfile='C\\:/Windows/Fonts/segoeui.ttf':fontcolor=white:fontsize=24:"
            "x=(w-tw)/2:y=32:box=1:boxborderw=12:boxcolor=0x142125@0.9:text='"+text+"'")


overlay()
run("-i","play/frame-0958.tga","-q:v",1,views / "carried.jpg")
run("-start_number",710,"-framerate",60,"-i","play/frame-%04d.tga",
    "-vf","select='not(mod(n,20))',scale=240:-2,tile=6x3","-frames:v",1,"-q:v",1,views / "turn.jpg")
encode("play")
encode("slow","play",15)
for key in ("profile","crease","density","switch","contour","last"):
    encode(key)
encode("guides","switch",15,"ass=debug.ass,"+label("Выбор и расстояния до соседей").replace("y=32","y=h-65"))
for key in ("wide","control","medium","bridge","side","tip","tip45","tip60","wing","fold","group",
            "cluster","closest","before","after","overview","macro","m1","m40","m55","m62","m105"):
    run("-i",key+".png","-q:v",1,views / (key+".jpg"))
for key in ("flip","adjust"):
    for h in (1200,1600):
        args = [arg for mm in (43,38,34,30) for arg in ("-i",f"{key}{h}-{mm}.png")]
        run(*args,"-filter_complex","hstack=inputs=4,scale=1200:-2","-q:v",1,views / f"{key}{h}.jpg")
run("-i","pile.png","-q:v",1,views / "pile.jpg")
for h in (2400,1920,1200):
    args = [arg for mm in (52,44,41,39) for arg in ("-i",f"start{h}-{mm}.png")]
    run(*args,"-filter_complex","hstack=inputs=4,scale=1200:-2","-q:v",1,views / f"start{h}.jpg")
for width in (1206,1179,1080):
    run("-i",f"portrait{width}.png","-q:v",1,views / f"portrait{width}.jpg")
for key in ("macro","m1"):
    run("-i",key+".png","-vf","crop=100:100","-pix_fmt","rgb24","-f","rawvideo", key+".rgb")
for name in ("controls","instances","combined"):
    run("-f","rawvideo","-video_size","720x1280","-pixel_format","rgb24","-i","player/"+name+".rgb",
        "-vf","vflip","-frames:v",1,views / (name+".png"))
for n in (430,420,380,330,300,100,10,0):
    run("-i",f"left{n}.png","-vf",label(f"Диагностика    /    Осталось {n} из 430"),"-q:v",1,views / f"left{n}.jpg")
run("-i",views / "instances.png","-i",views / "combined.png","-filter_complex",
    "[0:v]"+label("RenderMeshInstanced")+"[a];[1:v]"+label("Объединённая сетка")+"[b];[a][b]hstack",
    "-q:v",1,views / "batches.jpg")
for key, files, scale in (("compare",("before","after"),600),
                          ("sequence",("macro","m1","m40","m55","m62","m105"),380)):
    args = [arg for name in files for arg in ("-i",name+".png")]
    run(*args,"-filter_complex",f"hstack=inputs={len(files)},scale={scale*len(files)}:-2","-q:v",1,
        views / (key+".jpg"))
print("RESULT",len(list(views.iterdir())),"files")
