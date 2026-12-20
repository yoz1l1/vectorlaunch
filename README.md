# Vector Launcher

**Vector** — нативный лаунчер Minecraft для Windows с собственной библиотекой сборок и встроенным помощником Vector AI.

> Проект находится в активной разработке. Текущая версия умеет загружать официальный каталог версий Minecraft и создавать отдельные локальные профили. Загрузка игровых файлов и запуск игры — следующие этапы.

## Технологии

- C# / .NET 10 LTS
- WPF — нативный интерфейс Windows
- GitHub Actions — автоматическая автономная сборка Windows x64

## Уже работает

- Тёмная оболочка и навигация.
- Получение официального version manifest Minecraft.
- Фильтры Release, Snapshot, Old Beta и Old Alpha.
- Поиск версий по ID.
- Создание отдельного Vanilla-профиля в `%AppData%\VectorLauncher\instances`.
- Автоматическая self-contained публикация через GitHub Actions.

## В планах

- Установка и запуск разных версий Minecraft Java Edition.
- Forge, Fabric и NeoForge.
- Отдельные профили и модпаки.
- Автоматический подбор Java.
- Vector AI для анализа логов и crash-report.

Для запуска официальной Minecraft Java Edition будет использоваться предусмотренная Microsoft авторизация. Vector не будет обходить проверку владения игрой.

## Разработка

Для локальной сборки требуется Windows и .NET 10 SDK:

```powershell
dotnet restore .\src\Vector.Launcher\Vector.Launcher.csproj
dotnet run --project .\src\Vector.Launcher\Vector.Launcher.csproj
```

Локальная IDE не обязательна: GitHub Actions собирает проект на Windows runner и публикует self-contained артефакт.

## Структура

```text
.
├── .github/workflows/       # CI и сборка Windows
├── docs/                    # Архитектура и дорожная карта
└── src/Vector.Launcher/
    ├── Models/
    ├── Services/
    ├── App.xaml
    └── MainWindow.xaml
```

## Важное замечание

Vector — независимый проект, не связанный с Mojang или Microsoft. Minecraft и связанные обозначения принадлежат их правообладателям. При распространении сборок необходимо соблюдать лицензии и условия распространения каждого мода.
