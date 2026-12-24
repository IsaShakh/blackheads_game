"""Review plates. Only uniform scaling, cropping and captions on source frames."""
from pathlib import Path
import json
import sys
import cv2
from PIL import Image, ImageDraw, ImageFont, ImageOps

ROOT = Path(__file__).resolve().parent
HEAD = ROOT.parent/'head/views/portrait/large'
PAPER, INK, RUST = '#f8f6f1', '#1d302d', '#a34325'
M, GAP = 48, 16


def read(key):
    path = (ROOT/key).with_suffix('.png')
    if key in ['before/front', 'before/left90']:
        path = HEAD/path.name
    with Image.open(path) as im:
        return im.convert('RGB')


def label(draw, pos, s, size=25, color=INK, bold=True, anchor='lt'):
    font = ImageFont.truetype('segoeuib.ttf' if bold else 'segoeui.ttf', size)
    draw.text(pos, s, fill=color, font=font, anchor=anchor)


class Plate:
    def __init__(self, number, title, caption, cols, rows, w, h):
        self.w, self.h = w, h
        width = 2*M+cols*(w+GAP)-GAP
        height = 172+rows*(h+68)+28
        self.img = Image.new('RGB', (width, height), PAPER)
        self.draw = d = ImageDraw.Draw(self.img)
        label(d, (M, 30), 'BLACKHEADS     /     ОБРАЗ 02     /     А4.1.4', 22, RUST)
        label(d, (width-M, 30), number, 22, RUST, anchor='rt')
        label(d, (M, 72), title, 44)
        label(d, (M, height-60), caption, 23, bold=False)

    def put(self, col, row, im, caption='', crop=False):
        x, y = M+col*(self.w+GAP), 178+row*(self.h+68)
        if isinstance(im, str):
            im = read(im)
        if crop:
            assert im.width >= self.w and im.height >= self.h
            left, top = (im.width-self.w)//2, (im.height-self.h)//2
            im = im.crop((left, top, left+self.w, top+self.h))
        elif im.size != (self.w, self.h):
            im = ImageOps.fit(im, (self.w, self.h), Image.Resampling.LANCZOS)
        self.img.paste(im, (x, y))
        label(self.draw, (x, y-35), caption, 23, RUST if 'А4.1.4' in caption else INK)

    def save(self, name):
        self.img.save(ROOT/(name+'.png'), compress_level=6)
        print(name, self.img.size)


def identity():
    plate = Plate('01   /   ПОРТРЕТ', 'Сходство и положение блика на скуле',
                  'Масштаб по линии глаз и подбородку. Для двух версий модели свет, камера и экспозиция совпадают.',
                  3, 3, 540, 666)
    rows = [('front', 'front', (558, 590, 1168, 1448), (373.9, 409.9, 821.6, 940)),
            ('three-quarter', 'aligned', (585, 590, 1165, 1448), (378.3, 410.8, 818.7, 940)),
            ('profile', 'left90', (526, 567, 1121, 1448), (379.04, 413.91, 798.32, 940))]
    for row, (original, key, ref, model) in enumerate(rows):
        for col, (name, title) in enumerate([('../concept/'+original, 'Утверждённый образ'),
                                             ('before/'+key, 'А4.1.2   /   94bc456'),
                                             ('views/'+key, 'А4.1.4   /   кожа')]):
            im = read(name)
            cx, eye, chin, height = model if col else ref
            scale = im.height/height
            step = (chin-eye)*scale/311
            left, top = cx*scale-270*step, eye*scale-306*step
            im = im.resize((540, 666), Image.Resampling.LANCZOS,
                           box=(left, top, left+540*step, top+666*step))
            plate.put(col, row, im, title)
    plate.save('identity')
    plate = Plate('02   /   СТУДИЯ', 'Обе стороны при портретном свете',
                  'Камеры А4.1.2. По строкам две съёмки одной геометрии. Полные PNG имеют размер 2160 × 2700.',
                  5, 2, 396, 495)
    for row, version in enumerate(['before', 'views']):
        for col, (key, angle) in enumerate(zip(['right90', 'right45', 'front', 'left45', 'left90'],
                                               ['−90°', '−45°', '0°', '+45°', '+90°'])):
            plate.put(col, row, version+'/'+key, ['А4.1.2', 'А4.1.4'][row]+'    /    '+angle)
    plate.save('studio')


def macro():
    plate = Plate('03   /   МАКРО', 'Чистая кожа носа в свете А2.3',
                  'Фрагменты 1∶1 из поля 7,6 мм. Cycles, четыре диска. Слева сетка и пять карт носа без игровых целей.',
                  3, 4, 626, 440)
    for row, (key, title) in enumerate([('tip', 'Кончик'), ('bridge', 'Переносица'),
                                         ('wingR', 'Правое крыло'), ('wingL', 'Левое крыло')]):
        for col, (path, tag) in enumerate([('a23', 'А2.3'), ('before', 'А4.1.2'), ('views', 'А4.1.4')]):
            plate.put(col, row, path+'/'+key, title+'    /    '+tag, True)
    plate.save('nose')
    plate = Plate('04   /   МАКРО', 'От складки к краю каждой щеки',
                  'Фрагменты 1∶1. Горизонтальное поле исходных кадров 7,6 мм. Стороны указаны по персонажу.',
                  4, 4, 474, 413)
    for row, (key, title) in enumerate([('fold', 'Складка'), ('join', 'Переход'),
                                         ('cheek', 'Центр'), ('side', 'Край')]):
        for col, (side, path) in enumerate([('R', 'before'), ('R', 'views'), ('L', 'before'), ('L', 'views')]):
            label = ('Справа' if side == 'R' else 'Слева')+'    /    '+title+'    /    '
            plate.put(col, row, path+'/'+key+side, label+('А4.1.2' if col%2 == 0 else 'А4.1.4'), True)
    plate.save('cheeks')


def close():
    for name, head, subtitle, keys in [
            ('close', '05   /   НЕЙТРАЛЬНЫЙ СВЕТ', 'Веки, лоб и нижняя треть лица',
             [('underR', 'Правый глаз'), ('underL', 'Левый глаз'), ('forehead', 'Лоб'),
              ('lining', 'Ноздри'), ('lips', 'Губы'), ('chin', 'Подбородок')]),
            ('light', '06   /   ПЕРЕХОДЫ', 'Складка и скуловой объём',
             [('pathR', 'Справа'), ('pathL', 'Слева'), ('malarR', 'Правая скула'),
              ('malarL', 'Левая скула'), ('rakeR-pathR', 'Свет справа'), ('rakeL-pathL', 'Свет слева')])]:
        caption = ('Край века, слизистая и красная кайма исключены из рисунка фоновых пор.' if name == 'close'
                   else 'Первые два ряда сняты при нейтральном свете. В нижнем ряду основной источник скользит вдоль щеки.')
        plate = Plate(head, subtitle, caption, 4, 3, 468, 468)
        for i, (key, title) in enumerate(keys):
            for j, path in enumerate(['before', 'views']):
                plate.put(2*(i%2)+j, i//2, path+'/'+key, title+'   /   '+('А4.1.4' if j else 'А4.1.2'))
        plate.save(name)


def layers():
    plate = Plate('07   /   МАТЕРИАЛ', 'Что определяет вид кожи',
                  'Одна камера и поле 50 мм. Изолированные отражения показаны на чёрной основе с поправкой +2 EV.',
                  3, 2, 550, 550)
    for i, (key, title) in enumerate([('base', 'Цвет без света'), ('height', 'Высота рельефа'),
                                      ('roughness', 'Шероховатость'), ('broad', 'Широкий блик'),
                                      ('narrow', 'Узкий блик'), ('final', 'Итог')]):
        plate.put(i%3, i//3, 'layers/'+key, title)
    plate.save('components')
    plate = Plate('08   /   ПОЛЯ ВЛИЯНИЯ', 'Исходные атрибуты на поверхности головы',
                  'Цветные кадры показывают каналы RGB, серые — отдельные значения. Поля материала не задают доступность целей.',
                  4, 3, 465, 465)
    rows = [('Region', 'Нос · левая · правая щека'), ('RegionA', 'Лоб'), ('Lower', 'Межбровье · подбородок · челюсть'),
            ('neck', 'Шея'), ('Follicle', 'Радиус · глубина · плотность'), ('FollicleA', 'Микрорельеф'),
            ('Film', 'Широкий · жирность · шероховатость'), ('FilmA', 'Мягкость'), ('Margin', 'Ноздри · края век · губы'),
            ('protected', 'Под крыльями'), ('MarginA', 'Обычная кожа'), ('scatter', 'Масштаб рассеяния')]
    for i, (key, title) in enumerate(rows):
        plate.put(i%4, i//4, 'layers/'+key, title)
    plate.save('zones')


def profiles():
    fields = json.loads((ROOT/'audit.json').read_text(encoding='utf8'))
    measurements = json.loads((ROOT/'measurements.json').read_text(encoding='utf8'))
    plate = Plate('10   /   ИЗМЕРЕНИЯ', 'Как меняются поры и блик от крыла к щеке',
                  'Вверху доля площади с углублением > 6 мкм в поле 7,6 мм. Внизу значения на Z = 4 мм по мере удаления от оси, мм.',
                  5, 3, 346, 344)
    for row, side in enumerate(['R', 'L']):
        for col, (key, spot) in enumerate([('wing', 'Крыло'), ('fold', 'Складка'), ('join', 'Переход'),
                                           ('cheek', 'Центр'), ('side', 'Край')]):
            key += side
            area = str(measurements[key]['area_percent']).replace('.', ',')
            caption = ['Правая', 'Левая'][row]+'   /   '+spot+'    '+area+' %'
            plate.put(col, row, 'layers/pits/'+key, caption)
    d = plate.draw
    names = [('Радиус', 1, '#166358'), ('Глубина', 2, '#c35e31'), ('Жирность', 6, '#5f568b'),
             ('Широкий блик', 5, '#a7365c')]
    for j, (name, _, color) in enumerate(names):
        x = M+j*324
        d.line((x, 992, x+40, 992), fill=color, width=5)
        label(d, (x+53, 981), name, color=color, size=23)
    for j, side in enumerate(['right', 'left']):
        x = M+60+915*j
        y = 1062
        label(d, (x, y-38), ['Правая сторона', 'Левая сторона'][j], 22)
        for i in [0, .5, 1]:
            v = y+252*(1-i)
            d.line((x, v, x+788, v), fill='#c4cbc6', width=2)
            label(d, (x-12, v), str(i).replace('.', ','), 21, anchor='rm')
        for mm in [0, 8, 16, 24, 32, 40, 48, 56]:
            label(d, (x+788*mm/56, y+265), str(mm), 21, anchor='mt')
        for _, k, color in names:
            pts = [(x+788*p[0]/56, y+252*(1-p[k])) for p in fields['profiles'][side]]
            d.line(pts, fill=color, width=5, joint='curve')
    plate.save('profiles')


def cheek():
    from measure import alignment
    report = json.loads((ROOT/'measurements.json').read_text(encoding='utf8'))
    plate = Plate('11   /   ТРИ ЧЕТВЕРТИ', 'Положение света на левой скуле',
                  'Рамка ограничивает участок оценки. Круг отмечает центр самых светлых 10 % после размытия. Свет оригинала известен лишь по изображению.',
                  3, 2, 510, 420)
    for col, (key, title) in enumerate([('../concept/three-quarter', 'Оригинал'), ('before/aligned', 'А4.1.2'),
                                        ('views/aligned', 'А4.1.4')]):
        im = read(key)
        cx, cy, span = alignment(key, im.height)
        scale = span/575
        left, top = cx-230*scale, cy-100*scale
        im = im.resize((510, 420), Image.Resampling.LANCZOS, box=(left, top, left+510*scale, top+420*scale))
        plate.put(col, 0, im, title)
        x, y = report['bright_centroid_px'][key]
        d = ImageDraw.Draw(im)
        u, v = x-355, y-490
        d.rectangle((138, 163, 368, 292), outline=INK, width=2)
        d.ellipse((u-9, v-9, u+9, v+9), outline=INK, width=3)
        plate.put(col, 1, im, f'X  {x:.1f}     Y  {y:.1f}   px'.replace('.', ','))
    plate.save('glint')


def revision():
    # Keep a strip of the earlier probe. It is an input for this comparison,
    # like the original portrait and concept, never generated by "review".
    w, h = 445, 364
    shots = [('wingR', 'Правое крыло', 208, 154), ('bridge', 'Переносица', 0, 159),
             ('zoom', 'Кончик · кадр 120', 151, 148), ('malarL', 'Левая скула', 248, 258)]

    def samples(folder):
        clip = cv2.VideoCapture(str(folder/'zoom.mp4'))
        clip.set(cv2.CAP_PROP_POS_FRAMES, 120)
        ok, data = clip.read()
        clip.release()
        assert ok
        strip = Image.new('RGB', (4*w, h))
        for i, (name, _, x, y) in enumerate(shots):
            im = (Image.fromarray(cv2.cvtColor(data, cv2.COLOR_BGR2RGB)) if name == 'zoom'
                  else read(folder/'views'/name))
            strip.paste(im.crop((x, y, x+w, y+h)), (w*i, 0))
        return strip

    if 'save-probe' in sys.argv:
        samples(ROOT/'cache/candidate4').save(ROOT/'probe.png')
        return
    plate = Plate('12   /   ПОВТОРНАЯ ПРОВЕРКА', 'Как изменились края пор внутри блика',
                  'Масштаб 100 %. Один свет и положение камеры в каждой паре. На скуле усилен микрорельеф, на носу ослаблено отражение внутри лунок.',
                  4, 2, w, h)
    for row, strip in enumerate([read('probe'), samples(ROOT)]):
        assert strip.size == (4*w, h)
        for i, (_, title, _, _) in enumerate(shots):
            plate.put(i, row, strip.crop((w*i, 0, w*i+w, h)), title+'    /    '+['Проба 4', 'Итог'][row])
    plate.save('revision')


def motion():
    plate = Plate('09   /   В ДВИЖЕНИИ', 'Поворот, приближение и проходы к щекам',
                  'Кадры декодированы из четырёх MP4. Нижние ряды показывают проходы с неизменной шириной поля 21,6 мм.',
                  5, 4, 360, 340)
    for row, (key, title) in enumerate([('turn', 'Поворот'), ('zoom', 'Наезд'), ('right', 'Справа'), ('left', 'Слева')]):
        video = cv2.VideoCapture(str(ROOT/(key+'.mp4')))
        last = int(video.get(cv2.CAP_PROP_FRAME_COUNT))-1
        for col in range(5):
            frame = last*col//4
            video.set(cv2.CAP_PROP_POS_FRAMES, frame)
            ok, data = video.read()
            assert ok
            im = Image.fromarray(cv2.cvtColor(data, cv2.COLOR_BGR2RGB))
            plate.put(col, row, im, title+'    /    '+str(frame))
        video.release()
    plate.save('movement')


if __name__ == '__main__':
    for section in [identity, macro, close, layers, motion, profiles, cheek, revision]:
        if not sys.argv[1:] or section.__name__ in sys.argv[1:]:
            section()
