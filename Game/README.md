# Blackheads в Unity

Откройте каталог `Game/` через Unity Hub в **Unity 6.3 LTS 6000.3.31f1**. На Mac с Apple Silicon выберите ARM64. При первом открытии понадобится сеть для загрузки пакетов. Игровая сцена работает локально.

## Как проверить проект

1. Дождитесь окончания импорта. Откройте `Assets/Blackheads/Input/InputTest.unity` и выберите портретное соотношение сторон 9:16 в окне Game.
2. Нажмите Play. В центре кадра видна выпуклая тестовая поверхность. Сцена предназначена для отладки ввода до получения модели от А.
3. В **Window → General → Test Runner** выполните EditMode и PlayMode. Первая группа проверяет портретную ориентацию и URP Forward. Вторая загружает сцену и проверяет попадание луча из центра камеры в коллайдер.

Для проверки из корня репозитория через Unity CLI закройте проект в редакторе. Указывайте путь `./Game`, чтобы CLI выбрал текущую копию, даже если в Hub зарегистрирован другой проект с именем Game.

```sh
unity projects verify ./Game --strict --expect-editor 6000.3.31f1
unity test ./Game --mode EditMode --output Game/Logs/EditMode.xml
unity test ./Game --mode PlayMode --output Game/Logs/PlayMode.xml
```

## Что передать второму разработчику

В [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) указан патч редактора. [Манифест](Packages/manifest.json) и [файл зависимостей](Packages/packages-lock.json) фиксируют версии пакетов. Используются URP 17.3.0, Input System 1.14.2, uGUI 2.0.0 с TextMeshPro и Unity Test Framework 1.6.0.

Редактор, iOS и Android используют профиль Mobile и один рендерер Forward из `Assets/Settings/`. При передаче ресурсов сохраняйте парные `.meta`. Для сборок на устройствах понадобятся модули iOS и Android для того же патча редактора. Временный идентификатор приложения — `com.blackheads.prototype`.
