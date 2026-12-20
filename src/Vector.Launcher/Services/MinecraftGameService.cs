using System.IO;
using CmlLib.Core;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class MinecraftGameService
{
    public async Task InstallVanillaAsync(
        LauncherProfile profile,
        IProgress<GameInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateVanillaProfile(profile);

        Directory.CreateDirectory(profile.GameDirectory);

        var launcher = CreateLauncher(profile);

        launcher.FileProgressChanged += (_, eventArgs) =>
        {
            progress?.Report(new GameInstallProgress(
                $"Проверка файлов: {eventArgs.Name}",
                null));
        };

        launcher.ByteProgressChanged += (_, eventArgs) =>
        {
            var percentage = eventArgs.TotalBytes > 0
                ? Math.Clamp(eventArgs.ProgressedBytes * 100.0 / eventArgs.TotalBytes, 0, 100)
                : (double?)null;

            progress?.Report(new GameInstallProgress(
                "Загрузка игровых файлов Minecraft",
                percentage));
        };

        // CmlLib validates existing files and downloads missing or damaged files.
        // Its default Java resolver manages the Mojang Java runtime in the game directory.
        await launcher.InstallAsync(profile.GameVersion, cancellationToken);
    }

    private static MinecraftLauncher CreateLauncher(LauncherProfile profile)
    {
        var path = new MinecraftPath(profile.GameDirectory);
        return new MinecraftLauncher(path);
    }

    private static void ValidateVanillaProfile(LauncherProfile profile)
    {
        if (!string.Equals(profile.Loader, "Vanilla", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException(
                $"Загрузчик {profile.Loader} пока не подключён к игровому ядру.");
        }

        if (string.IsNullOrWhiteSpace(profile.GameVersion))
        {
            throw new InvalidOperationException("У игрового профиля не указана версия Minecraft.");
        }

        if (string.IsNullOrWhiteSpace(profile.GameDirectory))
        {
            throw new InvalidOperationException("У игрового профиля не указана игровая папка.");
        }
    }
}
