using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class ProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public async Task<CreatedProfile> CreateVanillaProfileAsync(
        MinecraftVersion version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var instancesRoot = Path.Combine(appData, "VectorLauncher", "instances");
        Directory.CreateDirectory(instancesRoot);

        var safeVersionId = MakeSafeFolderName(version.Id);
        var profileFolderName = $"vanilla-{safeVersionId}-{Guid.NewGuid():N}";
        var profileDirectory = Path.Combine(instancesRoot, profileFolderName);
        var gameDirectory = Path.Combine(profileDirectory, ".minecraft");

        Directory.CreateDirectory(gameDirectory);

        var profile = new CreatedProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = $"Vanilla {version.Id}",
            GameVersion = version.Id,
            Loader = "Vanilla",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            DirectoryPath = profileDirectory,
            GameDirectory = gameDirectory
        };

        var profileFile = Path.Combine(profileDirectory, "profile.json");
        await using var file = File.Create(profileFile);
        await JsonSerializer.SerializeAsync(file, profile, JsonOptions, cancellationToken);

        return profile;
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

public sealed class CreatedProfile
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("gameVersion")]
    public string GameVersion { get; init; } = string.Empty;

    [JsonPropertyName("loader")]
    public string Loader { get; init; } = string.Empty;

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; init; }

    [JsonPropertyName("directoryPath")]
    public string DirectoryPath { get; init; } = string.Empty;

    [JsonPropertyName("gameDirectory")]
    public string GameDirectory { get; init; } = string.Empty;
}
