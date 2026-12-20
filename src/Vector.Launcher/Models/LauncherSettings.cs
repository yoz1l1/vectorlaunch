using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LauncherSettings
{
    [JsonPropertyName("maximumRamMb")]
    public int MaximumRamMb { get; set; } = 4096;
}
