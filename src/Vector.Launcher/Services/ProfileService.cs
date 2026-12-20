using System.IO;
using System.Text.Json;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class ProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _instancesRoot;

    public ProfileService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _instancesRoot = Path.Combine(appData, "VectorLauncher", "instances");
    }

    public async Task<IReadOnlyList<LauncherProfile>> GetProfilesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_instancesRoot))
        {
            return [];
        }

        var profiles = new List<LauncherProfile>();

        foreach (var directory in Directory.EnumerateDirectories(_instancesRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var profileFile = Path.Combine(directory, "profile.json");
            if (!File.Exists(profileFile))
            {
                continue;
            }

            try
            {
                await using var stream = File.OpenRead(profileFile);
                var profile = await JsonSerializer.DeserializeAsync<LauncherProfile>(
                    stream, JsonOptions, cancellationToken);

                if (profile is not null)
                {
                    profiles.Add(profile);
                }
            }
            catch (JsonException)
            {
                // A damaged profile is skipped; it must not prevent other profiles from loading.
            }
            catch (IOException)
            {
                // A profile may be temporarily unavailable while another process is updating it.
            }
        }

        return profiles
            .OrderByDescending(profile => profile.CreatedAtUtc)
            .ToArray();
    }

    public async Task<LauncherProfile> CreateVanillaProfileAsync(
        MinecraftVersion version,
        int maximumRamMb,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (string.IsNullOrWhiteSpace(version.Id))
        {
            throw new ArgumentException("У версии Minecraft отсутствует идентификатор.", nameof(version));
        }

        Directory.CreateDirectory(_instancesRoot);

        var safeVersionId = MakeSafeFolderName(version.Id);
        var profileDirectory = Path.Combine(
            _instancesRoot,
            $"vanilla-{safeVersionId}-{Guid.NewGuid():N}");

        // CmlLib uses this directory as the Minecraft root:
        // assets/, libraries/, versions/, runtime/, etc.
        var gameDirectory = Path.Combine(profileDirectory, ".minecraft");
        Directory.CreateDirectory(gameDirectory);

        var profile = new LauncherProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = $"Minecraft {version.Id}",
            GameVersion = version.Id,
            Loader = "Vanilla",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            DirectoryPath = profileDirectory,
            GameDirectory = gameDirectory,
            MaximumRamMb = Math.Clamp(maximumRamMb, 1024, 16384),
            IsInstalled = false
        };

        await SaveAsync(profile, cancellationToken);
        return profile;
    }

    public async Task SaveAsync(
        LauncherProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(profile.DirectoryPath))
        {
            throw new ArgumentException("У профиля отсутствует путь.", nameof(profile));
        }

        Directory.CreateDirectory(profile.DirectoryPath);
        var profileFile = Path.Combine(profile.DirectoryPath, "profile.json");

        await using var stream = new FileStream(
            profileFile,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);

        await JsonSerializer.SerializeAsync(stream, profile, JsonOptions, cancellationToken);
    }

    private static string MakeSafeFolderName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(character =>
            invalidCharacters.Contains(character) || character is '/' or '\\'
                ? '_'
                : character).ToArray());

        return string.IsNullOrWhiteSpace(safe) ? "minecraft" : safe;
    }
}
