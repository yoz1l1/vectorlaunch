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
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var directory = Path.Combine(appData, "VectorLauncher");
        _settingsFile = Path.Combine(directory, "settings.json");
    }

    public async Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_settingsFile))
            return new LauncherSettings();

        try
        {
            await using var stream = File.OpenRead(_settingsFile);
            var settings = await JsonSerializer.DeserializeAsync<LauncherSettings>(
                stream, JsonOptions, cancellationToken);

            if (settings is null)
                return new LauncherSettings();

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
            settings.ThemePreset = settings.ThemePreset is "Graphite" or "Ice" or "Violet" or "Emerald" or "Amber" or "Rose" or "Ocean" or "Custom"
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
            settings.SelectedProfileId = string.IsNullOrWhiteSpace(settings.SelectedProfileId)
                ? string.Empty
                : settings.SelectedProfileId.Trim();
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

    // These are the only settings write entry points. Each writes one settings group,
    // preserving the other group exactly as it exists on disk.
    public Task SaveProfileSettingsAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default) =>
        SaveSectionAsync(settings, CopyProfileSettings, cancellationToken);

    public Task SaveAppearanceSettingsAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default) =>
        SaveSectionAsync(settings, CopyAppearanceSettings, cancellationToken);

    public Task SaveSelectedProfileIdAsync(
        string? profileId,
        CancellationToken cancellationToken = default)
    {
        var selectedProfile = new LauncherSettings
        {
            SelectedProfileId = string.IsNullOrWhiteSpace(profileId) ? string.Empty : profileId.Trim()
        };
        return SaveSectionAsync(
            selectedProfile,
            (source, target) => target.SelectedProfileId = source.SelectedProfileId,
            cancellationToken);
    }

    private async Task SaveSectionAsync(
        LauncherSettings source,
        Action<LauncherSettings, LauncherSettings> copySection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var merged = await LoadAsync(cancellationToken);
            copySection(source, merged);
            await WriteAtomicAsync(merged, cancellationToken);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private static void CopyProfileSettings(LauncherSettings source, LauncherSettings target)
    {
        target.PlayerNickname = source.PlayerNickname;
        target.MaximumRamMb = source.MaximumRamMb;
        target.SelectedVersionId = source.SelectedVersionId;
        target.SelectedLoader = source.SelectedLoader;
        target.SelectedModpackId = source.SelectedModpackId;
        target.SelectedProfileId = source.SelectedProfileId;
        target.GameWidth = source.GameWidth;
        target.GameHeight = source.GameHeight;
        target.IsFullscreen = source.IsFullscreen;
    }

    private static void CopyAppearanceSettings(LauncherSettings source, LauncherSettings target)
    {
        target.WallpaperPath = source.WallpaperPath;
        target.BackgroundDimPercent = source.BackgroundDimPercent;
        target.WallpaperDepthPercent = source.WallpaperDepthPercent;
        target.WallpaperClarityPercent = source.WallpaperClarityPercent;
        target.WallpaperContrastPercent = source.WallpaperContrastPercent;
        target.WallpaperWarmthPercent = source.WallpaperWarmthPercent;
        target.WallpaperVignettePercent = source.WallpaperVignettePercent;
        target.WallpaperSaturationPercent = source.WallpaperSaturationPercent;
        target.WallpaperZoomPercent = source.WallpaperZoomPercent;
        target.WallpaperOffsetXPercent = source.WallpaperOffsetXPercent;
        target.WallpaperOffsetYPercent = source.WallpaperOffsetYPercent;
        target.ThemePreset = source.ThemePreset;
        target.TabOpacityPercent = source.TabOpacityPercent;
        target.DrawerBackgroundOpacityPercent = source.DrawerBackgroundOpacityPercent;
        target.AccentGradientStops = source.AccentGradientStops;
        target.ButtonSoundPreset = source.ButtonSoundPreset;
    }

    private async Task WriteAtomicAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_settingsFile)
            ?? throw new InvalidOperationException("Не удалось определить папку настроек.");

        Directory.CreateDirectory(directory);
        var temporaryFile = _settingsFile + ".tmp";

        try
        {
            await using (var stream = new FileStream(
                temporaryFile,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryFile, _settingsFile, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryFile))
                    File.Delete(temporaryFile);
            }
            catch (IOException)
            {
                // A failed cleanup must not hide the original save error.
            }
            catch (UnauthorizedAccessException)
            {
                // A failed cleanup must not hide the original save error.
            }
        }
    }
}