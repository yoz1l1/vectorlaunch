using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class LauncherSettings
{
    [JsonPropertyName("playerNickname")]
    public string PlayerNickname { get; set; } = "VectorPlayer";

    [JsonPropertyName("maximumRamMb")]
    public int MaximumRamMb { get; set; } = 4096;

    [JsonPropertyName("selectedVersionId")]
    public string SelectedVersionId { get; set; } = string.Empty;

    [JsonPropertyName("selectedLoader")]
    public string SelectedLoader { get; set; } = "Vanilla";

    [JsonPropertyName("gameWidth")]
    public int GameWidth { get; set; } = 1280;

    [JsonPropertyName("gameHeight")]
    public int GameHeight { get; set; } = 720;

    [JsonPropertyName("isFullscreen")]
    public bool IsFullscreen { get; set; }

    [JsonPropertyName("wallpaperPath")]
    public string WallpaperPath { get; set; } = string.Empty;

    [JsonPropertyName("backgroundDimPercent")]
    public int BackgroundDimPercent { get; set; } = 66;

    [JsonPropertyName("ambientMusicEnabled")]
    public bool AmbientMusicEnabled { get; set; } = true;

    [JsonPropertyName("musicVolumePercent")]
    public int MusicVolumePercent { get; set; } = 12;
}