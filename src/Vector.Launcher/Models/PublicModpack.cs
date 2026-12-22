using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class PublicModpack
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("published_by_nickname_snapshot")]
    public string CreatorNickname { get; set; } = "Автор Vector";

    [JsonPropertyName("minecraft_version")]
    public string MinecraftVersion { get; set; } = string.Empty;

    [JsonPropertyName("loader")]
    public string Loader { get; set; } = "Vanilla";

    [JsonPropertyName("archive_size_bytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonIgnore]
    public string DisplaySize => SizeBytes >= 1024L * 1024L
        ? $"{SizeBytes / (1024d * 1024d):0.#} МБ"
        : $"{Math.Max(1, SizeBytes / 1024d):0} КБ";

    [JsonIgnore]
    public string DisplayMeta => string.Join(" · ",
        new[] { MinecraftVersion, Loader, DisplaySize }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    [JsonIgnore]
    public string DisplayCreator => $"Автор: {CreatorNickname}";

    [JsonIgnore]
    public string DisplayPublishedAt => PublishedAt?.ToLocalTime().ToString("dd.MM.yyyy")
        ?? "Дата не указана";
}