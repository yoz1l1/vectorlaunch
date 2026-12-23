using System.Diagnostics;
using System.IO;
using System.Net.Http;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.NeoForge;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.ModLoaders.QuiltMC;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class MinecraftGameService
{
    public async Task<string> InstallProfileAsync(
        LauncherProfile profile,
        IProgress<GameInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateProfile(profile);

        Directory.CreateDirectory(profile.GameDirectory);

        var path = new MinecraftPath(profile.GameDirectory);
        var launcher = new MinecraftLauncher(path);
        string installedVersionId;

        switch (profile.Loader)
        {
            case "Vanilla":
                installedVersionId = profile.GameVersion;
                break;

            case "Fabric":
            {
                progress?.Report(new GameInstallProgress("Установка Fabric Loader", null));
                using var httpClient = new HttpClient();
                var installer = new FabricInstaller(httpClient);
                installedVersionId = string.IsNullOrWhiteSpace(profile.LoaderVersion)
                    ? await installer.Install(profile.GameVersion, path)
                    : await installer.Install(profile.GameVersion, profile.LoaderVersion, path);
                break;
            }

            case "Quilt":
            {
                progress?.Report(new GameInstallProgress("Установка Quilt Loader", null));
                using var httpClient = new HttpClient();
                var installer = new QuiltInstaller(httpClient);
                installedVersionId = string.IsNullOrWhiteSpace(profile.LoaderVersion)
                    ? await installer.Install(profile.GameVersion, path)
                    : await installer.Install(profile.GameVersion, profile.LoaderVersion, path);
                break;
            }

            case "Forge":
            {
                progress?.Report(new GameInstallProgress("Установка Forge", null));
                var installer = new ForgeInstaller(launcher);
                installedVersionId = string.IsNullOrWhiteSpace(profile.LoaderVersion)
                    ? await installer.Install(profile.GameVersion)
                    : await installer.Install(profile.GameVersion, profile.LoaderVersion);
                break;
            }

            case "NeoForge":
            {
                progress?.Report(new GameInstallProgress("Установка NeoForge", null));
                var installer = new NeoForgeInstaller(launcher);
                installedVersionId = string.IsNullOrWhiteSpace(profile.LoaderVersion)
                    ? await installer.Install(profile.GameVersion)
                    : await installer.Install(profile.GameVersion, profile.LoaderVersion);
                break;
            }

            default:
                throw new NotSupportedException($"Загрузчик {profile.Loader} пока не поддерживается.");
        }

        progress?.Report(new GameInstallProgress("Проверка игровых файлов и Java runtime", null));

        launcher.FileProgressChanged += (_, eventArgs) =>
        {
            progress?.Report(new GameInstallProgress($"Проверка файлов: {eventArgs.Name}", null));
        };

        launcher.ByteProgressChanged += (_, eventArgs) =>
        {
            var percentage = eventArgs.TotalBytes > 0
                ? Math.Clamp(eventArgs.ProgressedBytes * 100.0 / eventArgs.TotalBytes, 0, 100)
                : (double?)null;

            progress?.Report(new GameInstallProgress("Загрузка игровых файлов Minecraft", percentage));
        };

        await launcher.InstallAsync(installedVersionId, cancellationToken);
        return installedVersionId;
    }

    public async Task<Process> BuildLaunchProcessAsync(
        LauncherProfile profile,
        string playerNickname,
        int screenWidth,
        int screenHeight,
        bool fullscreen,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateProfile(profile);

        if (!profile.IsInstalled || string.IsNullOrWhiteSpace(profile.InstalledVersionId))
        {
            throw new InvalidOperationException(
                "Профиль ещё не установлен. Для первого запуска подключись к интернету и нажми «Играть».");
        }

        if (playerNickname.Length is < 3 or > 16 ||
            playerNickname.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new ArgumentException(
                "Игровой ник должен содержать 3–16 символов: латинские буквы, цифры и подчёркивание.",
                nameof(playerNickname));
        }

        var path = new MinecraftPath(profile.GameDirectory);
        var launcher = new MinecraftLauncher(path);
        var maximumRamMb = Math.Clamp(profile.MaximumRamMb, 1024, 16384);
        var launchOptions = new MLaunchOption
        {
            Session = MSession.CreateOfflineSession(playerNickname),
            MaximumRamMb = maximumRamMb,
            MinimumRamMb = Math.Min(1024, maximumRamMb),
            ScreenWidth = Math.Clamp(screenWidth, 640, 7680),
            ScreenHeight = Math.Clamp(screenHeight, 480, 4320),
            FullScreen = fullscreen
        };

        var process = await launcher.BuildProcessAsync(
            profile.InstalledVersionId,
            launchOptions,
            cancellationToken);

        // CmlLib receives the isolated game folder through MinecraftPath. Set the process
        // working directory to the same folder as well so relative paths never fall back
        // to the launcher's current directory.
        process.StartInfo.WorkingDirectory = profile.GameDirectory;
        return process;
    }

    private static void ValidateProfile(LauncherProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.GameVersion))
            throw new InvalidOperationException("У профиля не указана версия Minecraft.");

        if (string.IsNullOrWhiteSpace(profile.GameDirectory))
            throw new InvalidOperationException("У профиля не указана игровая папка.");

        var safePath = Path.GetFullPath(profile.GameDirectory);
        if (!Directory.Exists(Path.GetDirectoryName(safePath)))
            Directory.CreateDirectory(Path.GetDirectoryName(safePath)!);
    }
}