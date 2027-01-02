# Blackheads · Навыки для двух агентов

**18 декабря 2026 · Иса и Ромчик**

В памятке сохранены исходные 73 задачи. Найдите код в разделе [Исы](#иса-и-34-задачи-по-графике) или [Ромчика](#ромчик-и-39-задач-по-механикам). В каждой строке есть ссылка на инструкцию и пример проверки. Сверяйте зависимости с [действующей картой и личными списками](../tasks/README.md), а правила работы с Git — с [AGENTS.md](../../AGENTS.md).

[Оглавление проекта](../README.md) · [Предложения по пяти собственным навыкам](proposals.md) · [Согласованный стек](../stack.md)

## Что взять первым

1. **Оба агента.** Договоритесь о единицах, координатах, идентификаторах пор и результате одного жеста. На этапе проектирования достаточно чтения инструкций и сравнения вариантов. Установку можно отложить.
2. **Иса.** Начните с [Blender Expert][be] и [Sculpting][bs]. Проверьте форму носа на однотонном материале с трёх ракурсов. Подключайте запекание и экспорт после приёмки формы.
3. **Ромчик.** Начните с [Unity Architecture][ua] вместе с [Unity Expert][ue]. Опишите состояние поры и правила отмены в обычном C#. Для запуска редактора и тестов используйте [официальный плагин Unity][up].
4. **Первая интеграция.** Прогоните одну и ту же запись жеста на поверхности Ромчика и на трёх порах Исы. Разделите причины ошибок. Неверный ID указывает на проблему выбора или привязки цели. При правильном ID и визуальном зазоре проверьте масштаб, деформацию и положение инструмента.

## Два запроса на этапе планирования

**А · Иса · А0.1**

> Работаем в режиме чтения. Изучи AGENTS.md и задачу А0.1. Используй рекомендации scenario-blender-expert и scenario-blender-sculpting, если они доступны. Сравни два способа получить воспроизводимую форму носа и участка щеки через bpy. Для каждого оцени управляемость формы ноздрей, переход к щеке, сохранность привязок после изменения формы и перенос с Windows на Mac. Предложи способ сравнения на 0°, 45° и 60° при одинаковом свете. Выбери один подход, назови три риска и подготовь текст для Б. Работай только с текстом. Ничего не устанавливай и не запускай.

**Б · Ромчик · Б0.1**

> Работаем в режиме чтения. Изучи AGENTS.md и задачу Б0.1. Используй рекомендации scenario-unity-architecture, если они доступны. Предложи минимальную границу между жестом, расчётом давления и отрисовкой. Сравни прямой вызов и событие для передачи LoopResult. Покажи, как проверить промах, отмену и повторное извлечение без готовой модели лица. Составь перечень версий и пакетов, которые нужно проверить в Unity 6000.3.x. Сформулируй, что нужно получить от А. Ничего не устанавливай, не запускай и не изменяй.

## Как читать таблицы

Ссылки открывают инструкции авторов. В каждой строке указан основной навык. Цель в последней колонке взята из постановки Blackheads или предложена как практическая проверка. Полные критерии приёмки собраны в списках [Исы](../tasks/graphics.md) и [Ромчика](../tasks/romchik.md). Один навык может понадобиться обоим разработчикам. Для каждого специалиста Scenario нужен базовый модуль соответствующего семейства.

## Иса и 34 задачи по графике

| Код | Задача | Навык | Что проверить или передать |
|---|---|---|---|
| А0.1 | Составить план автоматизации Blender | [scenario-blender-expert][be] | Сравнить два способа генерации формы через bpy и описать риски. |
| А0.2 | Собрать форму носа и прилегающей щеки | [scenario-blender-sculpting][bs] | Сравнить силуэт носа, ноздри и складку у щеки на 0°, 45° и 60°. |
| А0.3 | Подготовить кожу для крупного плана | [scenario-blender-retopology][br], [scenario-blender-uv-baking][uv] | Проверить игровую сетку, UV и запечённый рельеф. В статических картах нет извлекаемых объектов. |
| А0.4 | Сделать три независимые поры | [scenario-blender-expert][be] | Отдельно проверить состояния Bridge, Tip и Wing на общей поверхности. |
| А0.5 | Передать экспорт и сверить масштаб | [scenario-blender-export][bx] | После импорта в Unity расстояние между метками равно 0,01 м с допуском 0,00001 м. |
| А1.1 | Привязать пробки к игровой поверхности | [scenario-unity-architecture][ua] | Привязать каждую цель к треугольнику рабочей сетки, проверить совпадение ID. |
| А1.2 | Показать давление и выход пробки | [scenario-unity-shaders][us] | Сравнить контакт обода, корня и поры при нажатии и отпускании сбоку. |
| А1.2.1 | Синхронизировать давление петли и постепенный выход пробки | [scenario-unity-expert][ue] | Сверить ход обода и выход пробки при 30 и 60 кадрах/с. Показать один жест до и после при двух скоростях. |
| А1.3 | Принять визуальный контакт на телефонах | [unity-pipeline][pipe], [verification-before-completion][verify] | Собрать сравнимые кадры с трёх телефонов, отметить случаи зазора или скольжения. |
| А2.0.1 | Смоделировать салфетку в Blender | [scenario-blender-expert][be] | Сравнить сетку, размеры и центр контакта после двух сборок из пустой сцены. |
| А2.0.2 | Подготовить материал ткани | [scenario-blender-uv-baking][uv] | Проверить волокна и микрорельеф на сгибе и кромке при повороте. |
| А2.0.3 | Проработать деформацию салфетки | [scenario-blender-expert][be] | Проверить прилегание центра и движение краёв на выпуклой поверхности. |
| А2.0.4 | Подготовить анимацию переворота | [scenario-blender-expert][be] | Проследить за меткой на ткани от конца мазка до переворота. |
| А2.0.5 | Проработать поведение извлечённой пробки | [scenario-blender-expert][be] | Проверить приземление трёх пробок и сверить ID и координаты с данными сеанса. |
| А2.1 | Подготовить ткань и её контакт с кожей | [scenario-unity-shaders][us] | Проверить видимую площадь контакта ткани с изогнутой поверхностью. |
| А2.2 | Показать перенос объекта на ткань | [unity-pipeline][pipe] | После мазка остаётся один объект на ткани и одна очищенная пора. |
| А2.3 | Отобразить сотни целей на носу | [scenario-unity-shaders][us], [analyze-profiler-captures][perf] | Сравнить стоимость отрисовки трёх и примерно 430 целей при одинаковой камере. |
| А4.1.1 | Подобрать внешность персонажа | [imagegen](../prompts/agent-a-face.md) | Сравнить варианты внешности и сверить нос выбранного персонажа с принятой моделью. |
| А4.1.2 | Смоделировать голову в Blender | [scenario-blender-expert][be], [scenario-blender-sculpting][bs] | Сверить силуэт головы с утверждёнными видами и проверить масштаб носа. |
| А4.1.3 | Детализировать обе щеки | [scenario-blender-sculpting][bs] | Проследить движение блика от обоих крыльев к скулам на сером материале. |
| А4.1.4 | Подготовить материалы и текстуры кожи лица | [scenario-blender-expert][be], [scenario-blender-uv-baking][uv] | Сравнить размер пор, микрорельеф и узкий блик по обе стороны носа. |
| А4.1.5 | Подготовить игровую сетку, маски и экспорт лица | [scenario-blender-retopology][br], [scenario-blender-uv-baking][uv], [scenario-blender-export][bx] | Проверить повторяемость экспорта, маски, исключения и точки на двух переходах. |
| А4.1.6 | Интегрировать лицо в Unity и проверить переходы к щекам | [scenario-unity-expert][ue], [scenario-unity-shaders][us], [unity-cli][ucli] | Сверить повторный импорт, контакт и стоимость сцены. Передать данные для Б4.2. |
| А4.2 | Показать лопатку и складку перед краем | [scenario-unity-shaders][us] | Проверить положение складки относительно кромки лопатки в профиль. |
| А5.1 | Проработать лоб и вакуумную насадку | [scenario-unity-shaders][us] | Сравнить область тяги насадки на лбу и крыле носа, проверить отпускание. |
| А3.1 | Проработать межбровье и пинцет | [unity-pipeline][pipe] | Проверить смыкание кончиков и движение объекта после отрыва сбоку. |
| А6.1 | Сделать подбородок и очищающую полоску | [scenario-unity-shaders][us] | Просмотреть частичный отрыв полоски на изгибе подбородка. |
| А7.1 | Проработать челюсть и нажатие двумя пальцами | [scenario-unity-shaders][us] | Проверить деформацию между двумя касаниями при неподвижной камере. |
| А7.2 | Подключить визуальные параметры кожи | [scenario-unity-shaders][us] | Удерживать свет и камеру неизменными при сравнении настроек кожи. |
| А7.3 | Сопоставить кадры всех сочетаний с журналом | [unity-pipeline][pipe], [verification-before-completion][verify] | Проверить кадры для 96 пар по видам и 48 пар по зонам. Записать устройство и ракурс каждого дефекта. |
| А7.4 | Подобрать графику под три телефона | [analyze-profiler-captures][perf], [scenario-unity-shaders][us] | Изменять по одному параметру и сравнивать время кадра на одинаковой сцене. |
| А8 | Описать повторяемое создание лица | [scenario-blender-expert][be], [scenario-blender-export][bx] | Описать воспроизведение модели, запекания и экспорта без путей конкретного компьютера. |
| А9 | Проверить изменение формы носа | [scenario-blender-sculpting][bs], [unity-pipeline][pipe] | Проверить малую правку формы при сохранённой топологии и контакт петли сбоку. |
| А10 | Принять визуальную часть прототипа | [verification-before-completion][verify] | Приложить согласованные кадры, результаты тестов и открытые визуальные дефекты. |

## Ромчик и 39 задач по механикам

| Код | Задача | Навык | Что проверить или передать |
|---|---|---|---|
| Б0.1 | Составить план запуска Unity | [scenario-unity-architecture][ua] | Описать границу между данными инструмента, текущим состоянием и отображением. |
| Б0.2 | Подготовить общий Unity-проект | [unity-cli][ucli], [unity-package-management][pkg] | Закрепить патч 6000.3.x и пакеты. Проверить открытие из чистой копии. |
| Б0.3 | Разделить жесты камеры и инструмента | [scenario-unity-mobile][um], [test-driven-development][tdd] | Проверить режимы камеры и инструмента, касания UI и оба порядка отпускания пальцев. |
| Б0.4 | Передать ввод и проверить мобильные сборки | [scenario-unity-mobile][um], [unity-cli][ucli] | Подготовить обе мобильные сборки и проверить ввод без сети на трёх телефонах. |
| Б0.5 | Повторить сборку модели на Mac | [scenario-unity-pipeline-automation][uimport] | Повторить импорт на Mac и сверить масштаб, три ориентира и пути к картам. |
| Б1.1 | Смоделировать нажатие и отрыв | [test-driven-development][tdd], [scenario-unity-architecture][ua] | Проверить промах, отмену и повтор на очищенной поре тестами чистого C#. |
| Б1.2 | Передать А результат петли и запись жеста | [scenario-unity-architecture][ua], [test-driven-development][tdd] | Сравнить LoopResult при 30 и 60 кадрах/с. Звук и вибрация срабатывают однократно. |
| Б1.2.1 | Расширить механику петли на три поры | [test-driven-development][tdd], [scenario-unity-architecture][ua] | Проверить переходы между целями и однократность отклика на 30 и 60 кадрах/с. |
| Б1.2.2 | Подготовить диагностику механики | [scenario-unity-architecture][ua] | Сверить панель с журналом сеанса. |
| Б1.2.3 | Автоматизировать мобильные сборки | [unity-cli][ucli], [scenario-unity-pipeline-automation][uimport] | Проверить выбор сцены и журнал мобильной сборки. |
| Б1.3 | Проверить механику на реальном носу | [unity-pipeline][pipe], [scenario-unity-mobile][um] | Сверить ID выбранной цели и видимый контакт на настоящей модели на трёх устройствах. |
| Б2.0 | Подготовить математическую модель салфетки | [test-driven-development][tdd] | Проверить быстрый мазок на искусственных координатах. |
| Б2.0.1 | Проследить путь пробки от поры до салфетки | [test-driven-development][tdd], [scenario-unity-architecture][ua] | Сверить состояния, один ID и одно очко от нажатия до подбора. |
| Б2.0.2 | Переключать петлю и салфетку | [scenario-unity-mobile][um], [test-driven-development][tdd] | Проверить отмену активного жеста и возврат из камеры. |
| Б2.0.3 | Проверить мазок салфеткой в InputTest | [test-driven-development][tdd], [unity-cli][ucli] | Проверить быстрый мазок и разрыв пути при отмене. |
| Б2.0.4 | Связать шорох салфетки со скоростью | [scenario-unity-mobile][um], [test-driven-development][tdd] | Проверить громкость, остановку и переключение без повторного щелчка. |
| Б2.0.5 | Проверить генератор раскладки на тестовых поверхностях | [test-driven-development][tdd] | Сверить повторяемость, пустую маску, минимальный интервал и число целей. |
| Б2.1 | Проверять весь путь мазка салфеткой | [test-driven-development][tdd] | Проверить попадание мазка между двумя отсчётами и отсутствие повторного подбора. |
| Б2.2 | Подготовить раскладку носа примерно на 430 целей | [test-driven-development][tdd] | Одинаковое зерно даёт ту же раскладку. Из 430 запрошенных и 424 размещённых считать 424. |
| Б2.2.1 | Подготовить калибровку контакта салфетки | [test-driven-development][tdd], [scenario-unity-expert][ue] | Сравнить ID для двух радиусов при 30 и 60 кадрах/с. Сверить границу подбора на сфере. |
| Б2.2.2 | Реализовать выбор цели среди соседних пор | [test-driven-development][tdd], [scenario-unity-architecture][ua] | Проверить 430 центров, границу между соседями и скрытую сторону складки. |
| Б2.2.3 | Подготовить завершение и повторный запуск сеанса | [test-driven-development][tdd], [scenario-unity-architecture][ua] | Сверить завершение, последний подбор и чистый перезапуск для 0, 1, 3, 424 и 430 целей. |
| Б2.2.4 | Расширить диагностику игрового сеанса | [scenario-unity-mobile][um], [test-driven-development][tdd] | Сверить панель и журнал с сеансом, проверить жест при переключении панели. |
| Б2.2.5 | Автоматизировать замеры производительности | [scenario-unity-mobile][um], [verification-before-completion][verify] | Сопоставить первую и последнюю минуты в локальном отчёте. Отличить пропуски от нулей. |
| Б2.3 | Принять первый игровой цикл | [unity-pipeline][pipe], [verification-before-completion][verify] | Пройти извлечение и уборку повторно, сверить счёт и итоговое состояние. |
| Б4.1 | Объединить зоны в одном сеансе | [scenario-unity-architecture][ua] | Разнести состояние сеанса и зоны. Проверить сохранность прогресса при смене участка. |
| Б4.2 | Рассчитать проход лопатки | [test-driven-development][tdd] | Проверить весь путь края лопатки и исключить повторные попадания. |
| Б5.1 | Реализовать тягу вакуума | [test-driven-development][tdd] | Проверить выход из зоны тяги, отмену и завершение. |
| Б3.1 | Реализовать захват и отпускание пинцета | [test-driven-development][tdd] | Проверить захват одной цели и отпускание в разные моменты. |
| Б6.1 | Рассчитать частичный отрыв полоски | [test-driven-development][tdd] | Отделить результат частичного снятия полоски от полного. |
| Б7.1 | Развести сдавливание и масштабирование | [scenario-unity-mobile][um], [test-driven-development][tdd] | Развести сдавливание и масштабирование. Оставшийся палец не запускает действие. |
| Б7.2 | Собрать семь настроек и локальное сохранение | [scenario-unity-architecture][ua] | Проверить семь настроек после перезапуска на телефоне без сети. |
| Б7.3 | Проверить плотность и прогресс всего лица | [test-driven-development][tdd] | Проверить фактическую плотность и прогресс по шести зонам. |
| Б7.4 | Сверить 96 пар по видам кожи и записать жесты | [unity-pipeline][pipe], [verification-before-completion][verify] | Сверить события при 30 и 60 кадрах/с и передать журнал для А7.3. |
| Б7.5 | Подготовить сборки и инструменты замеров | [unity-pipeline][pipe], [verification-before-completion][verify] | Сверить SHA, подписи, режимы, контрольные раскладки и работу счётчиков на Mac. Для [Б7.6](../tasks/romchik.md#task-v4-devices) применить [analyze-profiler-captures][perf] и [scenario-unity-mobile][um] при проверке 96 зонных случаев на каждом телефоне и интерфейса iPad. |
| Б8 | Повторить импорт без устных подсказок | [scenario-unity-pipeline-automation][uimport] | Повторить импорт строго по инструкции А и отметить недостающие шаги. |
| Б9 | Сверить попадания после изменения формы | [test-driven-development][tdd], [unity-pipeline][pipe] | Сверить попадания после изменения формы при прежней топологии. |
| Б10 | Проверить несовместимую версию сетки | [scenario-unity-pipeline-automation][uimport], [test-driven-development][tdd] | Убедиться, что новая сетка отклоняет старые привязки, затем пересоздать их и повторить три попадания. |
| Б11 | Закрыть совместную приёмку | [verification-before-completion][verify] | Сверить обе платформы, офлайн-доступ, сценарии, замеры и нерешённые замечания. |

## Как подключать при переходе к разработке

Команды приведены для справки и не выполнялись. Устанавливать навыки по одному направлению удобнее, чем добавлять все наборы сразу. Проверьте выбранную версию и скрипты перед запуском. В примерах [Skills CLI][cli] флаг `-g` выбирает пользовательскую область установки. При выборе агентов отметьте только используемые клиенты. Запишите проверенные версии для второго компьютера.

### Официальный плагин Unity

Выберите команды для своего клиента по [инструкции Unity][up]. Плагин объединяет инструкции Unity. Для управления запущенным редактором [Unity Pipeline][pipe] использует Unity CLI и пакет `com.unity.pipeline`. Включать их стоит при создании проекта после проверки совместимости с конкретным патчем 6000.3.x. Для текущего планирования они не требуются.

**Codex, в терминале**

```sh
codex plugin marketplace add Unity-Technologies/unity-agent-plugin
codex plugin add unity@unity-agent-plugin
```

**Claude Code, в чате клиента**

```text
/plugin marketplace add Unity-Technologies/unity-agent-plugin
/plugin install unity@unity-agent-plugin
```

### Выборочные навыки Scenario Labs

[Локальные наборы Blender и Unity][sc] работают с установленными приложениями. Для самих этих наборов сервер Scenario MCP не требуется. Сохраняйте базовые навыки рядом со специалистами, поскольку некоторые скрипты импортируют их модули. Повторять установку через другой каталог не нужно.

**А · первый опыт с Blender**

```sh
npx skills add scenario-labs/skills -g --skill scenario-blender-expert scenario-blender-sculpting
```

**А · после приёмки формы, перед экспортом**

```sh
npx skills add scenario-labs/skills -g --skill scenario-blender-retopology scenario-blender-uv-baking scenario-blender-export
```

**Б · проектирование и работа с телефонами**

```sh
npx skills add scenario-labs/skills -g --skill scenario-unity-expert scenario-unity-architecture scenario-unity-mobile
```

**А · материал и деформация кожи в Unity**

```sh
npx skills add scenario-labs/skills -g --skill scenario-unity-expert scenario-unity-shaders
```

**Б · когда понадобится автоматизировать импорт FBX и карт**

```sh
npx skills add scenario-labs/skills -g --skill scenario-unity-pipeline-automation
```

### Три ограничения, которые стоит передать обоим агентам

- [В Blender][bf] авторы проверяли версию 5.2.1. Они оценивают фоновую лепку как подходящую для проработки формы. Для чистовой поверхности нужны кисти в открытом редакторе и визуальная оценка. Контрольные точки и реалистичный материал кожи остаются работой команды.
- [В Unity][uf] авторы Scenario проверяли 6000.3.21f1 на Mac с Apple Silicon. Это ориентир совместимости. Команда пока не выбрала точный патч. Авторы не проверяли установку на телефоны и подпись Apple. Оценивайте графику в URP Forward и снимайте профили на iPhone 16 Pro, iPhone 14 Pro и Galaxy M32.
- [Сценарий new-unity-project][new] содержит предположения об аккаунтах игроков и облачных службах. Для первого прототипа оставьте портретную ориентацию, локальные сохранения, работу без сети и полный доступ к функциям. До отдельного решения команды не добавляйте авторизацию, телеметрию, рекламу и покупки.

### Когда нужны дополнительные навыки

Для независимой визуальной проверки экспорта есть [blender-asset-qa][qa] в паре с [blender-core][bc]. Он помогает проверять геометрию, нормали, UV, недостающие карты и ракурсы. Сначала проверьте, достаточно ли встроенного контроля Blender Expert. Для проверки границы модулей можно использовать [codebase-design][cd]. В текущем окружении Исы уже есть `software-design-philosophy` со схожей областью применения.

Если дефект повторяется, воспользуйтесь [systematic-debugging][debug]. Перед MR примените [verification-before-completion][verify]. Эти навыки и [test-driven-development][tdd] доступны в текущем окружении Исы через [Superpowers][sp]. Наличие пакетов на машине Ромчика отдельно не проверялось.

### Распространённость и границы проверки

Ориентировочная статистика отдельных навыков в каталоге на дату поиска. Счётчики относятся к установкам инструкций и не характеризуют качество модели или конкретной сборки.

| Каталог | Примеры |
|---|---|
| [Scenario Labs](https://www.skills.sh/scenario-labs/skills) | Blender Expert ≈ 3 тыс., Sculpting ≈ 2 тыс., Unity Shaders ≈ 1,2 тыс., Unity Architecture и Unity Mobile ≈ 1,1 тыс. каждый |
| [Unity Technologies](https://www.skills.sh/unity-technologies/skills) | Unity CLI ≈ 12,2 тыс., Unity Pipeline ≈ 4,1 тыс. |
| [EL4CTEO](https://www.skills.sh/el4cteo/blender-skills) | Blender Asset QA ≈ 3,1 тыс. |

Памятка составлена по открытым инструкциям, документации и описаниям проверок авторов. Сборка Blackheads, измерения на устройствах и проверка сторонних скриптов в работе не проводились.

[be]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/scenario-blender-expert/SKILL.md
[bs]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/scenario-blender-sculpting/SKILL.md
[br]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/scenario-blender-retopology/SKILL.md
[uv]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/scenario-blender-uv-baking/SKILL.md
[bx]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/scenario-blender-export/SKILL.md
[ue]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/scenario-unity-expert/SKILL.md
[ua]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/scenario-unity-architecture/SKILL.md
[um]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/scenario-unity-mobile/SKILL.md
[us]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/scenario-unity-shaders/SKILL.md
[uimport]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/scenario-unity-pipeline-automation/SKILL.md
[up]: https://github.com/Unity-Technologies/unity-agent-plugin
[pipe]: https://github.com/Unity-Technologies/skills/blob/main/skills/unity-pipeline/SKILL.md
[ucli]: https://github.com/Unity-Technologies/skills/blob/main/skills/unity-cli/SKILL.md
[pkg]: https://github.com/Unity-Technologies/skills/blob/main/skills/unity-package-management/SKILL.md
[perf]: https://github.com/Unity-Technologies/skills/blob/main/skills/analyze-profiler-captures/SKILL.md
[tdd]: https://github.com/obra/superpowers/blob/main/skills/test-driven-development/SKILL.md
[verify]: https://github.com/obra/superpowers/blob/main/skills/verification-before-completion/SKILL.md
[debug]: https://github.com/obra/superpowers/blob/main/skills/systematic-debugging/SKILL.md
[sc]: https://github.com/scenario-labs/skills
[bf]: https://github.com/scenario-labs/skills/blob/main/skills/dcc/blender/README.md
[uf]: https://github.com/scenario-labs/skills/blob/main/skills/game-engines/unity/README.md
[new]: https://github.com/Unity-Technologies/skills/blob/main/skills/new-unity-project/SKILL.md
[cli]: https://github.com/vercel-labs/skills
[qa]: https://github.com/EL4CTEO/blender-skills/blob/main/skills/blender-asset-qa/SKILL.md
[bc]: https://github.com/EL4CTEO/blender-skills/blob/main/skills/blender-core/SKILL.md
[cd]: https://github.com/mattpocock/skills/blob/main/skills/engineering/codebase-design/SKILL.md
[sp]: https://github.com/obra/superpowers
