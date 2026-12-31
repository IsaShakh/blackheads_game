# Face02 · Подготовка представления для K7

[Критерии А7.2.1](../tasks/graphics.md#task-prepared-face) · [Профили F10](skin-appearance.md) · [Б7.3](../tasks/romchik.md) · [Геометрия 08](imperfections/08-trichostasis-spinulosa.md)

## Два момента подключения

| Когда | Что даёт Face | За что отвечает Б |
|---|---|---|
| До подтверждения K7 | Отдельный `FaceGeometry` на один состав соседей. Камера, поле кожи, сечения, видимость и места посадок | Пробный драйвер, обработчики, перестановки маршрутов, снимки, время, носители, резервы, повторы |
| После подтверждения K7 | Одноразовый `PreparedFacePresentation` и единственная живая привязка в `LoopView` | `PreparedSession`, сохранённый пул T10, авторизация замены, адаптер `ToolsScene`, сверка сеанса, одно событие `SettingsApplied` |

Направление ссылок сборок сохраняется. `Input` ссылается на `Session`, `Face` на обе сборки, `SceneInput` на `Input` и `Face`. Реализация на стороне сцены может передать в `Input` фабрику и делегаты запросов. Типы Face в сигнатуры Input не входят. В базе задачи `96ab7f5` нет контрактов [MR №87](https://github.com/IsaShakh/blackheads_game/pull/87). Они не продублированы в Face. Примеры адаптера ниже описывают работу Б после объединения веток.

## Ресурсы

[Сцена Nose](../../Game/Assets/Blackheads/Scenes/Nose.unity) хранит прямую ссылку `LoopView.ShapesExport` типа `TextAsset` на существующий [SkinShapes.json](../../Game/Assets/Blackheads/Face/Variant02/SkinShapes.json). Ссылка входит в зависимости сцены при её включении в сборку. Её также назначает `FaceSetup.AssignTools`. Во время игры загрузка по пути и UnityEditor не нужны. Для выборочной сборки Б указывает `BLACKHEADS_SCENE=Assets/Blackheads/Scenes/Nose.unity`. Мобильная сборка и проверка устройства остаются у Б.

| Поле ToolsV2 | Значение |
|---|---|
| Сцена | Face02, ToolsProfile, пустой stage 7, ориентиры 1–61, обе стороны `jaw`. DiagnosticV1 сохранён |
| SupportHash | `a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6` |
| meshVersion | `8de2da184772b3a921a091d6d95c81d33c7100aefde929a40ed146b45880b6e3` |
| unityMeshSha256 | `33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59` |
| masksVersion | `2e2d0f3966da06717e934e6c33c3d21c544c5481446d7870d287637f046df968` |
| controlPointsVersion | `a33e7ffdb2f8edae4f3fd9514abff88df5728fbc0b5f6cd7d144d0592b483b2c` |
| SHA-256 файла SkinShapes.json | `850c4a841ff1da1c108f809573171ad95644aa71b79ad0203a0013a74a4272f6` |
| Схемы | Bindings, SkinShapes и SkinSettings версии 1. В привязках `generatorSeed` пуст. Ключ проверяемого запуска принадлежит `Session.Loop.LayoutSeed`. У RouteFixture он равен 42 |

## Проверенный сеанс

[LoopView.Prepared.cs](../../Game/Assets/Blackheads/Face/LoopView.Prepared.cs) содержит публичный вход в пространстве имён `Blackheads.Face`.

```csharp
public TextAsset ShapesExport { get; }
public bool TryPrepareSession(CharacterSession session, long run, CharacterProfile profile,
    IReadOnlyList<Placement> sites, ScrapeLimits limits, float gapM,
    Func<CharacterSession, GestureRouter, MeshCollider, bool> canBind, Func<bool> restart,
    out PreparedFacePresentation presentation, out int failedId, out string reason)

// PreparedFacePresentation : IDisposable
public void Commit()
public void Dispose()
```

1. Б завершает проверку K7 и устанавливает `session.AppliedSettings` до передачи. Передаёт тот же экземпляр, его `Loop.Current.Run`, тот же профиль сцены, пределы лопатки, зазор в метрах и **весь** упорядоченный список `candidate.Sites` с подтверждёнными радиусами и формами. Фон может повторять ID 0. Стенка 11 может делить одну опору с 01, 08 или 09 при тождественном якоре. Для плоской 12 радиус нулевой.
2. Б даёт чистую проверку `canBind`. Она вызывается при подготовке и непосредственно перед заменой на главном потоке. Только у Input есть доступ к внутренним `Router`, `RestMesh`, `Support.Rest`, `SiteRadiiM`, шаблону и состоянию обработки событий. Проверить идентичность кандидата, соответствие исходного ключа, формы, настроек, полного списка с фоном и резервами, радиусов, пределов и зазора, актуальность профиля и экспорта. Проверить, что вход принадлежит тому же роутеру, коллайдеру и исходному мешу, старый драйвер может синхронно отписаться. Не запускать замену из `Posed`, `GroupCommitted`, `AdvanceTo`, незавершённого `Unbind` или другого обработчика замены. В этих точках поставить запрос в очередь до выхода из обработки. Условие `true` без проверок допустимо только в управляемой тестовой постановке.
3. Face сверяет доступные данные. Это версия ресурсов и поддержка, зоны, маски, ориентиры, порядок и ID активных целей, Site, Kind, подтверждённые размеры, след, координаты покоя, нормаль, UV, треугольник, веса, Shape и ключи частей Snapshot. Для 01 учитывается вычисленный K7 признак допуска лопатки. `SkinCatalog.ForRun` проверяет размеры через параметры T10 и адаптирует только исходную геометрию экспорта. `Density` уже применена, повторного отбора и умножения размеров размещений нет. Живой драйвер ещё хранит настройки предыдущего запуска.
4. [SkinParts](../../Game/Assets/Blackheads/Face/SkinParts.cs) строит поле из неизменённого коллайдера, берёт исходный пушок и готовит копии, материалы, тела, рельеф, отклики 02/03 и позу из снимка. Готовятся орбита, носители и насадка. Пустая раскладка не требует F3. Временные объекты выключены, не имеют обработчиков ввода или коллайдеров. Живые фильтры, материалы, текущий контакт, камера, счёт, события и диагностика сохраняются. Проверяются наличие и уникальность захватов T6 по виду, части и ходу. Штатный отказ даёт `false`, пустой результат, причину и ID проблемного размещения либо 0 для фона и общих ошибок.
5. Вызвать `Commit` синхронно в согласованной точке. Повторно проверяются владелец, прежний сеанс, ресурсы, разрешение Б и неизменность снимка и настроек кандидата. Временные объекты принадлежат сцене владельца даже при активной дополнительной сцене. Перед отключением проверяется сохранность подготовленных сеток, фильтров и рендереров. Изменение качества за время ожидания применяется к частным копиям. [InstallFace и ConnectTools](../../Game/Assets/Blackheads/Face/ToolPresentation.cs) снимают прежние связи, освобождают прежние ресурсы, активируют поле, орбиту, диагностику и носители и **один раз** вызывают `ToolDriver.Bind`. F10 читает `driver.AppliedSettings` и подписывается на события текущего Run. Новый путь не вызывает `TryStart`, `RouteValidator` или фабрику игрового сеанса. Внутренний `TryOpenTools` остаётся отдельной контрольной точкой входа, которая сама выполняет K7.
6. Б проверяет ссылки на кандидата у драйвера и сцены и Run в представлении. Только затем Б один раз публикует `SettingsApplied`. Проверка устаревшего Run и отписка F10 при отключении сохраняются.
7. Всегда вызывать `Dispose`, в том числе при отказе дальнейших проверок. До применения он освобождает частные ресурсы, после применения владение уже у сцены. Повторный вызов безопасен. Повторный или устаревший `Commit` даёт `InvalidOperationException`. Из двух кандидатов на одной базе после успешного применения одного второй устаревает. Уничтожение владельца завершает оставшиеся подготовки и контексты. Unity удаляет объекты отложенно. Гарантия сохранения живой сцены относится к отказам проверки и подготовки. Отката после произвольного исключения внутри чужого обработчика `Bind` нет.

### Адаптер ToolsScene в сборке Б

Пример для [PreparedSession.cs из Б7.3](https://github.com/IsaShakh/blackheads_game/blob/b7e7dcc/Game/Assets/Blackheads/Input/PreparedSession.cs). Методы `CanBindCandidate` и `RestartFromOriginalPool` в примере должен предоставить владелец транзакции Б. Первый реализует условия пункта 2. Второй получает заново подтверждённый результат из исходного `Pool` и проходит тот же путь. Вызов отложен до `RestartSession`.

```csharp
sealed class Ready : IPreparedPresentation
{
    readonly PreparedFacePresentation face;
    public Ready(PreparedFacePresentation face) => this.face = face;
    public void Commit() => face.Commit();
    public void Dispose() => face.Dispose();
}

public bool TryPrepareSession(PreparedSession candidate, out IPreparedPresentation presentation,
    out int failedId, out string reason)
{
    presentation = null;
    failedId = 0;
    reason = "Кандидат или экспорт Face02 устарел";
    if (candidate == null || candidate.Export != loop.ShapesExport) return false;
    bool CanBind(CharacterSession s, GestureRouter router, MeshCollider rest) =>
        s == candidate.Session && s.AppliedSettings.Equals(candidate.Settings) &&
        s.Loop.LayoutSeed == candidate.Seed &&
        owner.CanBindCandidate(candidate, router, rest);
    if (!loop.TryPrepareSession(candidate.Session, candidate.Run, candidate.Profile,
        candidate.Sites, candidate.Limits, candidate.GapM, CanBind,
        owner.RestartFromOriginalPool, out var face, out failedId, out reason)) return false;
    presentation = new Ready(face);
    return true;
}
```

Не вызывать второй `Bind` из адаптера. Запрет `presentation owns layout` остаётся в Input до завершения общей интеграции. Не переоткрывать фильтрованный список, не передавать `Sites` в качестве исходного пула.

## До окончания K7

[LoopView.Geometry.cs](../../Game/Assets/Blackheads/Face/LoopView.Geometry.cs) создаёт [FaceGeometry](../../Game/Assets/Blackheads/Face/FaceGeometry.cs). Вызовы выполняются последовательно на главном потоке Unity. Разные контексты можно чередовать. Передать отдельную отключённую перспективную камеру с обычной центральной проекцией, тем же экраном и соотношением сторон, вне иерархии живой камеры, головы и коллайдера. Камерой владеет Б. У каждого контекста должна быть своя камера. Нельзя вкладывать пробные камеры друг в друга. При явно установленной матрице проекции ширина проверяется по итоговым коэффициентам обеих осей. Перед использованием камеры лучше вызвать `ResetProjectionMatrix()`. Положение и углы в пробе не записываются в игровую камеру.

```csharp
public bool TryCreateGeometry(TextAsset shapesExport, Placement[] placements, SkinSettings confirmed,
    Camera trialCamera, out FaceGeometry geometry, out int failedId, out string reason)

// FaceGeometry : IDisposable
public Snapshot Current { get; }
public SkinCatalog Catalog { get; }
public Func<PartState, Mount, Pose?> MountedPose { get; set; }
public Func<Vector3, bool> TissueCovers { get; set; }
public bool TryAim(Anchor anchor, float widthM, Vector2 deltaDegrees)
public SupportResult Check(Footprint area)
public bool Reset(Snapshot initial, Func<PartState, Shape, JawSection> grips = null)
public void Observe(ToolPose pose)
public bool Restore(Snapshot state, double activeSeconds, IEnumerable<LandingData> pending = null,
    ToolPose? releasePose = null)
public BladeSection BladeProfile(PartState part, Shape shape, Vector3 direction)
public JawSection Profile(PartState part, Shape shape)
public bool PadClear(PartKey key, Vector3 tip)
public bool SeatClear(PartKey key, Footprint sweep)
public bool NeedleClear(ToolPose pose)
public bool NeedleClear(ToolPose pose, out float gapM)
public bool TryFindLanding(PartKey key, double at, out LandingData seat)
public void Dispose()
```

1. Передать `loop.ShapesExport`, одну **предполагаемую** раскладку со всеми соседями и фоном и настройки, от которых получены размеры. Новый состав, другой масштаб или новый экспорт требуют нового контекста. Контекст не вызывает K7 и не требует итогового `CharacterSession`. До снимка работают `TryAim` и `Check`.
2. В пробном драйвере установить каталог T6 и сохранить исходный делегат **до** замены `Profile`. Для проверки пинцета он обязателен. Без него готового сечения нет. Назначить `MountedPose` для видимых носителей по фактическим креплениям K3. Возвращать позу в локальных метрах головы либо `null`, если носитель скрыт. Если на шаге действует салфетка, задать `TissueCovers`. Возвращать истину только при реальном перекрытии точки в локальных метрах, когда салфетка видна, выбрана, в контакте, подъём меньше 0,05, давление больше 0,05 и точка в радиусе салфетки. Проверка выполняется внутри `Restore` перед обновлением тел. Без контакта передавать `null` или возвращать `false`. Оба делегата описывают текущее состояние пробы, их нужно обновлять для каждого прогона.
3. `Reset(initial, grips)` принимает исходный снимок до первого воздействия. Он сбрасывает следы контактов, подъём, позы, кровь, историю отделений и посадок и переиспользует собственное поле. Передавать **каждую** позу `Posed` в `Observe`, включая невалидную при прекращении контакта. После подтверждённых изменений и перед запросами обновлять `Restore` со снимком, активным временем, текущими резервами посадок и, для полёта из губок, валидной позой отпускания. Снимок задаёт владельца. Одной позы для передачи владения недостаточно.
4. При откате начать с `Reset` и воспроизвести префикс с его исходными временными отметками. Не восстанавливать движение из одного промежуточного кадра. Сохранить исходный `sampler` для каждого `Reset`. Передача `g.Profile` вместо него отклоняется для предотвращения рекурсии. Внутри одного игрового времени допустима разница округления на той же наносекундной отметке K3. `Profile` принимает также прогноз `PreviewTweezers` до следующего снимка с тем же ключом и доступом, пока часть связана и ход не откатывается. При `false` не засчитывать этот маршрут. При завершении снять обработчики и вызвать `Dispose`. Контекст не должен держать ссылки на живые обработчики. Состояние истории хранится в экземпляре, общие рабочие буферы F3 рассчитаны на последовательные вызовы.
5. Для посадок передавать время прибытия. Например, для отрыва петлёй это время отделения плюс 14/60 с. `TryFindLanding` возвращает кандидат на свободную площадку с учётом соседей и резервов. В изолированной пробе регистрирует её Б. Учтены фоновые места с положительным радиусом, кроме собственного Site. Для обычного полёта после пальцев или петли оставить `releasePose` пустой. В живой сцене регистрацией занимается `CarrierSlots.Observe`. Не дублировать её через `BindGeometry` и `LandReleased` из Б7.3. Уже зарезервированную посадку пинцета не регистрировать повторно.

Пример настройки делегатов из адаптера сцены для уже созданного **пробного** драйвера. Подписки и время жизни в примере ограничены одним воспроизведением.

```csharp
if (!loop.TryCreateGeometry(loop.ShapesExport, sites, settings, trialCamera,
        out var g, out int id, out string error)) return false;
using (g)
{
    var t6 = trial.Tweezers;
    t6.UseGrips(g.Catalog.Grips, g.Catalog.LandingRadius);
    var sampler = t6.Profile;
    if (!g.Reset(trial.Current, sampler)) return false;
    t6.Profile = g.Profile;
    t6.PadClear = g.PadClear;
    t6.SeatClear = g.SeatClear;
    trial.BladeProfile = g.BladeProfile;
    trial.NeedleClear = g.NeedleClear;
    trial.Posed += g.Observe;
    try
    {
        // Replay подаёт снимки, время и резервы в Restore до каждого решения.
        return Replay(trial, g);
    }
    finally { trial.Posed -= g.Observe; }
}
```

В Б7.3 нужно передавать делегаты через интерфейс Input и завершать пробный драйвер после выхода из примера. Подменять обработчики на игровом драйвере в процессе проверки нельзя. Образец для сравнения решений находится в [FaceGeometryTests](../../Game/Assets/Blackheads/Tests/PlayMode/Face/FaceGeometryTests.cs).

## Обзор и контакт

Ширина в метрах начинается с 7,6 мм. Верхняя граница зависит от габаритов головы, высоты и формата кадра, до 28 мм или до 46 мм для подбородка и челюсти. Камера находится на расстоянии 116 мм. Отклонение от нейтрали задаётся в градусах по горизонтали и вертикали, длина вектора до 39°, итоговая вертикаль от −50° до +50°. Требуются скалярное произведение с нормалью от 0,7, видимость и подтверждение опоры K6. Недоступный запрос отвергается без перехода к ближайшему углу. Обе стороны `jaw` проверяются отдельно.

Проверены лоб у ориентира 25, обе стороны челюсти и левая щека для 02 и 03 с доступом B. У 01 на лбу при ходе около 0,5 и ширине 18 мм проверены обе губки и перекрытие одной из них при повороте. Контур переносимого тела проверяется через `SeatClear` с начальным и конечным контурами. `NeedleClear` проверяет видимость, подход и окружение купола. `gapM` даёт нижнюю оценку зазора в метрах. Видимость губок проверяется по отдельности. Штатные проверки K6, доступности инструмента и хода жеста остаются у Б.

## Две формы 08

| Вариант | Часть | Стержни | Доля | Глубина | Порог | Выход | Захват |
|---|---|---|---|---|---|---|---|
| Цельная | 0 | 0, 1, 2, 3, 4 | 1 | 1 мм | 0,25 | 0,4 с | стержень 1 |
| Разделяемая | 0 | 0, 1 | 0,4 | 1 мм | 0,25 | 0,3 с | стержень 1 |
| Разделяемая | 1 | 2, 3, 4 | 0,6 | 1 мм | 0,25 | 0,4 с | стержень 3 |

Радиус 08 равен 0,34 мм, диаметр устья 0,4 мм, глубина 1 мм. Длины по индексам в мм равны 1,0 / 1,3 / 1,4 / 1,2 / 1,5. Видимый конец 0,1 мм, радиус 0,014 мм, `SeamSlackM` 0,0002. Порог и длительность берутся из принятого `Shape`. Для одной группы оболочка цельная, разреза нет. У двух групп остаются разделение и захват последней группы. Обе формы могут сосуществовать. Образцы `UseGrips(8,0)` совпадают на этой версии экспорта, а текущая геометрия определяется по `PartKey` и форме конкретной цели. При изменении захватов потребуется выбор образца по цели. Проверки с постановочным `IPathProbe` подтверждают геометрию и установку сеанса. Доказательство реальных маршрутов V1, подключение меню к исходному пулу и регрессия `GestureInput.FirstButton` остаются в Б7.3.
