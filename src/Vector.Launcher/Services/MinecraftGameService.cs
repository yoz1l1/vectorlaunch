using System.IO;
using System.Net.Http;
using CmlLib.Core;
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