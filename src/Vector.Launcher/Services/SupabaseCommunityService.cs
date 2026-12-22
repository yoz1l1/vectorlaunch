using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

/// <summary>
/// Anonymous access to the public Vector modpack catalogue.
/// No player accounts, credentials, sessions or upload operations are used by the launcher.
/// </summary>
public sealed class SupabaseCommunityService : IDisposable
{
    // Public client configuration. This publishable key is safe to include in a desktop client.
    private const string BundledProjectUrl = "https://feyxldpkwomajbykwysz.supabase.co";
    private const string BundledPublishableKey = "sb_publishable_KFdxr5NbE9wHff_uITsv5w_Esa5X0jb";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    private readonly string _configPath;
    private readonly string _downloadDirectory;
    private CommunityCatalogConfiguration _configuration;

    public bool IsConfigured
    {
        get
        {
            _configuration = LoadConfiguration();
            return _configuration.IsValid;
        }
    }

    public SupabaseCommunityService()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "VectorLauncher");
        Directory.CreateDirectory(root);

        _configPath = Path.Combine(root, "community-catalog.json");
        _downloadDirectory = Path.Combine(root, "downloads");
        Directory.CreateDirectory(_downloadDirectory);
        _configuration = LoadConfiguration();
    }

    public async Task<IReadOnlyList<PublicModpack>> SearchPublicModpacksAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        var url = $"{RestUri("modpacks")}?select=id,name,description,published_by_nickname_snapshot,minecraft_version,loader,archive_size_bytes,sha256,published_at&is_public=eq.true&order=published_at.desc&limit=80";

        if (!string.IsNullOrWhiteSpace(query))
        {
            var safeQuery = query.Trim();
            if (safeQuery.Length > 80)
                safeQuery = safeQuery[..80];

            var escaped = safeQuery.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("*", "\\*", StringComparison.Ordinal)
                .Replace(",", "\\,", StringComparison.Ordinal)
                .Replace("(", "\\(", StringComparison.Ordinal)
                .Replace(")", "\\)", StringComparison.Ordinal);
            var filter = $"(name.ilike.*{escaped}*,description.ilike.*{escaped}*,published_by_nickname_snapshot.ilike.*{escaped}*)";
            url += "&or=" + Uri.EscapeDataString(filter);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddPublicHeaders(request);

        var packs = await SendJsonAsync<List<PublicModpack>>(request, cancellationToken);
        return packs ?? [];
    }

    public async Task<string> DownloadPublicArchiveAsync(
        PublicModpack pack,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        ArgumentNullException.ThrowIfNull(pack);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUri("modpack-download"))
        {
            Content = JsonContent.Create(new { modpack_id = pack.Id })
        };
        AddPublicHeaders(request);

        var result = await SendJsonAsync<DownloadFunctionResponse>(request, cancellationToken);
        if (string.IsNullOrWhiteSpace(result?.SignedUrl) ||
            !Uri.TryCreate(result.SignedUrl, UriKind.Absolute, out var signedUri) ||
            signedUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Каталог не вернул корректную HTTPS-ссылку на архив сборки.");
        }

        var projectUri = new Uri(_configuration.ProjectUrl, UriKind.Absolute);
        if (!string.Equals(signedUri.Host, projectUri.Host, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Каталог вернул ссылку на неизвестный сервер.");

        const long maximumArchiveSize = 500L * 1024L * 1024L;
        var destination = Path.Combine(_downloadDirectory, Guid.NewGuid().ToString("N") + ".zip");

        try
        {
            using var download = await _http.GetAsync(
                signedUri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            await EnsureSuccessAsync(download, cancellationToken);

            if (download.Content.Headers.ContentLength is > maximumArchiveSize)
                throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");

            await using (var source = await download.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(
                destination,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                useAsync: true))
            {
                var buffer = new byte[81920];
                long totalBytes = 0;
                int bytesRead;
                while ((bytesRead = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    totalBytes += bytesRead;
                    if (totalBytes > maximumArchiveSize)
                        throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");

                    await target.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                }

                await target.FlushAsync(cancellationToken);
            }

            await using (var verifyStream = File.OpenRead(destination))
            {
                var actualHash = Convert.ToHexString(
                    await SHA256.HashDataAsync(verifyStream, cancellationToken)).ToLowerInvariant();
                if (!string.Equals(actualHash, pack.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма архива не совпадает с каталогом.");
            }

            using (ZipFile.OpenRead(destination)) { }
            return destination;
        }
        catch
        {
            if (File.Exists(destination))
                File.Delete(destination);
            throw;
        }
    }

    private async Task<T?> SendJsonAsync<T>(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw CreateRequestException(response.StatusCode, body);

        if (string.IsNullOrWhiteSpace(body))
            return default;

        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Supabase вернул ответ в неожиданном формате.", ex);
        }
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw CreateRequestException(response.StatusCode, body);
    }

    private static SupabaseRequestException CreateRequestException(
        HttpStatusCode status,
        string body)
    {
        var message = body;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            foreach (var key in new[] { "msg", "message", "error_description", "error", "hint" })
            {
                if (root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    message = value.GetString() ?? body;
                    break;
                }
            }
        }
        catch (JsonException) { }

        return new SupabaseRequestException((int)status, message);
    }

    private void AddPublicHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublishableKey);
    }

    private Uri RestUri(string table) => new(
        _configuration.ProjectUrl.TrimEnd('/') + "/rest/v1/" + table);

    private Uri FunctionUri(string function) => new(
        _configuration.ProjectUrl.TrimEnd('/') + "/functions/v1/" + function);

    private CommunityCatalogConfiguration LoadConfiguration()
    {
        var environmentUrl = Environment.GetEnvironmentVariable("VECTOR_SUPABASE_URL");
        var environmentKey = Environment.GetEnvironmentVariable("VECTOR_SUPABASE_PUBLISHABLE_KEY");

        if (!string.IsNullOrWhiteSpace(environmentUrl) &&
            !string.IsNullOrWhiteSpace(environmentKey))
        {
            return new CommunityCatalogConfiguration(environmentUrl, environmentKey);
        }

        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var config = JsonSerializer.Deserialize<CommunityCatalogConfiguration>(json, JsonOptions);
                if (config?.IsValid == true)
                    return config;
            }
        }
        catch (IOException) { }
        catch (JsonException) { }

        return new CommunityCatalogConfiguration(BundledProjectUrl, BundledPublishableKey);
    }

    private void EnsureConfigured()
    {
        _configuration = LoadConfiguration();
        if (!_configuration.IsValid)
        {
            throw new InvalidOperationException("Онлайн-каталог не настроен. Проверь публичную конфигурацию Supabase.");
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed class DownloadFunctionResponse
    {
        [JsonPropertyName("signed_url")]
        public string SignedUrl { get; set; } = string.Empty;
    }
}

public sealed record CommunityCatalogConfiguration(
    [property: JsonPropertyName("projectUrl")] string ProjectUrl,
    [property: JsonPropertyName("publishableKey")] string PublishableKey)
{
    public bool IsValid =>
        Uri.TryCreate(ProjectUrl, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        (PublishableKey.StartsWith("sb_publishable_", StringComparison.Ordinal) ||
         PublishableKey.StartsWith("eyJ", StringComparison.Ordinal));
}

public sealed class SupabaseRequestException(int statusCode, string message)
    : Exception($"Supabase ({statusCode}): {message}")
{
    public int StatusCode { get; } = statusCode;
}
