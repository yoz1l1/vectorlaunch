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
    // This local author label is not an online account or identity.
    [JsonPropertyName("creatorNicknameSnapshot")]
    public string CreatedByNicknameSnapshot { get; set; } = "Не указан";

    [JsonPropertyName("archivePath")]
    public string ArchivePath { get; set; } = string.Empty;

    [JsonPropertyName("workspacePath")]
    public string WorkspacePath { get; set; } = string.Empty;

    [JsonPropertyName("minecraftVersion")]
    public string MinecraftVersion { get; set; } = "1.20.1";

    [JsonPropertyName("loader")]
    public string Loader { get; set; } = "Forge";

    [JsonPropertyName("workspaceFingerprint")]
    public string WorkspaceFingerprint { get; set; } = string.Empty;

    // Public catalogue identifiers are paired with a per-publication DPAPI-protected owner key.
    [JsonPropertyName("communityDriveUrl")]
    public string CommunityDriveUrl { get; set; } = string.Empty;

    [JsonPropertyName("communityPublicationId")]
    public string CommunityPublicationId { get; set; } = string.Empty;

    [JsonPropertyName("communityEditTokenProtected")]
    public string CommunityEditTokenProtected { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsPublishedToCommunity => !string.IsNullOrWhiteSpace(CommunityPublicationId)
        && !string.IsNullOrWhiteSpace(CommunityEditTokenProtected);

    [JsonIgnore]
    public string DisplayCommunityStatus => IsPublishedToCommunity ? "В КАТАЛОГЕ" : "ЛИЧНАЯ";

    [JsonPropertyName("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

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
    public string DisplayCreatorNickname =>
        string.IsNullOrWhiteSpace(CreatedByNicknameSnapshot)
            ? "Автор не указан"
            : CreatedByNicknameSnapshot;

    [JsonIgnore]
    public string DisplayCreator => $"Создатель: {DisplayCreatorNickname}";

    [JsonIgnore]
    public string DisplayVisibility => "ЛИЧНАЯ";
}