using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LauncherProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("gameVersion")]
    public string GameVersion { get; set; } = string.Empty;

    [JsonPropertyName("loader")]
    public string Loader { get; set; } = "Vanilla";

    [JsonPropertyName("loaderVersion")]
    public string LoaderVersion { get; set; } = string.Empty;

    [JsonPropertyName("installedVersionId")]
    public string InstalledVersionId { get; set; } = string.Empty;

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("directoryPath")]
    public string DirectoryPath { get; set; } = string.Empty;

    [JsonPropertyName("gameDirectory")]
    public string GameDirectory { get; set; } = string.Empty;

    [JsonPropertyName("isInstalled")]
    public bool IsInstalled { get; set; }

    [JsonPropertyName("maximumRamMb")]
    public int MaximumRamMb { get; set; } = 4096;

    [JsonPropertyName("localModpackId")]
    public string LocalModpackId { get; set; } = string.Empty;

    [JsonPropertyName("appliedModpackUpdatedAtUtc")]
    public DateTimeOffset AppliedModpackUpdatedAtUtc { get; set; }

    [JsonPropertyName("appliedModpackFingerprint")]
    public string AppliedModpackFingerprint { get; set; } = string.Empty;

    [JsonIgnore]
    public string DisplayCreatedAt => CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    [JsonIgnore]
    public string DisplayStatus => IsInstalled ? "Установлен" : "Не установлен";
}