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

    // Root folder containing the isolated .minecraft directory for each Vector profile.
    public string InstancesRoot => _instancesRoot;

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

    public async Task<LauncherProfile> CreateProfileAsync(
        MinecraftVersion version,
        string loader,
        string? loaderVersion,
        int maximumRamMb,
        CancellationToken cancellationToken = default,
        string? profileName = null,
        string? localModpackId = null)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (string.IsNullOrWhiteSpace(version.Id))
            throw new ArgumentException("У версии Minecraft отсутствует идентификатор.", nameof(version));

        var supportedLoaders = new[] { "Vanilla", "Fabric", "Forge", "NeoForge", "Quilt" };
        if (!supportedLoaders.Contains(loader, StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException($"Загрузчик {loader} не поддерживается.");

        Directory.CreateDirectory(_instancesRoot);

        var safeVersionId = MakeSafeFolderName(version.Id);
        var safeLoader = MakeSafeFolderName(loader.ToLowerInvariant());
        var profileDirectory = Path.Combine(
            _instancesRoot,
            $"{safeLoader}-{safeVersionId}-{Guid.NewGuid():N}");

        var gameDirectory = Path.Combine(profileDirectory, ".minecraft");
        Directory.CreateDirectory(gameDirectory);

        var displayLoader = string.Equals(loader, "Vanilla", StringComparison.OrdinalIgnoreCase)
            ? "Vanilla"
            : loader;

        var profile = new LauncherProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(profileName)
                ? $"{version.Id} · {displayLoader}"
                : profileName.Trim(),
            GameVersion = version.Id,
            LocalModpackId = string.IsNullOrWhiteSpace(localModpackId) ? string.Empty : localModpackId.Trim(),
            Loader = displayLoader,
            LoaderVersion = loaderVersion ?? string.Empty,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            DirectoryPath = profileDirectory,
            GameDirectory = gameDirectory,
            MaximumRamMb = Math.Clamp(maximumRamMb, 1024, 16384),
            IsInstalled = false
        };

        await SaveAsync(profile, cancellationToken);
        return profile;
    }

    public async Task<LauncherProfile> GetOrCreateProfileAsync(
        MinecraftVersion version,
        string loader,
        string? loaderVersion,
        int maximumRamMb,
        CancellationToken cancellationToken = default,
        string? localModpackId = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        var requestedModpackId = localModpackId?.Trim() ?? string.Empty;

        var profiles = await GetProfilesAsync(cancellationToken);
        var existing = profiles
            .Where(profile =>
                string.Equals(profile.GameVersion, version.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(profile.Loader, loader, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(profile.LocalModpackId ?? string.Empty, requestedModpackId, StringComparison.Ordinal))
            .OrderByDescending(profile => profile.CreatedAtUtc)
            .FirstOrDefault(profile =>
                IsSafeProfileDirectory(profile.DirectoryPath) &&
                IsPathWithin(profile.DirectoryPath, profile.GameDirectory));

        if (existing is not null)
        {
            existing.MaximumRamMb = Math.Clamp(maximumRamMb, 1024, 16384);
            if (!string.IsNullOrWhiteSpace(loaderVersion))
                existing.LoaderVersion = loaderVersion;

            Directory.CreateDirectory(existing.GameDirectory);
            return existing;
        }

        return await CreateProfileAsync(
            version,
            loader,
            loaderVersion,
            maximumRamMb,
            cancellationToken,
            localModpackId: requestedModpackId);
    }

    private bool IsSafeProfileDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
            return false;

        try
        {
            var root = Path.GetFullPath(_instancesRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(directoryPath);
            return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsPathWithin(string? rootDirectory, string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        try
        {
            var root = Path.GetFullPath(rootDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(candidatePath);
            return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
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
        var temporaryFile = profileFile + ".tmp";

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
                await JsonSerializer.SerializeAsync(stream, profile, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryFile, profileFile, overwrite: true);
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
                // Cleanup must not hide the original profile-save failure.
            }
            catch (UnauthorizedAccessException)
            {
                // Cleanup must not hide the original profile-save failure.
            }
        }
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
