# А4.1.1 · Портреты варианта №2

Портреты получены встроенным `imagegen`. Для первого этапа сохранены [отдельные запросы](variants/prompts.md). Исходный лист №2 задаёт черты лица, а виды носа — его форму и фактуру. Числа в запросах описывают желаемые ракурсы и композицию. Для повторной визуальной проверки использовать сохранённые PNG.

## Анфас, три четверти и первый профиль

В общий запрос на место `[VIEW]` вставляется текст нужного ракурса. Входные изображения перечислены в порядке подачи.

```text
Use case: identity-preserve. An exact continuous character turnaround for the sculptor of an original game. Output one single photographic portrait, vertical 3:4 aspect at highest detail. The fictional woman aged 28 in input 1 (the two portraits are one and the SAME woman) is the locked character, and the sole identity reference. Keep her exact face and anatomy. Preserve natural asymmetry, distinctive dark brown almond eyes with low upper lid folds, brows, high and broad lateral cheekbones, full cheek surface, softly tapered jaw and short rounded narrow chin, mouth width and full soft lips gently closed. Hair center-parted, straight black, tied back as the same low ponytail behind her ears, both cheeks clear. Calm neutral resting expression. Charcoal crew-neck T-shirt. No makeup, jewelry or accessories.
[VIEW]
Other inputs show the already approved sculpted nose for anatomy and surface consistency. Retain the precise nose on the woman in input 1. Gently straight bridge flowing into a rounded projecting tip, two softly rounded substantial wings, arched oval nostril contours and shallow columella. Keep the nose width and projection, avoid pinching, sharpening, enlarging or a turned-up point. Continuous soft shallow alar creases flowing into the cheeks.
Match the input 1 studio EXACTLY. Neutral medium-light plain grey backdrop. Large diffuse key from above camera left, soft fill, soft light on the cheek, small highlight on the tip of the nose. Same peach toned realistic skin with fine pores visible, subtle color variation, warm pink on nose and cheeks. Life-like natural tiny hairs. Real skin without retouching or extra pigmentation. Crisp anatomical detail at the same focus across the whole face, eye-level 100 mm portrait lens, no foreshortening. Keep head upright, no tilt. Same physical camera distance and head scale as input 1, eyes at 41% height, lower border of nose at 59%, lip seam at 67%, bottom of chin at 82%, top of hair at 1%. One head only including hairline, full chin, neck and collar. No text, numbers, border, inset or watermark. No additional panels.
```

### [Анфас](front.png)

[выбранный вариант](variants/02.png) → [skin-00.png](../../views/skin-00.png) → [nose-00.png](../../views/nose-00.png)

```text
Extract and faithfully reproduce only the LEFT portrait of input 1 as a standalone high resolution front view. Exactly straight-on with both ears visible, nose centered, eyes facing the camera, same skull width, eye spacing, mouth and facial proportions as the original. Remove the numeral, keep the full shape of the face precisely.
```

### [Три четверти](three-quarter.png)

[выбранный вариант](variants/02.png) → [skin-45.png](../../views/skin-45.png) → [nose-45.png](../../views/nose-45.png) → [nose-60.png](../../views/nose-60.png)

```text
Extract and faithfully reproduce only the RIGHT portrait of input 1 as a standalone high resolution portrait in three-quarter view. Nose points toward the LEFT edge of the frame. Both eyes fully visible, one ear clearly seen at picture right, eyes follow head. Match the exact yaw and proportions of the right-hand portrait and keep enough margin in front of her nose.
```

### Первый профиль для уточнения силуэта

[выбранный вариант](variants/02.png) → [nose-60.png](../../views/nose-60.png) → [skin-45.png](../../views/skin-45.png) → [nose-45.png](../../views/nose-45.png)

```text
Now rotate the woman on the right of input 1 into a true strict 90-degree LEFT-facing lateral profile. Show her LEFT cheek and ear as in the right portrait. Exactly one eye, one eyebrow, one nostril and one ear visible. The far side is entirely hidden. Eye gaze directly horizontal toward left edge. Keep hairline, jaw, ear, chin, lips and skull consistent. Render complete clear uninterrupted silhouette from forehead through softly recessed nose root, bridge, tip, philtrum, lips and chin. Soft natural slope at bridge and rounded projecting tip, as in the oblique anatomical references. A natural amount of space in front of nose at left edge, ponytail may continue through right edge.
```

## [Профиль для приёмки](profile.png)

[Анфас](front.png) → [три четверти](three-quarter.png) → первый профиль → [форма 60°](../../views/nose-60.png) → [кожа 45°](../../views/skin-45.png)

```text
Use case: identity-preserve. Photorealistic 3D sculptor's reference portrait. Cameras 1 (front) and 2 (three-quarter) are identity and scale locks of the SAME original woman. Image 3 is an early profile of her for head shape and how the hair ties. Images 4 and 5 are her approved nose at 60° and 45°, respectively. Render a single new 3:4 portrait of the exact same woman at the SAME magnification, light and apparent head height as image 1 and image 2.
Correct the profile in image 3. Strict exact 90° lateral profile facing the LEFT edge of frame, her left ear and cheek visible. Only ONE set of eyelashes and ONE eyebrow. The small tufts of lashes and hairs jutting from the far side of the nose root or glabella in image 3 must be completely removed. Absolutely clean smooth uninterrupted outer silhouette along the brow ridge, nasal bridge and tip against the grey backdrop. All visible lashes must be clearly INSIDE the silhouette and attached to the near eye. The back of the skull can extend outside the right frame to make room for a larger scale.
Very important: photograph almost orthographically at eye level. Use the same tight framing as image 1: the vertical distance from pupil to chin is 40% of the entire image height. Match eye center at 41% height, bottom of nostril at 58%, lip seam at 66%, bottom of chin at 81%. The hair grazes the top edge of the frame. Tighter crop than image 3. Her shoulders in a charcoal crew-neck T-shirt appear only in the lowest 12%. The low ponytail continues out of the picture on the right. Head held perfectly level, upright, gaze level, expression at rest, lips closed without tension. Dark straight center parted hair swept back away from ears and cheeks, low black tie. No accessories, no earrings.
Keep her exact natural nose. Rounded moderately projecting nasal tip, gently defined bridge, fleshy softly rounded wings with a slim low arched nostril and shallow crease. No sharpened or upturned nose. Preserve lip fullness with rounded, slightly projecting upper lip, a softly rounded chin, smooth cheek plane, high outside cheekbone, hooded almond eye and straight dark brow. Match the color, lighting, real fine skin grain, warm peach skin, gentle pink warmth near nose wings and soft highlights in images 1 and 2. Soft neutral studio light from above camera left, plain neutral medium-light grey background. No beauty filter, no makeup. No type, guides, borders, extra heads or panels.
```

## Дополнительный поворот для сравнения носа

### Первый проход

[Три четверти](three-quarter.png) → [анфас](front.png) → [форма 60°](../../views/nose-60.png) → [кожа 45°](../../views/skin-45.png)

```text
Use case: identity-preserve. Image 1 is the exact photo to adjust for a sculptor's reference. Keep every detail of this original fictional adult woman, her face, hairline, eye shape, soft high cheekbones, lips, chin, hair, T-shirt, framing, magnification, lighting, backdrop and bare realistic skin. Image 2 shows the same character for facial consistency. Only change the camera angle slightly, orbit the camera about 15 degrees further around her toward her visible ear so we see her in a more pronounced three-quarter view. Her nose still points toward the left edge, far eye still clearly shows part of the iris. The distant cheek now meets the projecting tip of her nose. The nose tip should JUST touch the grey background at the silhouette, around 10 pixels beyond the far cheek. We must still see a strip of far cheek behind her nose bridge. Preserve the anatomical shape and distinctive rounded tip, arching nostril and volume of the wing. Image 3 is the literal target nose angle and geometry in grey clay, its DIRECTION and overlap with cheek should be matched closely. Image 4 illustrates the same skin material. Keep the same warm peach colour with a fine natural grain, calm closed lips, neutral expression and gaze following her face. The near pupil is at 41% height of canvas, mouth at 66%, chin at 81%. Output one single full-size 3:4 portrait, very detailed photorealism. No text, graphics, other people, split views, jewelry or makeup.
```

### [Уточнение положения кончика относительно щеки](nose-turn.png)

Первый проход → [форма 60°](../../views/nose-60.png) → [кожа 60°](../../views/skin-60.png) → [анфас](front.png)

```text
Use case: identity-preserve. Keep this portrait of the original fictional adult woman in image 1 exactly as is except for a subtle camera rotation. We need one shot matching the angle of her 3D nose in images 2 and 3. Image 4 shows the same person in front view to lock her identity.
Rotate the head in image 1 a further 6 to 8 degrees toward frame LEFT. The MOST IMPORTANT correction: at the tip of the nose the contour must now just cross the far cheek onto grey. The rounded tip of her nose MUST break out into the grey background by a very small amount. There should be NO cheek behind the extreme point of her nose. The far cheek is still very visible ABOVE the nasal tip and below it. Keep most of the far eye visible. Both eyes in frame. Keep her beautiful naturally rounded projected tip, the low arched nostril and distinct round wing. Match grey silhouette and orientation as exactly as possible to images 2 and 3. The 60-degree grey sculpt is the anatomical authority. Don't narrow, extend or sharpen her nose. Change the viewing angle.
Retain exactly the head scale and level camera of image 1 with dark brown eyes at 41% height of canvas, mouth at 66%, chin at 80%, neutral expression, level gaze, low tied dark hair, full cheeks, skin texture, calm closed lips, neutral soft studio light, charcoal shirt and plain grey background of image 1. Single vertical 3:4 portrait. No text or overlays.
```

## Вёрстка листов для приёмки

На листах показаны исходные изображения с подписями. При вёрстке в WPF для каждого окна заданы положение и единый масштаб по обеим осям. Координаты отсчитываются в пикселях от левого верхнего угла исходного кадра. Промежуточные генерации профиля и поворота в комплект для приёмки не входят.

| Лист | Исходный кадр | Левый верхний угол | Ширина фрагмента | Окно на листе |
|---|---|---|---|---|
| [Черты лица](character.png) | Анфас и три четверти | 0, 0 | 1086 | 400 × 533 |
| Черты лица | Профиль | 23, 14 | 1028 | 400 × 533 |
| [Сравнение носа](nose-reference.png) | Кадры А0.2 и А0.3 | 0, 0 | 1024 | 400 × 400 |
| Сравнение носа | Анфас | 387, 560 | 350 | 400 × 400 |
| Сравнение носа | Три четверти | 168, 535 | 380 | 400 × 400 |
| Сравнение носа | Дополнительный поворот | 39, 520 | 405 | 400 × 400 |
