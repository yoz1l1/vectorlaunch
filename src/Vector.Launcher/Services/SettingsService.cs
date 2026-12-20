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
            settings.BackgroundDimPercent = Math.Clamp(settings.BackgroundDimPercent, 25, 90);
            settings.MusicVolumePercent = Math.Clamp(settings.MusicVolumePercent, 0, 30);
            settings.SelectedLoader = settings.SelectedLoader is "Vanilla" or "Fabric" or "Forge" or "NeoForge" or "Quilt"
                ? settings.SelectedLoader
                : "Vanilla";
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
