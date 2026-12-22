using System.IO;
using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LocalModpack
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    // Immutable display-name snapshot captured when the pack is first created/imported.
    // The online publication flow will capture the authenticated Vector ID nickname again at upload time.
    [JsonPropertyName("creatorNicknameSnapshot")]
    public string CreatedByNicknameSnapshot { get; set; } = "Не указан";

    [JsonPropertyName("archivePath")]
    public string ArchivePath { get; set; } = string.Empty;

    [JsonPropertyName("workspacePath")]
    public string WorkspacePath { get; set; } = string.Empty;

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    // Private by default. This flag is only set by the authenticated online publishing flow.
    [JsonPropertyName("isPublic")]
    public bool IsPublic { get; set; }

    [JsonPropertyName("publishedByNicknameSnapshot")]
    public string PublishedByNicknameSnapshot { get; set; } = string.Empty;

    [JsonPropertyName("publishedAtUtc")]
    public DateTimeOffset? PublishedAtUtc { get; set; }

    [JsonPropertyName("remoteId")]
    public string RemoteId { get; set; } = string.Empty;

    [JsonPropertyName("remoteStoragePath")]
    public string RemoteStoragePath { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasWorkspace => !string.IsNullOrWhiteSpace(WorkspacePath);

    [JsonIgnore]
    public string DisplayFileName => Path.GetFileName(ArchivePath);

    [JsonIgnore]
    public string DisplaySize => SizeBytes >= 1024L * 1024L
        ? $"{SizeBytes / (1024d * 1024d):0.#} МБ"
        : $"{Math.Max(1, SizeBytes / 1024d):0} КБ";

    [JsonIgnore]
    public string DisplayCreatedAt => CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    [JsonIgnore]
    public string DisplayCreatorNickname
    {
        get
        {
            var publishedAuthor = IsPublic ? PublishedByNicknameSnapshot : string.Empty;
            if (!string.IsNullOrWhiteSpace(publishedAuthor))
                return publishedAuthor;
            return string.IsNullOrWhiteSpace(CreatedByNicknameSnapshot)
                ? "Автор не указан"
                : CreatedByNicknameSnapshot;
        }
    }

    [JsonIgnore]
    public string DisplayCreator => $"Создатель: {DisplayCreatorNickname}";

    [JsonIgnore]
    public string DisplayVisibility => IsPublic ? "ОПУБЛИКОВАНА" : "ЛИЧНАЯ";
}