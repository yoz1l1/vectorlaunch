using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LauncherSettings
{
    [JsonPropertyName("playerNickname")]
    public string PlayerNickname { get; set; } = "VectorPlayer";

    [JsonPropertyName("maximumRamMb")]
    public int MaximumRamMb { get; set; } = 4096;
}
