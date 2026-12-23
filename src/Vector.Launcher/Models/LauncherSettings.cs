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

    [JsonPropertyName("selectedModpackId")]
    public string SelectedModpackId { get; set; } = string.Empty;

    [JsonPropertyName("selectedProfileId")]
    public string SelectedProfileId { get; set; } = string.Empty;

    [JsonPropertyName("gameWidth")]
    public int GameWidth { get; set; } = 1280;

    [JsonPropertyName("gameHeight")]
    public int GameHeight { get; set; } = 720;

    [JsonPropertyName("isFullscreen")]
    public bool IsFullscreen { get; set; }

    [JsonPropertyName("wallpaperPath")]
    public string WallpaperPath { get; set; } = string.Empty;

    [JsonPropertyName("backgroundDimPercent")]
    public int BackgroundDimPercent { get; set; } = 42;

    [JsonPropertyName("wallpaperDepthPercent")]
    public int WallpaperDepthPercent { get; set; } = 24;

    [JsonPropertyName("wallpaperClarityPercent")]
    public int WallpaperClarityPercent { get; set; } = 28;

    [JsonPropertyName("wallpaperContrastPercent")]
    public int WallpaperContrastPercent { get; set; } = 100;

    [JsonPropertyName("wallpaperWarmthPercent")]
    public int WallpaperWarmthPercent { get; set; } = 0;

    [JsonPropertyName("wallpaperVignettePercent")]
    public int WallpaperVignettePercent { get; set; } = 30;

    [JsonPropertyName("wallpaperSaturationPercent")]
    public int WallpaperSaturationPercent { get; set; } = 100;

    [JsonPropertyName("wallpaperZoomPercent")]
    public int WallpaperZoomPercent { get; set; } = 100;

    [JsonPropertyName("wallpaperOffsetXPercent")]
    public int WallpaperOffsetXPercent { get; set; }

    [JsonPropertyName("wallpaperOffsetYPercent")]
    public int WallpaperOffsetYPercent { get; set; }

    [JsonPropertyName("themePreset")]
    public string ThemePreset { get; set; } = "Graphite";

    [JsonPropertyName("tabOpacityPercent")]
    public int TabOpacityPercent { get; set; } = 88;

    [JsonPropertyName("drawerBackgroundOpacityPercent")]
    public int DrawerBackgroundOpacityPercent { get; set; } = 94;

    [JsonPropertyName("accentGradientStops")]
    public string AccentGradientStops { get; set; } = string.Empty;

    [JsonPropertyName("buttonSoundPreset")]
    public string ButtonSoundPreset { get; set; } = "SoftTouch";
}