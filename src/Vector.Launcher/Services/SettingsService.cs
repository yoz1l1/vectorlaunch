using System.IO;
using System.Text.Json;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFile;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var directory = Path.Combine(appData, "VectorLauncher");
        _settingsFile = Path.Combine(directory, "settings.json");
    }

    public async Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_settingsFile))
        {
            return new LauncherSettings();
        }

        try
        {
            await using var stream = File.OpenRead(_settingsFile);
            var settings = await JsonSerializer.DeserializeAsync<LauncherSettings>(
                stream, JsonOptions, cancellationToken);

            if (settings is null)
            {
                return new LauncherSettings();
            }

            settings.MaximumRamMb = Math.Clamp(settings.MaximumRamMb, 1024, 16384);
            settings.BackgroundDimPercent = Math.Clamp(settings.BackgroundDimPercent, 10, 90);
            settings.WallpaperDepthPercent = Math.Clamp(settings.WallpaperDepthPercent, 0, 100);
            settings.WallpaperClarityPercent = Math.Clamp(settings.WallpaperClarityPercent, 0, 100);
            settings.WallpaperContrastPercent = Math.Clamp(settings.WallpaperContrastPercent, 50, 160);
            settings.WallpaperWarmthPercent = Math.Clamp(settings.WallpaperWarmthPercent, -50, 50);
            settings.WallpaperVignettePercent = Math.Clamp(settings.WallpaperVignettePercent, 0, 100);
            settings.WallpaperSaturationPercent = Math.Clamp(settings.WallpaperSaturationPercent, 0, 160);
            settings.WallpaperZoomPercent = Math.Clamp(settings.WallpaperZoomPercent, 100, 180);
            settings.WallpaperOffsetXPercent = Math.Clamp(settings.WallpaperOffsetXPercent, -100, 100);
            settings.WallpaperOffsetYPercent = Math.Clamp(settings.WallpaperOffsetYPercent, -100, 100);
            settings.TabOpacityPercent = Math.Clamp(settings.TabOpacityPercent, 20, 100);
            settings.DrawerBackgroundOpacityPercent = Math.Clamp(settings.DrawerBackgroundOpacityPercent, 55, 100);
            settings.AccentIntensityPercent = Math.Clamp(settings.AccentIntensityPercent, 0, 150);
            settings.ThemePreset = settings.ThemePreset is "Graphite" or "Ice" or "Violet" or "Emerald" or "Amber" or "Rose" or "Ocean"
                ? settings.ThemePreset
                : "Graphite";
            settings.ButtonSoundPreset = settings.ButtonSoundPreset is "SoftTouch" or "Glass" or "Pixel" or "Muted"
                ? settings.ButtonSoundPreset
                : "SoftTouch";
            settings.SelectedLoader = settings.SelectedLoader is "Vanilla" or "Fabric" or "Forge" or "NeoForge" or "Quilt"
                ? settings.SelectedLoader
                : "Vanilla";
            settings.SelectedModpackId = string.IsNullOrWhiteSpace(settings.SelectedModpackId)
                ? string.Empty
                : settings.SelectedModpackId.Trim();
            return settings;
        }
        catch (JsonException)
        {
            return new LauncherSettings();
        }
        catch (IOException)
        {
            return new LauncherSettings();
        }
    }

    public async Task SaveAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = Path.GetDirectoryName(_settingsFile)
            ?? throw new InvalidOperationException("Не удалось определить папку настроек.");

        Directory.CreateDirectory(directory);

        await using var stream = new FileStream(
            _settingsFile,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);

        await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
    }
}
