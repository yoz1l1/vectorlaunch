using System.Globalization;
using System.Net.Http;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.IO.Compression;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed class SupabaseCommunityService : IDisposable
{
    // Public client configuration for the live Vector Catalog project.
    // This is a publishable key, not a service-role or secret key.
    private const string BundledProjectUrl = "https://feyxldpkwomajbykwysz.supabase.co";
    private const string BundledPublishableKey = "sb_publishable_KFdxr5NbE9wHff_uITsv5w_Esa5X0jb";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly byte[] SessionEntropy =
        SHA256.HashData(Encoding.UTF8.GetBytes("VectorLauncher.VectorId.Session.v1"));

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    private readonly string _configPath;
    private readonly string _sessionPath;
    private readonly string _pendingNicknamePath;
    private readonly string _downloadDirectory;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);

    private CommunityCatalogConfiguration _configuration;
    private VectorIdSession? _session;
    private string _currentNickname = string.Empty;

    public bool IsConfigured
    {
        get
        {
            _configuration = LoadConfiguration();
            return _configuration.IsValid;
        }
    }
    public bool IsSignedIn => _session is not null;
    public string CurrentNickname => _currentNickname;
    public string CurrentEmail => _session?.Email ?? string.Empty;
    public string ConfigurationPath => _configPath;

    public SupabaseCommunityService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var root = Path.Combine(appData, "VectorLauncher");
        Directory.CreateDirectory(root);
        _configPath = Path.Combine(root, "community-catalog.json");
        _sessionPath = Path.Combine(root, "vector-id.session");
        _pendingNicknamePath = Path.Combine(root, "vector-id.pending");
        _downloadDirectory = Path.Combine(root, "downloads");
        Directory.CreateDirectory(_downloadDirectory);
        _configuration = LoadConfiguration();
    }

    public async Task<bool> TryRestoreSessionAsync(
        string fallbackNickname,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return false;

        try
        {
            if (await LoadSessionAsync(cancellationToken) is null)
                return false;

            await GetValidSessionAsync(cancellationToken);
            var proposedNickname = LoadPendingNickname() ?? fallbackNickname;
            _currentNickname = await EnsureProfileAsync(proposedNickname, cancellationToken);
            ClearPendingNickname();
            return true;
        }
        catch (SupabaseRequestException ex) when (ex.StatusCode is 400 or 401 or 403)
        {
            ClearStoredSession();
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    public async Task<bool> SignUpAsync(
        string email,
        string password,
        string nickname,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        ValidateNickname(nickname);

        using var request = new HttpRequestMessage(HttpMethod.Post, AuthUri("signup"))
        {
            Content = JsonContent.Create(new
            {
                email = email.Trim(),
                password,
                data = new { nickname = nickname.Trim() }
            })
        };
        AddPublicHeaders(request);

        var response = await SendJsonAsync<AuthResponse>(request, cancellationToken);
        if (string.IsNullOrWhiteSpace(response?.AccessToken) ||
            string.IsNullOrWhiteSpace(response.RefreshToken) ||
            response.User?.Id is null)
        {
            // Keep the chosen public nickname until the user confirms email and signs in.
            await SavePendingNicknameAsync(nickname, cancellationToken);
            return false;
        }

        await SaveSessionAsync(CreateSession(response), cancellationToken);
        _currentNickname = await EnsureProfileAsync(nickname, cancellationToken);
        ClearPendingNickname();
        return true;
    }

    public async Task<string> SignInAsync(
        string email,
        string password,
        string nicknameForFirstLogin,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        using var request = new HttpRequestMessage(HttpMethod.Post, AuthUri("token?grant_type=password"))
        {
            Content = JsonContent.Create(new { email = email.Trim(), password })
        };
        AddPublicHeaders(request);

        var response = await SendJsonAsync<AuthResponse>(request, cancellationToken);
        if (response?.User?.Id is null || string.IsNullOrWhiteSpace(response.AccessToken))
            throw new InvalidOperationException("Supabase не вернул активную сессию Vector ID.");

        await SaveSessionAsync(CreateSession(response), cancellationToken);
        var proposedNickname = LoadPendingNickname() ?? nicknameForFirstLogin;
        _currentNickname = await EnsureProfileAsync(proposedNickname, cancellationToken);
        ClearPendingNickname();
        return _currentNickname;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        var session = _session ?? await LoadSessionAsync(cancellationToken);
        try
        {
            if (session is not null && IsConfigured)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, AuthUri("logout"));
                AddPublicHeaders(request, session.AccessToken);
                await SendWithoutResponseAsync(request, cancellationToken);
            }
        }
        finally
        {
            ClearStoredSession();
            ClearPendingNickname();
            _currentNickname = string.Empty;
        }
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

            // Search names, descriptions and immutable author snapshots via PostgREST OR filters.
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

    public async Task PublishAsync(
        LocalModpack localPack,
        string minecraftVersion,
        string loader,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        ArgumentNullException.ThrowIfNull(localPack);

        var session = await GetValidSessionAsync(cancellationToken);
        _currentNickname = await EnsureProfileAsync(
            string.IsNullOrWhiteSpace(_currentNickname) ? "VectorPlayer" : _currentNickname,
            cancellationToken);

        if (!File.Exists(localPack.ArchivePath))
            throw new FileNotFoundException("ZIP-архив сборки не найден.", localPack.ArchivePath);

        var remoteId = Guid.NewGuid().ToString("D");
        var storagePath = $"{session.UserId:D}/{remoteId}.zip";
        string checksum;
        await using (var stream = File.OpenRead(localPack.ArchivePath))
        {
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            checksum = Convert.ToHexString(hash).ToLowerInvariant();
        }

        var row = new
        {
            id = remoteId,
            owner_id = session.UserId,
            name = localPack.Name,
            description = localPack.Description,
            created_by_nickname_snapshot = localPack.CreatedByNicknameSnapshot,
            minecraft_version = string.IsNullOrWhiteSpace(minecraftVersion) ? "Не указана" : minecraftVersion,
            loader = string.IsNullOrWhiteSpace(loader) ? "Vanilla" : loader,
            archive_path = storagePath,
            archive_size_bytes = new FileInfo(localPack.ArchivePath).Length,
            sha256 = checksum,
            is_public = false
        };

        using (var insert = new HttpRequestMessage(HttpMethod.Post, RestUri("modpacks"))
        {
            Content = JsonContent.Create(row)
        })
        {
            AddAuthenticatedHeaders(insert, session.AccessToken);
            insert.Headers.TryAddWithoutValidation("Prefer", "return=minimal");
            await SendWithoutResponseAsync(insert, cancellationToken);
        }

        try
        {
            await UploadPrivateArchiveAsync(localPack.ArchivePath, storagePath, session.AccessToken, cancellationToken);

            using var publishRequest = new HttpRequestMessage(
                HttpMethod.Post,
                FunctionUri("modpack-publish"))
            {
                Content = JsonContent.Create(new { modpack_id = remoteId })
            };
            AddAuthenticatedHeaders(publishRequest, session.AccessToken);
            var result = await SendJsonAsync<PublishFunctionResponse>(publishRequest, cancellationToken);

            localPack.RemoteId = remoteId;
            localPack.RemoteStoragePath = storagePath;
            localPack.IsPublic = true;
            localPack.PublishedAtUtc = result?.PublishedAt ?? DateTimeOffset.UtcNow;
            localPack.PublishedByNicknameSnapshot = result?.PublishedByNicknameSnapshot ?? _currentNickname;
        }
        catch
        {
            // Roll back an incomplete publication attempt. If cleanup itself fails,
            // RLS still leaves the abandoned row and object private to their owner.
            await TryDeletePendingPublicationAsync(remoteId, storagePath, session.AccessToken, cancellationToken);
            throw;
        }
    }


    public async Task UpdatePublishedMetadataAsync(
        LocalModpack localPack,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        ArgumentNullException.ThrowIfNull(localPack);
        if (!localPack.IsPublic || !Guid.TryParse(localPack.RemoteId, out var remoteId))
            throw new InvalidOperationException("У сборки нет опубликованной записи в каталоге.");

        var session = await GetValidSessionAsync(cancellationToken);
        var uri = new Uri(
            RestUri("modpacks").AbsoluteUri +
            $"?id=eq.{remoteId:D}&owner_id=eq.{session.UserId:D}");

        using var request = new HttpRequestMessage(HttpMethod.Patch, uri)
        {
            Content = JsonContent.Create(new
            {
                name = localPack.Name,
                description = localPack.Description,
                updated_at = DateTimeOffset.UtcNow
            })
        };
        AddAuthenticatedHeaders(request, session.AccessToken);
        request.Headers.TryAddWithoutValidation("Prefer", "return=minimal");
        await SendWithoutResponseAsync(request, cancellationToken);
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
        if (string.IsNullOrWhiteSpace(result?.SignedUrl))
            throw new InvalidOperationException("Каталог не вернул ссылку на архив сборки.");

        using var download = await _http.GetAsync(
            result.SignedUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(download, cancellationToken);

        const long maximumArchiveSize = 500L * 1024L * 1024L;
        if (download.Content.Headers.ContentLength is > maximumArchiveSize)
            throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");

        var destination = Path.Combine(_downloadDirectory, Guid.NewGuid().ToString("N") + ".zip");
        await using (var source = await download.Content.ReadAsStreamAsync(cancellationToken))
        await using (var target = new FileStream(
            destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            await source.CopyToAsync(target, cancellationToken);
        }

        if (new FileInfo(destination).Length > maximumArchiveSize)
        {
            File.Delete(destination);
            throw new InvalidDataException("Архив превышает допустимый размер 500 МБ.");
        }

        try
        {
            await using var verifyStream = File.OpenRead(destination);
            var actualHash = Convert.ToHexString(
                await SHA256.HashDataAsync(verifyStream, cancellationToken)).ToLowerInvariant();
            if (!string.Equals(actualHash, pack.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Контрольная сумма архива не совпадает с каталогом.");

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

    private async Task UploadPrivateArchiveAsync(
        string archivePath,
        string storagePath,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var escapedPath = string.Join("/", storagePath.Split('/').Select(Uri.EscapeDataString));
        var url = new Uri(_configuration.ProjectUrl.TrimEnd('/') + "/storage/v1/object/modpacks/" + escapedPath);

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StreamContent(File.OpenRead(archivePath));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        request.Headers.TryAddWithoutValidation("x-upsert", "true");
        AddAuthenticatedHeaders(request, accessToken);
        await SendWithoutResponseAsync(request, cancellationToken);
    }

    private async Task<string> EnsureProfileAsync(
        string proposedNickname,
        CancellationToken cancellationToken)
    {
        var session = await GetValidSessionAsync(cancellationToken);
        using (var get = new HttpRequestMessage(
            HttpMethod.Get,
            $"{RestUri("vector_profiles")}?select=id,nickname&id=eq.{session.UserId:D}&limit=1"))
        {
            AddAuthenticatedHeaders(get, session.AccessToken);
            var existing = await SendJsonAsync<List<VectorProfileResponse>>(get, cancellationToken);
            if (existing is { Count: > 0 } &&
                !string.IsNullOrWhiteSpace(existing[0].Nickname))
            {
                return existing[0].Nickname;
            }
        }

        var nickname = NormalizeNickname(proposedNickname);
        using (var insert = new HttpRequestMessage(HttpMethod.Post, RestUri("vector_profiles"))
        {
            Content = JsonContent.Create(new { id = session.UserId, nickname })
        })
        {
            AddAuthenticatedHeaders(insert, session.AccessToken);
            insert.Headers.TryAddWithoutValidation("Prefer", "resolution=ignore-duplicates,return=minimal");
            await SendWithoutResponseAsync(insert, cancellationToken);
        }

        return nickname;
    }


    private async Task TryDeletePendingPublicationAsync(
        string remoteId,
        string storagePath,
        string accessToken,
        CancellationToken cancellationToken)
    {
        try
        {
            // A publication response can be lost after the server commits the public row.
            // Never delete its archive unless the row is confirmed to still be private.
            var statusUri = new Uri(
                RestUri("modpacks").AbsoluteUri +
                "?select=is_public&id=eq." + Uri.EscapeDataString(remoteId));
            using (var statusRequest = new HttpRequestMessage(HttpMethod.Get, statusUri))
            {
                AddAuthenticatedHeaders(statusRequest, accessToken);
                var states = await SendJsonAsync<List<ModpackPublicationStatus>>(statusRequest, cancellationToken);
                if (states?.Any(state => state.IsPublic) == true)
                    return;
            }

            using (var deleteObject = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(_configuration.ProjectUrl.TrimEnd('/') + "/storage/v1/object/modpacks")))
            {
                deleteObject.Content = JsonContent.Create(new { prefixes = new[] { storagePath } });
                AddAuthenticatedHeaders(deleteObject, accessToken);
                await SendWithoutResponseAsync(deleteObject, cancellationToken);
            }

            var rowUri = new Uri(
                RestUri("modpacks").AbsoluteUri +
                "?id=eq." + Uri.EscapeDataString(remoteId) +
                "&is_public=eq.false");
            using var deleteRow = new HttpRequestMessage(HttpMethod.Delete, rowUri);
            AddAuthenticatedHeaders(deleteRow, accessToken);
            await SendWithoutResponseAsync(deleteRow, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or SupabaseRequestException or TaskCanceledException)
        {
            StartupLog.Write("Не удалось удалить приватный черновик публикации; он не стал публичным.", ex);
        }
    }

    private async Task SavePendingNicknameAsync(
        string nickname,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeNickname(nickname);
        var bytes = Encoding.UTF8.GetBytes(normalized);
        var protectedBytes = ProtectedData.Protect(
            bytes,
            SessionEntropy,
            DataProtectionScope.CurrentUser);
        var temporary = _pendingNicknamePath + ".tmp";
        await File.WriteAllBytesAsync(temporary, protectedBytes, cancellationToken);
        File.Move(temporary, _pendingNicknamePath, true);
    }

    private string? LoadPendingNickname()
    {
        if (!File.Exists(_pendingNicknamePath))
            return null;

        try
        {
            var protectedBytes = File.ReadAllBytes(_pendingNicknamePath);
            var bytes = ProtectedData.Unprotect(
                protectedBytes,
                SessionEntropy,
                DataProtectionScope.CurrentUser);
            return NormalizeNickname(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or ArgumentException)
        {
            ClearPendingNickname();
            return null;
        }
    }

    private void ClearPendingNickname()
    {
        try
        {
            if (File.Exists(_pendingNicknamePath))
                File.Delete(_pendingNicknamePath);
        }
        catch (IOException) { }
    }

    private async Task<VectorIdSession> GetValidSessionAsync(CancellationToken cancellationToken)
    {
        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            _session ??= await LoadSessionAsync(cancellationToken);
            if (_session is null)
                throw new InvalidOperationException("Сначала войди через Vector ID.");

            if (_session.ExpiresAtUtc > DateTimeOffset.UtcNow.AddMinutes(2))
                return _session;

            using var refresh = new HttpRequestMessage(HttpMethod.Post, AuthUri("token?grant_type=refresh_token"))
            {
                Content = JsonContent.Create(new { refresh_token = _session.RefreshToken })
            };
            AddPublicHeaders(refresh);
            var response = await SendJsonAsync<AuthResponse>(refresh, cancellationToken);
            if (response is null ||
                string.IsNullOrWhiteSpace(response.AccessToken) ||
                string.IsNullOrWhiteSpace(response.RefreshToken))
            {
                ClearStoredSession();
                throw new InvalidOperationException("Сессия Vector ID завершилась. Войди снова.");
            }

            _session = CreateSession(response);
            await PersistSessionAsync(_session, cancellationToken);
            return _session;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task<VectorIdSession?> LoadSessionAsync(CancellationToken cancellationToken)
    {
        if (_session is not null)
            return _session;
        if (!File.Exists(_sessionPath))
            return null;

        try
        {
            var encrypted = await File.ReadAllBytesAsync(_sessionPath, cancellationToken);
            var clear = ProtectedData.Unprotect(
                encrypted,
                SessionEntropy,
                DataProtectionScope.CurrentUser);
            _session = JsonSerializer.Deserialize<VectorIdSession>(clear, JsonOptions);
            return _session;
        }
        catch (CryptographicException)
        {
            ClearStoredSession();
            return null;
        }
        catch (JsonException)
        {
            ClearStoredSession();
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private async Task SaveSessionAsync(
        VectorIdSession session,
        CancellationToken cancellationToken)
    {
        _session = session;
        await PersistSessionAsync(session, cancellationToken);
    }

    private async Task PersistSessionAsync(
        VectorIdSession session,
        CancellationToken cancellationToken)
    {
        var clear = JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions);
        var encrypted = ProtectedData.Protect(
            clear,
            SessionEntropy,
            DataProtectionScope.CurrentUser);
        var temporary = _sessionPath + ".tmp";
        await File.WriteAllBytesAsync(temporary, encrypted, cancellationToken);
        File.Move(temporary, _sessionPath, true);
    }

    private void ClearStoredSession()
    {
        _session = null;
        try
        {
            if (File.Exists(_sessionPath))
                File.Delete(_sessionPath);
        }
        catch (IOException) { }
    }

    private static VectorIdSession CreateSession(AuthResponse response)
    {
        var expiresAt = response.ExpiresAt is > 0
            ? DateTimeOffset.FromUnixTimeSeconds(response.ExpiresAt.Value)
            : DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, response.ExpiresIn));

        return new VectorIdSession(
            response.AccessToken,
            response.RefreshToken,
            expiresAt,
            response.User!.Id!.Value,
            response.User.Email ?? string.Empty);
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

    private async Task SendWithoutResponseAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw CreateRequestException(response.StatusCode, body);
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

    private void AddPublicHeaders(HttpRequestMessage request, string? accessToken = null)
    {
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublishableKey);
        if (!string.IsNullOrWhiteSpace(accessToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    private void AddAuthenticatedHeaders(HttpRequestMessage request, string accessToken)
    {
        request.Headers.TryAddWithoutValidation("apikey", _configuration.PublishableKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    private Uri AuthUri(string path) => new(
        _configuration.ProjectUrl.TrimEnd('/') + "/auth/v1/" + path);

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

    public void SaveConfiguration(string projectUrl, string publishableKey)
    {
        var normalizedUrl = (projectUrl ?? string.Empty).Trim().TrimEnd('/');
        var normalizedKey = (publishableKey ?? string.Empty).Trim();
        var configuration = new CommunityCatalogConfiguration(normalizedUrl, normalizedKey);
        if (!configuration.IsValid)
            throw new ArgumentException("Укажи HTTPS URL и публичный publishable key Supabase.");

        var temporaryPath = _configPath + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(configuration, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, _configPath, true);
            _configuration = configuration;
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private void EnsureConfigured()
    {
        _configuration = LoadConfiguration();
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                $"Онлайн-каталог ещё не настроен. Файл конфигурации: {_configPath}");
        }
    }

    private static void ValidateNickname(string nickname)
    {
        if (nickname.Length is < 3 or > 25 ||
            !Regex.IsMatch(nickname, "^[A-Za-z0-9_]{3,25}$", RegexOptions.CultureInvariant))
        {
            throw new ArgumentException(
                "Ник Vector ID должен содержать 3–25 латинских букв, цифр или подчёркиваний.");
        }
    }

    private static string NormalizeNickname(string? value)
    {
        var nickname = (value ?? string.Empty).Trim();
        if (!Regex.IsMatch(nickname, "^[A-Za-z0-9_]{3,25}$", RegexOptions.CultureInvariant))
            throw new ArgumentException("Укажи ник Vector ID: 3–25 символов, латинские буквы, цифры или подчёркивание.");
        return nickname;
    }

    public void Dispose()
    {
        _http.Dispose();
        _sessionLock.Dispose();
    }

    private sealed class AuthResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("refresh_token")]
        public string RefreshToken { get; set; } = string.Empty;

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }

        [JsonPropertyName("expires_at")]
        public long? ExpiresAt { get; set; }

        [JsonPropertyName("user")]
        public AuthUser? User { get; set; }
    }

    private sealed class AuthUser
    {
        [JsonPropertyName("id")]
        public Guid? Id { get; set; }

        [JsonPropertyName("email")]
        public string? Email { get; set; }
    }

    private sealed record VectorIdSession(
        string AccessToken,
        string RefreshToken,
        DateTimeOffset ExpiresAtUtc,
        Guid UserId,
        string Email);

    private sealed class VectorProfileResponse
    {
        [JsonPropertyName("id")]
        public Guid Id { get; set; }

        [JsonPropertyName("nickname")]
        public string Nickname { get; set; } = string.Empty;
    }

    private sealed class ModpackPublicationStatus
    {
        [JsonPropertyName("is_public")]
        public bool IsPublic { get; set; }
    }

    private sealed class PublishFunctionResponse
    {
        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("published_by_nickname_snapshot")]
        public string PublishedByNicknameSnapshot { get; set; } = string.Empty;
    }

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