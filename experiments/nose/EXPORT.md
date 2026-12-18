# А0.5 · Из Blender в Unity

[Принятая модель и анимация](README.md) · [Ресурсы Unity](../../Game/Assets/Blackheads/Face/) · [Тесты импорта](../../Game/Assets/Blackheads/Tests/EditMode/FaceScaleTests.cs)

## Что проверено на Windows

Unity **6000.3.31f1** (`52445af23368`), URP Forward 17.3.0, RTX 4060 Ti. Вверху принятые кадры А0.4 из Blender, внизу реальный импорт FBX в проект `Game/`. Камеры смотрят с расстояния 146 мм, объектив 90 мм, кадр 36 × 36 мм. Слева направо 0°, 45° и 60°.

![Сравнение Blender и Unity при одинаковом положении камер](views/unity-comparison.png)

| Проверка в Unity | Результат |
|---|---|
| Расстояние между узлами ScaleA и ScaleB в экземпляре FBX | **0,01000000 м** вдоль +X, допуск ±0,00001 м. Масштаб объекта 1 |
| Кожа в покое | 24 613 уникальных позиций, 24 740 вершин с разделением на швах UV, 48 638 треугольников |
| Переносица, кончик и правое на кадре крыло | У всех трёх точек проверены ID, глубина первой видимой поверхности, нормаль и UV. Wing осталась на +X |
| Пять карт | Все загружены как Texture2D с исходными размерами. SHA-256 файлов совпадают с PNG из Blender |
| Принудительный повторный импорт | Вершины, индексы, нормали и UV совпали поэлементно. Контрольные суммы шести файлов `.meta` модели и карт сохранились |
| Тесты | 9/9 FaceScaleTests входят в 28/28 EditMode. Ещё 27/27 PlayMode. Пропущенных тестов нет |

На обоих боковых кадрах контур слева расходится максимум на 2 пикселя из 1024. Для девяти видимых тёмных кончиков максимальная оценка смещения центра составила 0,79 пикселя у Wing при 60°. [Скрипт измерения](measure_views.py) ищет тёмные пиксели в окне 29 × 29 вокруг проекции каждого ориентира. Затенение и сглаживание влияют на оценку. Масштаб и ориентацию проверяет отдельно C# по данным модели.

В Unity чуть ярче блик на кончике, глубже тени у переносицы и холоднее тени в ноздрях. Для проверки использован стандартный URP Lit во временной сцене. Он не передаёт рассеяние света под кожей, микрорельеф и масляную плёнку материала Cycles. Воспроизведение материала и реакции на инструмент относится к дальнейшим задачам графики. Исходная анимация сохранена в Blender. На Mac и телефонах этот экспорт пока не проверялся.

### Проверка исходника и обратного импорта

Blender 5.2.6 LTS, Cycles и OptiX. Вверху показана принятая А0.4. В центре — повторная сборка из пустой сцены. Внизу показан FBX, открытый встроенным импортёром Blender. Для проверки формы возвращены материалы, свет и камеры из `nose.blend`. Во всех трёх рядах крыло с точкой находится справа при 0°. При 45° и 60° совпадают складка, просвет ноздрей и положение пробок.

![А0.4 и обратный импорт FBX при 0°, 45° и 60°](views/fbx-comparison.png)

| Проверка в Blender | Результат |
|---|---|
| `check_skin.py` и `check_scene.py` | Обе прошли на исходнике и на сборке с нуля |
| Экспорт одной сцены в две папки | Побайтно совпали FBX, JSON и 5 PNG |
| Независимая сборка через `build.py --face` | Повторились FBX, версия сетки и JSON. У свежего запекания Normal возможны отличия в последнем разряде 16-битного канала. В Face сохранены исходные PNG из Git |
| Обратный импорт FBX | 24 613 вершин кожи, 48 638 треугольников, совпал порядок индексов. Максимум отклонения 0,00001144 мм, UV 0,000000 пикселя, минимальное скалярное произведение нормалей 0,99999976 |
| Расстояние ScaleA → ScaleB в Blender | 0,010000001 м |
| Защита | Пустая сцена отклонена. При Tip = 0,7 экспорт остановился до записи |

## Что лежит в Face

- [Nose.fbx](../../Game/Assets/Blackheads/Face/Nose.fbx) содержит одну базовую поверхность `Nose_Game` и три отдельные сетки покоя `Plug_Bridge`, `Plug_Tip`, `Plug_Wing`. Они хранят линейный цвет вершин `Pigment`. В Blender при ручном импорте FBX укажите **Vertex Colors → Linear**. У пробок нет собственной UV-карты. Исходные эффекты, модификаторы полости, драйверы и ползунки остаются в [nose.blend](nose.blend).
- В FBX также переданы пустые узлы `Bridge`, `Tip`, `Wing` для сверки позиций и две служебные метки `ScaleA` и `ScaleB`. Нормали берите из [Anchors.json](../../Game/Assets/Blackheads/Face/Anchors.json). Поворот пустого узла в FBX не задаёт нормаль.
- [Maps](../../Game/Assets/Blackheads/Face/Maps/) содержит `Albedo.png` (sRGB), `Normal.png` (OpenGL +Y), `Surface.png` (R затенение, G шероховатость, B кривизна), `Zones.png` (R доступность от 0,5, G мягкость, B жирный блеск) по 2048² и `MicroHeight.png` 512² (Repeat, 12 повторов). Кроме Albedo все данные линейные. Маски уже упакованы в Zones. [Описание карт](README.md#карты).
- [NoseImporter.cs](../../Game/Assets/Blackheads/Face/Editor/NoseImporter.cs) задаёт параметры только для этой модели и пяти карт. Масштаб модели 1, единицы из файла, без оптимизации индексов, сварки и сжатия, импорт нормалей, расчёт касательных MikkTSpace. На этапе сверки карты без сжатия. Оптимизацию памяти проверяем отдельно на устройствах. Сохраняйте все парные `.meta`, в том числе `Face.meta`.
- [NosePreview.cs](../../Game/Assets/Blackheads/Face/Editor/NosePreview.cs) создаёт временную сцену редактора. Команда **Blackheads → Render imported nose** снимает три кадра TGA в `Game/Logs/A05/`. При обычном просмотре FBX карты не подключаются. Для сравнения используются Albedo, Normal, затенение и шероховатость из Surface, у пробок однотонный тёмный материал. Для мягких теней кадр усредняет 64 прохода Unity с четырёх направлений студийного света. Это режим съёмки для редактора. Измерять по нему скорость игры на телефоне нельзя. Сцена и материалы на диск не записываются.

### Контрольные значения

`Anchors.json` хранит координаты относительно головы. В Unity +X вправо при фронтальном виде, +Y вверх, −Z наружу. Blender (X, Y, Z) в миллиметрах → Unity (X, Z, Y) / 1000 в метрах. Для нормали только перестановка осей. Сырой правосторонний FBX содержит (−X, Z, Y) в метрах с учётом смены направления X при импорте Unity. Единица FBX равна 100 см. Не меняйте знак X вручную и не добавляйте коэффициент 0,001 в Unity.

| ID | Имя | Позиция в Unity, м | Единичная нормаль |
|---|---|---|---|
| 1 | Bridge | (0, 0.016, −0.01450221) | (0.055807, 0.337539, −0.939656) |
| 2 | Tip | (0, 0.001, −0.02284254) | (0.001024, −0.074055, −0.997254) |
| 3 | Wing | (0.012, 0, −0.01539424) | (0.458100, 0.409496, −0.788960) |

Размеры кожи по X, Y, Z около 142,477 × 125,111 × 52,672 мм. Версия `meshVersion` равна `geometry_sha256` базовой сетки. Она учитывает координаты и порядок индексов в Blender. Unity может разделять вершины вдоль UV-швов. Для будущих привязок нужны индексы после импорта в Unity. Координаты `uv` в JSON служат для сверки текстур. Привязок к треугольникам и логики жестов здесь нет.

```text
meshVersion   6a0678248be75dccf6f2476a7f2beb5336d1eb1083116bab636e120fe4002bda
Nose.fbx SHA  42426d40f48f55ce1d137ef77ecc5f5176ee94d209599a71b06918d92d55c2a9
```

## Ромчику · Б0.5 на Mac

1. После слияния А0.5 возьмите чистую рабочую копию с тем же SHA. Сохраните локальные изменения до проверки. Используйте существующий `Game/` и закройте его в редакторе. Убедитесь, что в `experiments/nose/` есть настоящий `nose.blend` и `Maps/`, а в `Game/Assets/Blackheads/Face/` присутствуют FBX, JSON, Maps и Editor.
2. Нужны Blender **5.2.6 LTS** со встроенным Python и NumPy, активированный Unity **6000.3.31f1** (`52445af23368`, Apple Silicon ARM64). Пакеты из `Game/Packages` включают URP 17.3.0 и Test Framework 1.6.0. Для первого получения пакетов нужна сеть. Сценарий использует Bash, `xmllint` и `shasum`. Запускайте в графическом сеансе Mac, без `-nographics`.
3. Откройте Terminal в корне репозитория и выполните команды ниже. Путь к Blender можно переопределить, например при установке в отдельную папку.

```sh
git status --short --branch
git rev-parse HEAD
export BLENDER="/Applications/Blender.app/Contents/MacOS/Blender"
export UNITY_EDITOR="/Applications/Unity/Hub/Editor/6000.3.31f1/Unity.app/Contents/MacOS/Unity"
bash experiments/nose/verify_mac.sh
```

[Сценарий](verify_mac.sh) печатает каталог `Game/Logs/A05-mac.XXXXXX`. Он проверяет исходник и FBX из Git, экспортирует дважды в отдельные каталоги, заново строит нос в `build/`, проверяет сборку и её экспорт. Далее он запускает EditMode в существующем проекте с ресурсами из Git и запрашивает три кадра Unity. На Mac используется CPU для Cycles. Оригинальные карты, сетка и `.blend` не перезаписываются.

### Что передать Исе

- SHA коммита, версии Mac, Blender и Unity. При успехе в журнале есть `PASS` для кожи, независимых пор и обратного импорта. Сравните `meshVersion`, три ID, позиции и нормали. При отличии версии остановите перенос привязок, сохраните оба JSON и журналы. Расхождение в двоичной упаковке на разных ОС проверяйте отдельно по сетке, UV и результатам тестов.
- Приложите `FaceScaleTests.xml` и `tests.log`. Ожидаются 9 успешных случаев, 0 ошибок, между метками **0,010000 м ± 0,000010 м**, направление от A к B вдоль +X. Проверяются размеры, ориентация, UV, нормали, первая видимая поверхность, совпадение пяти карт с исходниками и повторный импорт с теми же индексами и вершинами. Три пробки не входят в 48 638 треугольников кожи.
- Приложите `unity-comparison.png` с четырьмя рядами (эталон, новая сборка Mac, FBX в Blender, FBX в Unity). При различиях с новым `Anchors.json` сценарий напечатает разницу и завершится с ошибкой. Пришлите также `preview.log`, `views.log` и результат `git status --short -- Game`. Сравните профиль под 60°, просвет обеих ноздрей, складку и положение Wing. Если замер помечен `unresolved`, проверьте видимость точки на кадре. Укажите первый шаг расхождения. Не выравнивайте модель вручную, не меняйте патч редактора или настройки проекта.

### Как повторить отдельный шаг

Для восстановления ресурсов из принятого исходника используйте [export_face.py](export_face.py). По умолчанию он обновит только FBX, JSON и пять PNG в Face. С `-- --face Game/Logs/A05/check` он пишет в указанную папку. Для обычной проверки Mac достаточно сценария выше.

```sh
"$BLENDER" -b --factory-startup --python-exit-code 1 experiments/nose/nose.blend -P experiments/nose/export_face.py
"$BLENDER" -b --factory-startup --python-exit-code 1 experiments/nose/nose.blend -P experiments/nose/check_export.py -- --views Game/Logs/A05
"$BLENDER" -b --factory-startup --python-exit-code 1 -P experiments/nose/build.py -- --output Game/Logs/A05/build --face Game/Logs/A05/rebuilt
"$UNITY_EDITOR" -batchmode -projectPath "$PWD/Game" -runTests -testPlatform EditMode -testFilter Blackheads.Tests.FaceScaleTests -testResults "$PWD/Game/Logs/A05/FaceScaleTests.xml" -logFile "$PWD/Game/Logs/A05/tests.log"
"$UNITY_EDITOR" -batchmode -projectPath "$PWD/Game" -quit -executeMethod Blackheads.Face.Editor.NosePreview.Render -logFile "$PWD/Game/Logs/A05/preview.log"
"$BLENDER" -b --factory-startup --python-exit-code 1 -P experiments/nose/review_export.py -- --rebuilt Game/Logs/A05/build --unity
"$BLENDER" -b --factory-startup --python-exit-code 1 experiments/nose/nose.blend -P experiments/nose/measure_views.py
```

Не ставьте `-quit` в команду с `-runTests`. При отсутствии XML проверка не подтверждена.

## Повторить проверку на Windows

Закройте редактор для `Game/`. В PowerShell из корня проекта на ПК Исы укажите полный путь к установленному редактору. Первая команда Blender проверяет исходник и уже сохранённые ресурсы без повторного запекания.

```powershell
$blender = 'D:\apps\Blender 5.2\blender.exe'
$editor = 'D:\apps\Unity\6000.3.31f1\Editor\Unity.exe'
$cli = "$env:LOCALAPPDATA\Packages\UnityTechnologies.UnityHub_2vrhnee42bhxm\LocalCache\Local\Unity\bin\unity.exe"
$logs = (New-Item -ItemType Directory -Force Game/Logs/A05).FullName
& $blender -b --factory-startup --python-exit-code 1 experiments/nose/nose.blend -P experiments/nose/check_skin.py -P experiments/nose/check_scene.py -P experiments/nose/check_export.py
if ($LASTEXITCODE) { throw 'Blender' }
& $cli test ./Game --mode EditMode --filter Blackheads.Tests.FaceScaleTests --editor-path $editor --output "$logs/FaceScaleTests.xml" -- -logFile "$logs/FaceScaleTests.log"
if ($LASTEXITCODE) { throw 'FaceScaleTests' }
& $cli run ./Game --editor-path $editor --log-file "$logs/preview.log" --no-tail -- -executeMethod Blackheads.Face.Editor.NosePreview.Render
if ($LASTEXITCODE) { throw 'NosePreview' }
& $blender -b --factory-startup --python-exit-code 1 -P experiments/nose/review_export.py -- --unity
if ($LASTEXITCODE) { throw 'Comparison' }
& $blender -b --factory-startup --python-exit-code 1 experiments/nose/nose.blend -P experiments/nose/measure_views.py
```

Сравнение двух рядов сохранится в `Game/Logs/A05/unity-comparison.png`. Для установки Unity CLI из другого источника замените `$cli` на путь к его исполняемому файлу.
