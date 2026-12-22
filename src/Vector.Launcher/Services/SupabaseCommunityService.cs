using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

/// <summary>
/// Anonymous access to the public community catalogue.
/// Archive files stay in each creator's Google Drive account.
/// </summary>
public sealed class SupabaseCommunityService : IDisposable
{
    private const string BundledProjectUrl = "https://feyxldpkwomajbykwysz.supabase.co";
    private const string BundledPublishableKey = "sb_publishable_KFdxr5NbE9wHff_uITsv5w_Esa5X0jb";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly Regex DriveFileIdPattern =
        new("^[A-Za-z0-9_-]{10,200}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly string _configPath;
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
        _configuration = LoadConfiguration();
    }

    public static string CreateOwnerToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        try
        {
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static string ProtectOwnerToken(string token) => WindowsSecretProtection.Protect(token);

    public static string UnprotectOwnerToken(string protectedToken) => WindowsSecretProtection.Unprotect(protectedToken);

    public async Task<IReadOnlyList<PublicModpack>> SearchPublicModpacksAsync(
        string? query,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        var url = $"{RestUri("community_modpacks")}?select=id,name,description,creator_nickname,minecraft_version,loader,drive_url,mods_list,created_at&is_public=eq.true&order=created_at.desc&limit=80";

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
            var filter = $"(name.ilike.*{escaped}*,description.ilike.*{escaped}*,creator_nickname.ilike.*{escaped}*)";
            url += "&or=" + Uri.EscapeDataString(filter);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddPublicHeaders(request);
        var packs = await SendJsonAsync<List<PublicModpack>>(request, cancellationToken);
        return packs ?? [];
    }

    public async Task<string> SubmitCommunityModpackAsync(
        string name,
        string creatorNickname,
        string description,
        string minecraftVersion,
        string loader,
        string driveUrl,
        string modsList,
        string ownerToken,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        if (!TryNormalizeGoogleDriveUrl(driveUrl, out var normalizedUrl, out var validationError))
            throw new InvalidDataException(validationError);
        if (string.IsNullOrWhiteSpace(ownerToken) || ownerToken.Length is < 43 or > 64)
            throw new InvalidDataException("Не удалось создать защищённый ключ владельца публикации.");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUri("modpack-submit"))
        {
            Content = JsonContent.Create(new
            {
                name,
                creator_nickname = creatorNickname,
                description,
                minecraft_version = minecraftVersion,
                loader,
                drive_url = normalizedUrl,
                mods_list = modsList,
                owner_token = ownerToken
            })
        };
        AddPublicHeaders(request);

        var result = await SendJsonAsync<SubmissionResponse>(request, cancellationToken);
        if (string.IsNullOrWhiteSpace(result?.Id))
            throw new InvalidDataException("Сервер не подтвердил публикацию сборки.");

        return result.Id;
    }

    public async Task UpdateCommunityModpackAsync(
        string id,
        string name,
        string creatorNickname,
        string description,
        string minecraftVersion,
        string loader,
        string driveUrl,
        string modsList,
        string ownerToken,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Не указан ID публикации.", nameof(id));
        if (!TryNormalizeGoogleDriveUrl(driveUrl, out var normalizedUrl, out var validationError))
            throw new InvalidDataException(validationError);
        if (string.IsNullOrWhiteSpace(ownerToken) || ownerToken.Length is < 43 or > 64)
            throw new InvalidDataException("Не найден защищённый ключ владельца публикации.");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUri("modpack-manage"))
        {
            Content = JsonContent.Create(new
            {
                id,
                owner_token = ownerToken,
                name,
                creator_nickname = creatorNickname,
                description,
                minecraft_version = minecraftVersion,
                loader,
                drive_url = normalizedUrl,
                mods_list = modsList
            })
        };
        AddPublicHeaders(request);

        var result = await SendJsonAsync<SubmissionResponse>(request, cancellationToken);
        if (!string.Equals(result?.Id, id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Сервер не подтвердил обновление публикации.");
    }

    public static bool TryNormalizeGoogleDriveUrl(
        string? input,
        out string normalizedUrl,
        out string error)
    {
        normalizedUrl = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input) || input.Length > 512 ||
            !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri))
        {
            error = "Вставь полную ссылку на файл Google Drive.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.IdnHost, "drive.google.com", StringComparison.OrdinalIgnoreCase) ||
            (!uri.IsDefaultPort && uri.Port != 443) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Разрешены только HTTPS-ссылки с точным доменом drive.google.com. Другие сайты запрещены.";
            return false;
        }

        string? fileId = null;
        var path = uri.AbsolutePath.TrimEnd('/');
        var fileMatch = Regex.Match(
            path,
            "^/file/d/([A-Za-z0-9_-]{10,200})/(?:view|preview)$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (fileMatch.Success)
        {
            fileId = fileMatch.Groups[1].Value;
        }
        else if (path.Equals("/open", StringComparison.OrdinalIgnoreCase) ||
                 path.Equals("/uc", StringComparison.OrdinalIgnoreCase))
        {
            var ids = uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(parts => parts.Length == 2 &&
                                Uri.UnescapeDataString(parts[0]).Equals("id", StringComparison.OrdinalIgnoreCase))
                .Select(parts => Uri.UnescapeDataString(parts[1]))
                .ToArray();

            if (ids.Length == 1)
                fileId = ids[0];
        }

        if (fileId is null || !DriveFileIdPattern.IsMatch(fileId))
        {
            error = "Это не ссылка на отдельный файл Google Drive. Нужна ссылка вида drive.google.com/file/d/…/view.";
            return false;
        }

        string? resourceKey = null;
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 &&
                Uri.UnescapeDataString(pair[0]).Equals("resourcekey", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = Uri.UnescapeDataString(pair[1]);
                if (Regex.IsMatch(candidate, "^[A-Za-z0-9_-]{1,256}$", RegexOptions.CultureInvariant))
                    resourceKey = candidate;
                break;
            }
        }

        normalizedUrl = "https://drive.google.com/file/d/" + fileId + "/view" +
            (resourceKey is null
                ? "?usp=sharing"
                : "?resourcekey=" + Uri.EscapeDataString(resourceKey) + "&usp=sharing");
        return true;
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

    private static SupabaseRequestException CreateRequestException(
        HttpStatusCode status,
        string body)
    {
        var message = body;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            foreach (var key in new[] { "message", "error", "hint" })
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
            throw new InvalidOperationException("Онлайн-каталог не настроен. Проверь публичную конфигурацию Supabase.");
    }

    public void Dispose() => _http.Dispose();

    private sealed class SubmissionResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;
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
