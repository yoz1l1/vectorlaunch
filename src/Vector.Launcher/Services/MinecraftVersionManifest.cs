using System.Text.Json.Serialization;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class MinecraftVersionManifest
{
    [JsonPropertyName("latest")]
    public LatestMinecraftVersions Latest { get; set; } = new();

    [JsonPropertyName("versions")]
    public List<MinecraftVersion> Versions { get; set; } = [];
}

public sealed class LatestMinecraftVersions
{
    [JsonPropertyName("release")]
    public string Release { get; set; } = string.Empty;

    [JsonPropertyName("snapshot")]
    public string Snapshot { get; set; } = string.Empty;
}
