using System.IO;
using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LocalModpack
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("archivePath")]
    public string ArchivePath { get; set; } = string.Empty;
    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }
    [JsonIgnore]
    public string DisplayFileName => Path.GetFileName(ArchivePath);
    [JsonIgnore]
    public string DisplaySize => SizeBytes >= 1024L * 1024L
        ? $"{SizeBytes / (1024d * 1024d):0.#} МБ"
        : $"{Math.Max(1, SizeBytes / 1024d):0} КБ";
    [JsonIgnore]
    public string DisplayCreatedAt => CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
}