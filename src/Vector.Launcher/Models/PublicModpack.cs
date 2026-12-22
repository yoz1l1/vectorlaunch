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

    [JsonPropertyName("creator_nickname")]
    public string CreatorNickname { get; set; } = "Автор не указан";

    [JsonPropertyName("minecraft_version")]
    public string MinecraftVersion { get; set; } = string.Empty;

    [JsonPropertyName("loader")]
    public string Loader { get; set; } = "Vanilla";

    [JsonPropertyName("drive_url")]
    public string DriveUrl { get; set; } = string.Empty;

    [JsonPropertyName("mods_list")]
    public string ModsList { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTimeOffset? CreatedAt { get; set; }

    [JsonIgnore]
    public IReadOnlyList<string> ModNames => (ModsList ?? string.Empty)
        .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Take(100)
        .ToArray();

    [JsonIgnore]
    public string DisplayMeta => string.Join(" · ",
        new[] { MinecraftVersion, Loader }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    [JsonIgnore]
    public string DisplayCreator => $"Автор: {CreatorNickname}";

    [JsonIgnore]
    public string DisplayCreatedAt => CreatedAt?.ToLocalTime().ToString("dd.MM.yyyy")
        ?? "Дата не указана";
}