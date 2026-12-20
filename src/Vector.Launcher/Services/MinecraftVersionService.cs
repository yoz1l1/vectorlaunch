using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Vector.Launcher.Services;

public sealed class MinecraftVersionService
{
    private static readonly Uri ManifestUri =
        new("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json");

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<IReadOnlyList<Models.MinecraftVersion>> GetVersionsAsync(
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ManifestUri);
        request.Headers.UserAgent.ParseAdd("VectorLauncher/0.2.0");

        using var response = await Client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<MinecraftVersionManifest>(
            stream,
            JsonOptions,
            cancellationToken);

        if (manifest?.Versions is null || manifest.Versions.Count == 0)
        {
            throw new InvalidDataException("Сервер версий вернул пустой или некорректный манифест.");
        }

        return manifest.Versions;
    }
}
