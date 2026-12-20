# Архитектура Vector

## Текущая основа

- **WPF / .NET 10** — нативный интерфейс Windows.
- **CmlLib.Core** — версии Minecraft, установка файлов, Java runtime resolver и сборка процесса игры.
- **CmlLib.Core.Auth.Microsoft** — Microsoft OAuth, Xbox и Minecraft Java Edition session.
- **System.Text.Json** — локальные профили и настройки.
- **GitHub Actions** — проверка и self-contained публикация Windows x64.

## Папки пользователя

Все данные Vector хранятся отдельно от установки приложения:

```text
%AppData%\VectorLauncher\
├── accounts.json
├── settings.json
└── instances\
    └── vanilla-<version>-<id>\
        ├── profile.json
        └── .minecraft\
            ├── assets\
            ├── libraries\
            ├── runtime\
            └── versions\
```

## Поток запуска Vanilla

1. Пользователь выбирает профиль.
2. Vector получает/обновляет Microsoft-сессию через официальный auth flow.
3. CmlLib проверяет файлы выбранной версии и загружает недостающие.
4. CmlLib подбирает Java Runtime для версии игры.
5. Vector создаёт MLaunchOption с сессией и лимитом RAM.
6. CmlLib строит процесс Java, Vector запускает его и отслеживает завершение.

## Безопасность

- Пароли Microsoft не запрашиваются и не сохраняются самим Vector.
- Токены не помещаются в исходный код, GitHub Actions artifacts или логи.
- Данные аккаунта хранятся локально через механизм account manager выбранной auth-библиотеки.
- Логи запуска не отправляются на сервер автоматически.
- Игровые файлы загружаются из источников, указанных в метаданных Minecraft и загрузчиков.

## Ограничения текущей версии

- Реализован Vanilla workflow.
- Forge, Fabric, NeoForge и Quilt ещё не подключены к UI и процессу создания профилей.
- Каталог модпаков и Vector AI пока являются планируемыми разделами.
- Поддержку конкретной версии Minecraft и Java нужно проверять по метаданным и фактическому тестированию.
