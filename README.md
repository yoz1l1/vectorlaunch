# Vector Launcher

**Vector** — нативный лаунчер Minecraft для Windows с собственной библиотекой сборок и встроенным помощником Vector AI.

> Проект находится на ранней стадии разработки. Сейчас в репозитории создаётся основа приложения и интерфейс. Загрузка Minecraft, авторизация и запуск игры ещё не реализованы.

## Технологии

- **C# / .NET 10 LTS**
- **WPF** — нативный интерфейс Windows
- **GitHub Actions** — автоматическая сборка Windows-приложения

## Возможности в планах

- Установка и запуск разных версий Minecraft Java Edition.
- Поддержка Vanilla, Forge, Fabric и NeoForge.
- Изолированные игровые профили.
- Собственные сборки и установка модпаков.
- Автоматический подбор Java и настройка памяти.
- Диагностика логов и crash-report.
- Vector AI — помощник по лаунчеру и проблемам игры.
- Работа без отдельной регистрации в Vector.

Для запуска официальной Minecraft Java Edition будет использоваться предусмотренная Microsoft авторизация. Vector не будет обходить проверку владения игрой.

## Требования для разработки

- Windows 10 или Windows 11 x64.
- .NET 10 SDK.
- Visual Studio 2022 с workload **.NET desktop development** либо совместимая среда разработки.

## Запуск

Из корня репозитория:

```powershell
dotnet restore .\src\Vector.Launcher\Vector.Launcher.csproj
dotnet run --project .\src\Vector.Launcher\Vector.Launcher.csproj
```

## Структура

```text
.
├── .github/
│   └── workflows/       # CI и сборка Windows
├── docs/                # Архитектура и дорожная карта
└── src/
    └── Vector.Launcher/ # WPF-приложение
```

## Статус

См. [дорожную карту](docs/ROADMAP.md) и [архитектуру](docs/ARCHITECTURE.md).

## Важное замечание

Vector — независимый проект, не связанный с Mojang или Microsoft. Minecraft и связанные обозначения принадлежат их правообладателям. При распространении сборок необходимо соблюдать лицензии и условия распространения каждого мода.
