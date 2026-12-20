using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Vector.Launcher.Models;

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
        // A slow connection must never make the launcher feel stuck.
        Timeout = TimeSpan.FromSeconds(8)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _cacheFile;

    public MinecraftVersionService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _cacheFile = Path.Combine(localAppData, "VectorLauncher", "Cache", "minecraft-versions.json");
    }

    public async Task<IReadOnlyList<MinecraftVersion>> GetVersionsAsync(
        CancellationToken cancellationToken = default)
    {
        var cached = await TryLoadCacheAsync(cancellationToken);
        var cacheIsFresh = cached is { Count: > 0 } &&
                           File.Exists(_cacheFile) &&
                           DateTime.UtcNow - File.GetLastWriteTimeUtc(_cacheFile) < TimeSpan.FromHours(24);

        if (cacheIsFresh)
            return cached!;

        try
        {
            var versions = await DownloadVersionsAsync(cancellationToken);
            await SaveCacheAsync(versions, cancellationToken);
            return versions;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && cached is { Count: > 0 })
        {
            return cached!;
        }
        catch (HttpRequestException) when (cached is { Count: > 0 })
        {
            return cached!;
        }
        catch (IOException) when (cached is { Count: > 0 })
        {
            return cached!;
        }
        catch (JsonException) when (cached is { Count: > 0 })
        {
            return cached!;
        }
    }

    private static async Task<IReadOnlyList<MinecraftVersion>> DownloadVersionsAsync(
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ManifestUri);
        request.Headers.UserAgent.ParseAdd("VectorLauncher/0.9.0");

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
            throw new InvalidDataException("Сервер версий вернул пустой или некорректный манифест.");

        return manifest.Versions;
    }

    private async Task<List<MinecraftVersion>?> TryLoadCacheAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(_cacheFile))
                return null;

            await using var stream = new FileStream(
                _cacheFile, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, useAsync: true);

            var cached = await JsonSerializer.DeserializeAsync<List<MinecraftVersion>>(
                stream, JsonOptions, cancellationToken);

            return cached is { Count: > 0 } ? cached : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task SaveCacheAsync(
        IReadOnlyList<MinecraftVersion> versions,
        CancellationToken cancellationToken)
    {
        try
        {
            var directory = Path.GetDirectoryName(_cacheFile)
                ?? throw new InvalidOperationException("Не удалось определить папку кэша.");
            Directory.CreateDirectory(directory);

            var temporaryFile = _cacheFile + ".tmp";
            await using (var stream = new FileStream(
                temporaryFile, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(
                    stream, versions, JsonOptions, cancellationToken);
            }

            File.Move(temporaryFile, _cacheFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache is optional. Fresh versions are still returned to the UI.
        }
    }
}