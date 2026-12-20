# Vector Launcher

**Vector** — самостоятельный Minecraft Java Edition launcher для Windows.

Проект написан на C# / WPF (.NET 10). Игровые загрузки и запуск выполняются через CmlLib.Core; Microsoft-вход — через CmlLib.Core.Auth.Microsoft.

> Проект находится в активной разработке. Текущая версия содержит каталог версий, независимые Vanilla-профили, установку файлов Minecraft и подготовку запуска через официальный Microsoft-вход. Forge/Fabric/NeoForge, библиотека модпаков и Vector AI находятся в следующих этапах.

## Что уже реализовано

- Тёмный интерфейс с навигацией.
- Каталог официальных версий Minecraft: Release, Snapshot, Old Beta и Old Alpha.
- Поиск по идентификатору версии.
- Создание независимых Vanilla-профилей в `%AppData%\VectorLauncher\instances`.
- Сохранение и повторная загрузка профилей.
- Установка и проверка игровых файлов через CmlLib.Core.
- Подготовка игрового процесса Minecraft.
- Вход в Microsoft и сохранение сессии на компьютере пользователя.
- Установка Java Runtime средствами игрового ядра на поддерживаемых Windows-системах.
- Настройка максимального объёма RAM.
- Автоматическая self-contained сборка Windows x64 через GitHub Actions.

Для запуска официальной Minecraft Java Edition требуется Microsoft-аккаунт с доступом к Minecraft Java Edition. Vector не обходит проверку владения игрой.

## Как скачать сборку

1. Открой вкладку **Actions** репозитория.
2. Выбери последний успешный workflow **Build Vector Launcher**.
3. Внизу страницы скачай артефакт `VectorLauncher-win-x64`.
4. Распакуй ZIP и запусти `Vector.Launcher.exe`.

Пользователю не нужно отдельно устанавливать .NET Runtime или SDK: публикация self-contained.

## Разработка

Требования для локальной сборки:
- Windows 10/11 x64.
- .NET 10 SDK.

```powershell
dotnet restore .\src\Vector.Launcher\Vector.Launcher.csproj
dotnet run --project .\src\Vector.Launcher\Vector.Launcher.csproj
```

Локальная IDE не обязательна. GitHub Actions собирает проект на Windows runner.

## Сторонние библиотеки

- [CmlLib.Core](https://github.com/CmlLib/CmlLib.Core) — MIT License.
- [CmlLib.Core.Auth.Microsoft](https://github.com/CmlLib/CmlLib.Core.Auth.Microsoft) — MIT License.

См. [архитектуру](docs/ARCHITECTURE.md) и [дорожную карту](docs/ROADMAP.md).

## Важное замечание

Vector — независимый проект, не связанный с Mojang или Microsoft. Minecraft и связанные обозначения принадлежат их правообладателям. При распространении сборок необходимо соблюдать лицензии и условия распространения каждого мода.
