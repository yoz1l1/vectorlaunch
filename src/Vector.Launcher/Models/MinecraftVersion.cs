using System.Globalization;
using System.Text.Json.Serialization;

namespace Vector.Launcher.Models;

public sealed class MinecraftVersion
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("time")]
    public string Time { get; set; } = string.Empty;

    [JsonPropertyName("releaseTime")]
    public string ReleaseTime { get; set; } = string.Empty;

    [JsonIgnore]
    public string DisplayType => Type switch
    {
        "release" => "Релиз",
        "snapshot" => "Снапшот",
        "old_beta" => "Старая бета",
        "old_alpha" => "Старая альфа",
        _ => Type
    };

    [JsonIgnore]
    public string DisplayReleaseTime =>
        DateTimeOffset.TryParse(ReleaseTime, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date)
            ? date.ToLocalTime().ToString("dd.MM.yyyy")
            : "Неизвестно";
}
