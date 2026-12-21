"""Blender VSE. Assemble unretouched Unity captures and a measured Wing section."""
from pathlib import Path
import struct
import sys
import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
CACHE = ROOT/"Game/Logs/A21"
VIEWS = HERE/"views"
sys.dont_write_bytecode = True
sys.path.insert(0,str(HERE.parent/"deform"))
from render import canvas, render


def sections():
    with (ROOT/"Game/Assets/Blackheads/Face/Tissue/Sheet.bytes").open("rb") as f:
        _, n, m, *_ = struct.unpack("<4siii2f", f.read(24))
        f.seek(56*n, 1)
        triangles = np.fromfile(f, "<u2", 3*m).reshape(-1, 3)
    with (CACHE/"nose.bin").open("rb") as f:
        size, = struct.unpack("<i", f.read(4))
        skin = np.fromfile(f, "<f4", 3*size).reshape(-1, 3)*1000
        face = np.fromfile(f, "<i4").reshape(-1, 3)
    frames = np.memmap(CACHE/"3-00-60.bin", dtype="<f4", mode="r").reshape(-1, 7+3*n)
    # Fixed, equally scaled axes through Wing, independent of the tissue solver.
    origin = frames[0, 1:4]*1000
    normal = np.array((.45809954,.40949556,-.78896022))
    right = np.cross(normal, (0,1,0))
    right /= np.linalg.norm(right)
    axes = np.stack((right,normal,np.cross(right,normal)), axis=1)
    w, h = 800, 316
    def draw(p, index, color):
        v = (p-origin) @ axes
        mask = v[:,2][index] > 0
        q = v[index[mask.any(axis=1) & ~mask.all(axis=1)]]
        a = q.reshape(-1,3)
        b = np.roll(q,-1,axis=1).reshape(-1,3)
        cut = (a[:,2] > 0) != (b[:,2] > 0)
        a,b = a[cut],b[cut]
        segment = (a+(b-a)*a[:,2:]/(a[:,2:]-b[:,2:]))[:,:2].reshape(-1,2,2)
        for start,end in segment*32+(400,82):
            x,y = np.linspace(start,end,2+int(2*np.linalg.norm(end-start))).T.round().astype(int)
            keep = (x > 0)&(x < w-1)&(y > 0)&(y < h-1)
            for i,j in ((0,0),(0,1),(1,0)):
                pix[y[keep]+j,x[keep]+i] = color
    pix = np.zeros((h,w,3), np.uint8)
    pix[:] = (17,30,44)
    pix[18:23,30:62] = (251,180,125)
    draw(skin,face,(251,165,116))
    background = pix.copy()
    for i, frame in enumerate(frames[:174]):
        pix = background.copy()
        draw(frame[7:].reshape(-1,3)*1000,triangles,(235,244,251))
        with (CACHE/f"plot-{i+1:04d}.tga").open("wb") as file:
            file.write(struct.pack("<BBB9xHHBB",0,0,2,w,h,24,0))
            file.write(pix[:,:,::-1].tobytes())


def still(name, names, columns, side=512):
    rows = len(names)//columns
    w, h = columns*(side+4)-4, rows*(side+52)
    label,_ = canvas(scene,w,h,1)
    for i,(path,title) in enumerate(names):
        x,y = i%columns*(side+4)+side/2,i//columns*(side+52)
        label(title,x,y+26,i+1,28,accent=i < columns)
        strip = scene.sequence_editor.strips.new_image(path.name,str(path),i+2,1)
        strip.transform.scale_x = strip.transform.scale_y = side/strip.elements[0].orig_width
        strip.transform.offset_x = x-w/2
        strip.transform.offset_y = h/2-y-52-side/2
    scene.render.image_settings.media_type = "IMAGE"
    scene.render.image_settings.file_format = "PNG"
    scene.frame_set(1)
    render(scene,VIEWS/name)


def movie(name,fps,profile=False):
    switch = name == "switch.mp4"
    count = 174 if profile else 150 if switch else 609
    w,h = 800,1220 if profile else 872
    label,_ = canvas(scene,w,h,count)
    scene.render.fps = fps
    strips = scene.sequence_editor.strips
    def add(prefix,channel,y):
        clip = strips.new_image(prefix,str(CACHE/f"{prefix}-0001.tga"),channel,1)
        for i in range(2,count+1):
            clip.elements.append(f"{prefix}-{i:04d}.tga")
        clip.duration = count
        clip.transform.offset_y = h/2-y
    if profile:
        add("profile",2,460)
        add("plot",3,1062)
        label("Wing    /    Профиль    ·    ×0,5",400,30,1,30,True)
        label("Сечение через ID 3    ·    кожа и четыре слоя",400,882,2,24)
        label("1 мм",98,1198,3,18,True)
    else:
        add("switch" if switch else "take",2,472)
        label("А2.1",76,36,1,25,True)
        label("×0,4" if fps == 24 else "×1",735,36,2,25,True)
        phases = [(1,"Петля"),(43,"Салфетка   ·   Bridge"),(116,"Мазок   ·   Tip"),
                  (178,"Мазок   ·   Wing"),(222,"У складки"),(271,"Отрыв"),
                  (334,"Подъём"),(368,"Переворот"),(470,"Осмотр"),(count+1,"")]
        if switch:
            phases = [(1,"Петля"),(24,"Салфетка"),(76,"Петля"),(99,"Салфетка"),
                      (122,"Камера"),(126,"Петля"),(count+1,"")]
        for (start,title),(end,_) in zip(phases,phases[1:]):
            label(title,400,36,3,29,start=start,duration=end-start)
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    render(scene,VIEWS/name,movie=True)
    scene.sequence_editor_clear()
    result = scene.sequence_editor_create().strips.new_movie("Proof",str(VIEWS/name),1,1)
    assert result.duration == count and abs(result.fps-fps)<.001
    print("RESULT",name,count,fps,flush=True)


VIEWS.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.resolution_percentage = 100
angles = (0,45,60)
still("compare.png",[(folder/f"{prefix}-{a:02d}.png",f"{app}    /    {a}°")
    for folder,prefix,app in ((HERE.parent/"material/views","fabric","Blender"),
                              (CACHE,"unity","Unity")) for a in angles],3)
still("contact.png",[(CACHE/f"contact-{i}-{a:02d}.png",f"{name}    /    {a}°")
    for i,name in enumerate(("Bridge","Tip","Wing"),1) for a in angles],3)
still("edge.png",[(CACHE/f"section-{i}-00.png",name)
    for i,name in enumerate(("Bridge","Tip","Wing"),1)],3)
still("wing.png",[(CACHE/f"fold-{k}.png",title) for k,title in
    ((165,"Wing    /    к складке"),(186,"Wing    /    над складкой"))],2,700)
still("anchor.png",[(CACHE/f"{prefix}-{k}.png",title if prefix=="phase" else "Со стороны ткани")
    for prefix in ("phase","ink") for k,title in ((148,"Мазок"),(312,"Подъём"),(492,"Осмотр"))],3)
if "--stills" not in sys.argv:
    movie("switch.mp4",30)
if "--stills" not in sys.argv and "--switch" not in sys.argv:
    sections()
    movie("wing.mp4",30,True)
    movie("stroke.mp4",60)
    movie("slow.mp4",24)
