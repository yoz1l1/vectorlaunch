using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

public sealed record GoogleDriveImportProgress(
    string Stage,
    string? CurrentFileName,
    long CurrentFileBytes,
    long? CurrentFileTotalBytes,
    long TotalDownloadedBytes,
    int CompletedFiles,
    bool IsFolder);

public sealed class LocalModpackService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HttpClient ModrinthHttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(3)
    };

    private static readonly ConcurrentDictionary<string, string> GoogleDriveCertificateErrors =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient GoogleDriveHttpClient = CreateGoogleDriveHttpClient();

    private static HttpClient CreateGoogleDriveHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        };

        // Keep normal certificate validation. This callback only records why a certificate
        // was rejected; it never accepts an invalid, expired or untrusted certificate.
        handler.ServerCertificateCustomValidationCallback = (request, certificate, chain, errors) =>
        {
            if (errors == SslPolicyErrors.None)
                return true;

            var reasons = new List<string>();
            if ((errors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0)
                reasons.Add("сервер не предоставил сертификат");
            if ((errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
                reasons.Add("имя сертификата не совпадает с доменом");
            if ((errors & SslPolicyErrors.RemoteCertificateChainErrors) != 0)
                reasons.Add("цепочка сертификата не прошла проверку");

            if (certificate is null)
                reasons.Add("сертификат отсутствует");

            if (chain is not null)
            {
                foreach (var status in chain.ChainStatus)
                {
                    var detail = status.StatusInformation.Trim();
                    reasons.Add(string.IsNullOrWhiteSpace(detail)
                        ? status.Status.ToString()
                        : $"{status.Status}: {detail}");
                }
            }

            var host = request?.RequestUri?.Host ?? "unknown";
            GoogleDriveCertificateErrors[host] = string.Join("; ", reasons);
            return false;
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
    }

    static LocalModpackService()
    {
        GoogleDriveHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        GoogleDriveHttpClient.DefaultRequestHeaders.Accept.ParseAdd(
            "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
    }

    private sealed record GoogleDriveEntry(string Id, string Name, bool IsFolder, string ResourceKey);
    private sealed record GoogleDriveDownloadResult(string FileName, long Bytes);

    private sealed class GoogleDriveDownloadState
    {
        public int EntryCount { get; set; }
        public int CompletedFiles { get; set; }
        public long TotalBytes { get; set; }
        public HashSet<string> VisitedFolders { get; } = new(StringComparer.Ordinal);
    }

    private readonly string _rootDirectory;
    private readonly string _workspaceRootDirectory;

    public LocalModpackService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _rootDirectory = Path.Combine(appData, "VectorLauncher", "modpacks");
        _workspaceRootDirectory = Path.Combine(appData, "VectorLauncher", "modpack-workspaces");
    }

    public async Task<IReadOnlyList<LocalModpack>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_rootDirectory))
            return [];

        // Every Vector pack stores its metadata one level below the library root.
        // Recursive traversal can enter user-added nested folders, junctions or large extracted archives.
        string[] packDirectories;
        try
        {
            packDirectories = Directory.GetDirectories(_rootDirectory, "*", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var packs = new List<LocalModpack>(packDirectories.Length);
        foreach (var packDirectory in packDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var metadataFile = Path.Combine(packDirectory, "modpack.json");
            if (!File.Exists(metadataFile))
                continue;

            try
            {
                await using var stream = new FileStream(
                    metadataFile,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 4096,
                    useAsync: true);

                var pack = await JsonSerializer.DeserializeAsync<LocalModpack>(
                    stream, JsonOptions, cancellationToken);
                if (pack is null)
                    continue;

                var archivePath = GetValidatedArchivePath(packDirectory, pack.ArchivePath);
                if (archivePath is null || !File.Exists(archivePath))
                    continue;

                pack.ArchivePath = archivePath;
                pack.Name = string.IsNullOrWhiteSpace(pack.Name)
                    ? Path.GetFileName(packDirectory)
                    : pack.Name.Trim();
                pack.Description ??= string.Empty;
                if (string.IsNullOrWhiteSpace(pack.CreatedByNicknameSnapshot))
                    pack.CreatedByNicknameSnapshot = "Не указан";
                if (pack.UpdatedAtUtc == default)
                    pack.UpdatedAtUtc = pack.CreatedAtUtc;

                packs.Add(pack);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (JsonException)
            {
                // A damaged metadata file must not prevent the rest of the library from loading.
            }
            catch (IOException)
            {
                // Skip a pack while its metadata or archive is being replaced.
            }
            catch (UnauthorizedAccessException)
            {
                // One inaccessible pack directory must not break the full collection.
            }
            catch (ArgumentException)
            {
                // Ignore invalid or empty paths stored in old metadata.
            }
            catch (NotSupportedException)
            {
                // Ignore unsupported path syntax in stale metadata.
            }
        }

        return packs.OrderByDescending(pack => pack.CreatedAtUtc).ToArray();
    }

    private static string? GetValidatedArchivePath(string packDirectory, string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
            return null;

        try
        {
            var directory = Path.GetFullPath(packDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(archivePath);
            return candidate.StartsWith(directory, StringComparison.OrdinalIgnoreCase)
                ? candidate
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }


    public async Task<LocalModpack> CreateWorkspaceAsync(
        string? name,
        string? description,
        string? creatorNicknameSnapshot,
        CancellationToken cancellationToken = default)
    {
        var packName = NormalizeName(name, name);
        var packDescription = NormalizeDescription(description);
        var creator = NormalizeNickname(creatorNicknameSnapshot);
        var id = Guid.NewGuid().ToString("N");
        var workspaceDirectory = Path.Combine(_workspaceRootDirectory, id);
        var packDirectory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(workspaceDirectory);
        foreach (var folder in new[]
                 {
                     "mods", "shaderpacks", "resourcepacks", "config",
                     "defaultconfigs", "scripts", "kubejs", "datapacks"
                 })
        {
            Directory.CreateDirectory(Path.Combine(workspaceDirectory, folder));
        }
        Directory.CreateDirectory(packDirectory);

        var archive = Path.Combine(packDirectory, "pack.zip");
        try
        {
            await Task.Run(
                () => ZipFile.CreateFromDirectory(workspaceDirectory, archive, CompressionLevel.Optimal, false),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var now = DateTimeOffset.UtcNow;
            var pack = new LocalModpack
            {
                Id = id,
                Name = packName,
                Description = packDescription,
                CreatedByNicknameSnapshot = creator,
                ArchivePath = archive,
                WorkspacePath = workspaceDirectory,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                SizeBytes = new FileInfo(archive).Length,
            };

            await SaveNewMetadataAsync(pack, packDirectory, cancellationToken);
            return pack;
        }
        catch
        {
            if (Directory.Exists(packDirectory))
                Directory.Delete(packDirectory, true);
            if (Directory.Exists(workspaceDirectory))
                Directory.Delete(workspaceDirectory, true);
            throw;
        }
    }

    public string? GetWorkspaceDirectory(LocalModpack pack)
    {
        if (string.IsNullOrWhiteSpace(pack.WorkspacePath))
            return null;

        var workspace = Path.GetFullPath(pack.WorkspacePath);
        var root = Path.GetFullPath(_workspaceRootDirectory).TrimEnd(Path.DirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        if (!workspace.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return null;

        return Directory.Exists(workspace) ? workspace : null;
    }

    public string GetWorkspaceFingerprint(LocalModpack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var workspace = GetWorkspaceDirectory(pack);
        if (workspace is null)
            return string.Empty;

        var records = new List<string>();
        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(workspace);

        while (pendingDirectories.Count > 0)
        {
            var currentDirectory = pendingDirectories.Pop();

            foreach (var filePath in Directory.EnumerateFiles(currentDirectory))
            {
                var info = new FileInfo(filePath);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                var relativePath = Path.GetRelativePath(workspace, filePath)
                    .Replace(Path.DirectorySeparatorChar, '/');
                using var fileStream = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 1024 * 1024,
                    useAsync: false);
                var contentHash = Convert.ToHexString(SHA256.HashData(fileStream));
                records.Add($"{relativePath}\0{contentHash}");
                if (records.Count > 10000)
                    throw new InvalidDataException("В рабочей папке сборки слишком много файлов.");
            }

            foreach (var directoryPath in Directory.EnumerateDirectories(currentDirectory))
            {
                var info = new DirectoryInfo(directoryPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
                    pendingDirectories.Push(directoryPath);
            }
        }

        records.Sort(StringComparer.OrdinalIgnoreCase);
        var payload = Encoding.UTF8.GetBytes(string.Join("\n", records));
        return Convert.ToHexString(SHA256.HashData(payload));
    }

    public int GetInstalledModJarCount(string gameDirectory)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
            throw new ArgumentException("Не указана папка игрового профиля.", nameof(gameDirectory));

        var modsDirectory = Path.Combine(Path.GetFullPath(gameDirectory), "mods");
        if (!Directory.Exists(modsDirectory))
            return 0;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MaxRecursionDepth = 32
        };
        return Directory.EnumerateFiles(modsDirectory, "*.jar", options)
            .Take(10001)
            .Count();
    }

    public async Task<int> GetArchiveModJarCountAsync(
        LocalModpack pack,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var archivePath = Path.GetFullPath(pack.ArchivePath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Архив выбранной сборки не найден.", archivePath);

        var modPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > 10000)
            throw new InvalidDataException("В архиве слишком много файлов для безопасной установки.");

        var managedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mods", "shaderpacks", "resourcepacks", "config", "defaultconfigs",
            "scripts", "kubejs", "datapacks"
        };

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0 ||
                !entry.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = entry.FullName.Replace('\\', '/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 ||
                parts.Any(part => part is "." or ".." || part.Contains(':') || part.Contains('\0')))
            {
                continue;
            }

            var folderIndex = Array.FindIndex(parts, part =>
                managedFolders.Contains(part) ||
                string.Equals(part, "overrides", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(part, "client-overrides", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(part, ".minecraft", StringComparison.OrdinalIgnoreCase));

            if (folderIndex >= 0)
            {
                var normalizedParts = parts.Skip(folderIndex).ToList();
                while (normalizedParts.Count > 0 &&
                       (string.Equals(normalizedParts[0], "overrides", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(normalizedParts[0], "client-overrides", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(normalizedParts[0], ".minecraft", StringComparison.OrdinalIgnoreCase)))
                {
                    normalizedParts.RemoveAt(0);
                }

                if (normalizedParts.Count > 1 &&
                    string.Equals(normalizedParts[0], "mods", StringComparison.OrdinalIgnoreCase))
                {
                    modPaths.Add(string.Join("/", normalizedParts));
                }
            }
            else
            {
                // A plain JAR at the archive root is installed into the mods directory.
                modPaths.Add("mods/" + parts[^1]);
            }
        }

        var indexEntry = archive.Entries.FirstOrDefault(entry =>
            string.Equals(Path.GetFileName(entry.FullName), "modrinth.index.json",
                StringComparison.OrdinalIgnoreCase));
        if (indexEntry is not null)
        {
            await using var indexStream = indexEntry.Open();
            using var document = await JsonDocument.ParseAsync(
                indexStream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.TryGetProperty("files", out var filesElement) &&
                filesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var fileElement in filesElement.EnumerateArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relativePath = fileElement.TryGetProperty("path", out var pathElement) &&
                                       pathElement.ValueKind == JsonValueKind.String
                        ? pathElement.GetString()
                        : null;
                    if (string.IsNullOrWhiteSpace(relativePath))
                        continue;

                    var normalized = relativePath.Replace('\\', '/');
                    var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 ||
                        !string.Equals(parts[0], "mods", StringComparison.OrdinalIgnoreCase) ||
                        !parts[^1].EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                        parts.Any(part => part is "." or ".." || part.Contains(':') || part.Contains('\0')))
                    {
                        continue;
                    }

                    if (fileElement.TryGetProperty("env", out var environment) &&
                        environment.ValueKind == JsonValueKind.Object &&
                        environment.TryGetProperty("client", out var clientEnvironment) &&
                        clientEnvironment.ValueKind == JsonValueKind.String &&
                        string.Equals(clientEnvironment.GetString(), "unsupported", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    modPaths.Add(string.Join("/", parts));
                }
            }
        }

        return modPaths.Count;
    }

    public async Task<string> GetArchiveFingerprintAsync(
        LocalModpack pack,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var archivePath = Path.GetFullPath(pack.ArchivePath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Архив сборки не найден.", archivePath);

        await using var stream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 1024,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    public string GetModList(LocalModpack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var workspace = GetWorkspaceDirectory(pack);

        if (workspace is not null)
        {
            var modsDirectory = Directory.Exists(Path.Combine(workspace, "mods"))
                ? Path.Combine(workspace, "mods")
                : workspace; // Legacy workspaces stored their mods directly in this folder.
            foreach (var file in Directory.EnumerateFiles(modsDirectory, "*.jar", SearchOption.TopDirectoryOnly).Take(200))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (!string.IsNullOrWhiteSpace(name))
                    names.Add(name);
            }
        }

        // Imported packs may not have a writable workspace; inspect the local ZIP index instead.
        if (names.Count == 0 && File.Exists(pack.ArchivePath))
        {
            try
            {
                using var archive = ZipFile.OpenRead(pack.ArchivePath);
                foreach (var entry in archive.Entries
                             .Where(item => item.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                             .Take(200))
                {
                    var name = Path.GetFileNameWithoutExtension(entry.Name);
                    if (!string.IsNullOrWhiteSpace(name))
                        names.Add(name);
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
        }

        var selectedNames = new List<string>();
        var remainingCharacters = 6000;
        foreach (var name in names.Take(100))
        {
            var required = name.Length + (selectedNames.Count == 0 ? 0 : Environment.NewLine.Length);
            if (required > remainingCharacters)
                break;

            selectedNames.Add(name);
            remainingCharacters -= required;
        }

        return string.Join(Environment.NewLine, selectedNames);
    }

    public async Task RebuildArchiveAsync(LocalModpack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var workspace = GetWorkspaceDirectory(pack)
            ?? throw new DirectoryNotFoundException("Рабочая папка этой сборки не найдена.");

        var archive = Path.GetFullPath(pack.ArchivePath);
        var root = Path.GetFullPath(_rootDirectory).TrimEnd(Path.DirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        if (!archive.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Архив не принадлежит локальной библиотеке Vector.");

        var temporaryArchive = archive + ".tmp";
        try
        {
            await SaveEmbeddedPackMetadataAsync(pack, workspace, cancellationToken);
            var workspaceFingerprint = GetWorkspaceFingerprint(pack);
            await Task.Run(
                () => ZipFile.CreateFromDirectory(workspace, temporaryArchive, CompressionLevel.Optimal, false),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            File.Move(temporaryArchive, archive, true);
            pack.SizeBytes = new FileInfo(archive).Length;
            pack.WorkspaceFingerprint = workspaceFingerprint;
            await UpdateMetadataAsync(pack, cancellationToken);
        }
        finally
        {
            if (File.Exists(temporaryArchive))
                File.Delete(temporaryArchive);
        }
    }

    public async Task<LocalModpack> CreateFromFolderAsync(
        string sourceDirectory,
        string? name = null,
        string? description = null,
        string? creatorNicknameSnapshot = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
            throw new DirectoryNotFoundException("Выбранная папка не найдена.");

        var source = Path.GetFullPath(sourceDirectory);
        var root = Path.GetFullPath(_rootDirectory);
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (source.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Нельзя создавать архив из папки, где Vector хранит архивы сборок.");
        }

        var fallbackName = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        var packName = NormalizeName(name, fallbackName);
        var packDescription = NormalizeDescription(description);
        var creator = NormalizeNickname(creatorNicknameSnapshot);

        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(directory);
        var archive = Path.Combine(directory, "pack.zip");

        try
        {
            await Task.Run(
                () => ZipFile.CreateFromDirectory(source, archive, CompressionLevel.Optimal, false),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var now = DateTimeOffset.UtcNow;
            var pack = new LocalModpack
            {
                Id = id,
                Name = packName,
                Description = packDescription,
                CreatedByNicknameSnapshot = creator,
                ArchivePath = archive,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                SizeBytes = new FileInfo(archive).Length,
            };

            await SaveNewMetadataAsync(pack, directory, cancellationToken);
            return pack;
        }
        catch
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
            throw;
        }
    }

    public async Task<int> ApplyArchiveToGameDirectoryAsync(
        LocalModpack pack,
        string gameDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (string.IsNullOrWhiteSpace(gameDirectory))
            throw new ArgumentException("Не указана папка игрового профиля.", nameof(gameDirectory));

        var archivePath = Path.GetFullPath(pack.ArchivePath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Архив выбранной сборки не найден.", archivePath);

        var gameRoot = Path.GetFullPath(gameDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(gameRoot);

        const int maximumEntries = 10000;
        const long maximumSingleFileBytes = 512L * 1024L * 1024L;
        const long maximumTotalBytes = 2L * 1024L * 1024L * 1024L;
        var allowedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mods", "shaderpacks", "resourcepacks", "config", "defaultconfigs",
            "scripts", "kubejs", "datapacks"
        };
        var rootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "servers.dat" };

        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > maximumEntries)
            throw new InvalidDataException("В архиве слишком много файлов для безопасной установки.");

        var files = new List<(ZipArchiveEntry Entry, string[] Parts)>();
        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0)
                continue;

            if (entry.Length > maximumSingleFileBytes)
                throw new InvalidDataException($"Файл «{entry.Name}» слишком большой.");

            totalBytes = checked(totalBytes + entry.Length);
            if (totalBytes > maximumTotalBytes)
                throw new InvalidDataException("Распакованный размер сборки превышает 2 ГБ.");

            var rawPath = entry.FullName.Replace('\\', '/');
            if (rawPath.StartsWith('/') || rawPath.Contains(':'))
                throw new InvalidDataException("В архиве обнаружен недопустимый путь.");

            var parts = rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 ||
                parts.Any(part => part is "." or ".." || part.Contains('\0')))
                throw new InvalidDataException("В архиве обнаружен небезопасный путь.");

            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("Символические ссылки в сборках не поддерживаются.");

            files.Add((entry, parts));
        }

        // Replace the complete managed content on every sync. Never merge an older mods folder.
        foreach (var folder in allowedFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var managedDirectory = Path.GetFullPath(Path.Combine(gameRoot, folder));
            if (!managedDirectory.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Путь папки сборки выходит за пределы игрового профиля.");

            if (Directory.Exists(managedDirectory))
            {
                if ((File.GetAttributes(managedDirectory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException($"Папка «{folder}» является ссылкой и не может быть заменена сборкой.");

                Directory.Delete(managedDirectory, recursive: true);
            }

            Directory.CreateDirectory(managedDirectory);
        }

        var extractedFiles = 0;
        var extractedModFiles = 0;
        foreach (var item in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parts = item.Parts.ToList();

            // Build ZIPs are often nested under an arbitrary folder, and many export formats
            // also use "overrides" or ".minecraft". Locate the first actual game folder anywhere
            // in the path instead of assuming it must be the first path segment.
            var folderIndex = parts.FindIndex(part =>
                allowedFolders.Contains(part) ||
                string.Equals(part, "overrides", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(part, "client-overrides", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(part, ".minecraft", StringComparison.OrdinalIgnoreCase));

            string relativePath;
            if (folderIndex >= 0)
            {
                parts = parts.Skip(folderIndex).ToList();
                while (parts.Count > 0 &&
                       (string.Equals(parts[0], "overrides", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parts[0], "client-overrides", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parts[0], ".minecraft", StringComparison.OrdinalIgnoreCase)))
                {
                    parts.RemoveAt(0);
                }

                if (parts.Count == 0 || !allowedFolders.Contains(parts[0]))
                    continue;

                relativePath = Path.Combine(parts.ToArray());
            }
            else if (item.Parts[^1].EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                // A few hand-made packs put mod JARs directly at the archive root or inside
                // a folder named after the pack. They still belong in the Minecraft mods folder.
                relativePath = Path.Combine("mods", item.Parts[^1]);
            }
            else if (item.Parts.Length == 1 &&
                     (rootFiles.Contains(item.Parts[0]) ||
                      item.Parts[0].StartsWith("options", StringComparison.OrdinalIgnoreCase) &&
                      item.Parts[0].EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            {
                relativePath = item.Parts[0];
            }
            else
            {
                continue; // Ignore launcher manifests, readme files, and unrelated archive payloads.
            }

            var destination = Path.GetFullPath(Path.Combine(gameRoot, relativePath));
            if (!destination.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Путь файла выходит за пределы игрового профиля.");

            var destinationDirectory = Path.GetDirectoryName(destination)
                ?? throw new InvalidDataException("Не удалось определить папку файла сборки.");
            Directory.CreateDirectory(destinationDirectory);

            await using var source = item.Entry.Open();
            await using var target = new FileStream(
                destination, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 81920, useAsync: true);
            await source.CopyToAsync(target, 81920, cancellationToken);
            extractedFiles++;
            if (relativePath.StartsWith("mods" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                relativePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                extractedModFiles++;
            }
        }

        // Modrinth .mrpack files contain an index and overrides, while the actual mod JARs
        // live on Modrinth's CDN. Download the client-side files declared by that index.
        var modrinthIndex = files
            .Select(item => item.Entry)
            .FirstOrDefault(entry =>
                string.Equals(Path.GetFileName(entry.FullName), "modrinth.index.json", StringComparison.OrdinalIgnoreCase));
        if (modrinthIndex is not null)
        {
            var downloaded = await DownloadModrinthFilesAsync(
                modrinthIndex,
                gameRoot,
                allowedFolders,
                maximumSingleFileBytes,
                maximumTotalBytes - totalBytes,
                cancellationToken);
            extractedFiles += downloaded.Files;
            extractedModFiles += downloaded.Mods;
        }

        var archiveContainsMods = files.Any(item =>
            item.Parts.Any(part => string.Equals(part, "mods", StringComparison.OrdinalIgnoreCase)) ||
            item.Parts[^1].EndsWith(".jar", StringComparison.OrdinalIgnoreCase));
        if (archiveContainsMods && extractedModFiles == 0)
        {
            throw new InvalidDataException(
                "В архиве найдены моды, но не удалось установить ни одного .jar в папку mods. Проверь структуру ZIP и повтори запуск.");
        }

        return extractedFiles;
    }

    private static async Task<(int Files, int Mods)> DownloadModrinthFilesAsync(
        ZipArchiveEntry indexEntry,
        string gameRoot,
        HashSet<string> allowedFolders,
        long maximumSingleFileBytes,
        long maximumRemainingBytes,
        CancellationToken cancellationToken)
    {
        using var indexStream = indexEntry.Open();
        using var document = await JsonDocument.ParseAsync(indexStream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (!root.TryGetProperty("files", out var filesElement) ||
            filesElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("В Modrinth-сборке отсутствует список файлов.");
        }

        long downloadedBytes = 0;
        var downloadedFiles = 0;
        var downloadedMods = 0;
        foreach (var fileElement in filesElement.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = fileElement.TryGetProperty("path", out var pathElement) &&
                               pathElement.ValueKind == JsonValueKind.String
                ? pathElement.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(relativePath))
                continue;

            var normalizedPath = relativePath.Replace('\\', '/');
            var pathParts = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (normalizedPath.StartsWith('/') ||
                pathParts.Length < 2 ||
                pathParts.Any(part => part is "." or ".." || part.Contains(':') || part.Contains('\0')) ||
                !allowedFolders.Contains(pathParts[0]))
            {
                throw new InvalidDataException($"Недопустимый путь файла Modrinth: {relativePath}");
            }

            if (fileElement.TryGetProperty("env", out var environment) &&
                environment.ValueKind == JsonValueKind.Object &&
                environment.TryGetProperty("client", out var clientEnvironment) &&
                clientEnvironment.ValueKind == JsonValueKind.String &&
                string.Equals(clientEnvironment.GetString(), "unsupported", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!fileElement.TryGetProperty("downloads", out var downloads) ||
                downloads.ValueKind != JsonValueKind.Array ||
                downloads.GetArrayLength() == 0)
            {
                throw new InvalidDataException($"Для файла Modrinth «{relativePath}» не указана ссылка загрузки.");
            }

            var downloadUrl = downloads[0].GetString();
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(uri.Host, "cdn.modrinth.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Недопустимый адрес загрузки Modrinth для «{relativePath}».");
            }

            if (!fileElement.TryGetProperty("hashes", out var hashes) ||
                hashes.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"Для файла Modrinth «{relativePath}» отсутствует контрольная сумма.");
            }

            var expectedSha1 = hashes.TryGetProperty("sha1", out var sha1Element)
                ? sha1Element.GetString()
                : null;
            var expectedSha512 = hashes.TryGetProperty("sha512", out var sha512Element)
                ? sha512Element.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(expectedSha1) && string.IsNullOrWhiteSpace(expectedSha512))
                throw new InvalidDataException($"Для файла Modrinth «{relativePath}» нет SHA-1/SHA-512.");

            var destination = Path.GetFullPath(Path.Combine(gameRoot, Path.Combine(pathParts)));
            if (!destination.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Путь файла Modrinth выходит за пределы игрового профиля.");

            var directory = Path.GetDirectoryName(destination)
                ?? throw new InvalidDataException("Не удалось определить папку файла Modrinth.");
            Directory.CreateDirectory(directory);
            var temporaryPath = destination + ".vector-download";
            try
            {
                using var response = await ModrinthHttpClient.GetAsync(
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength is long announcedLength)
                {
                    if (announcedLength > maximumSingleFileBytes ||
                        downloadedBytes + announcedLength > maximumRemainingBytes)
                    {
                        throw new InvalidDataException("Загрузка файлов Modrinth превышает допустимый размер сборки.");
                    }
                }

                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var output = new FileStream(
                    temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    bufferSize: 81920, useAsync: true);
                using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
                using var sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
                var buffer = new byte[81920];
                long currentFileBytes = 0;
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                        break;

                    currentFileBytes += read;
                    downloadedBytes += read;
                    if (currentFileBytes > maximumSingleFileBytes ||
                        downloadedBytes > maximumRemainingBytes)
                    {
                        throw new InvalidDataException("Загрузка файлов Modrinth превышает допустимый размер сборки.");
                    }

                    sha1.AppendData(buffer, 0, read);
                    sha512.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await output.FlushAsync(cancellationToken);
                var actualSha1 = Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
                var actualSha512 = Convert.ToHexString(sha512.GetHashAndReset()).ToLowerInvariant();
                if ((!string.IsNullOrWhiteSpace(expectedSha1) &&
                     !string.Equals(actualSha1, expectedSha1, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(expectedSha512) &&
                     !string.Equals(actualSha512, expectedSha512, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidDataException($"Контрольная сумма файла Modrinth «{relativePath}» не совпала.");
                }
            }
            catch
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
                throw;
            }

            File.Move(temporaryPath, destination, true);
            downloadedFiles++;
            if (string.Equals(pathParts[0], "mods", StringComparison.OrdinalIgnoreCase) &&
                destination.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                downloadedMods++;
            }
        }

        return (downloadedFiles, downloadedMods);
    }

    private static async Task SaveEmbeddedPackMetadataAsync(
        LocalModpack pack,
        string workspaceDirectory,
        CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(workspaceDirectory, "vectorlaunch.modpack.json");
        var metadata = new
        {
            format = "vectorlaunch-modpack",
            formatVersion = 1,
            name = pack.Name,
            minecraftVersion = pack.MinecraftVersion,
            loader = pack.Loader
        };

        var manifestJson = JsonSerializer.Serialize(metadata, JsonOptions);
        if (File.Exists(manifestPath))
        {
            var existing = await File.ReadAllTextAsync(manifestPath, cancellationToken);
            if (string.Equals(existing, manifestJson, StringComparison.Ordinal))
                return;
        }

        await File.WriteAllTextAsync(
            manifestPath,
            manifestJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken);
    }

    private static (string MinecraftVersion, string Loader)? TryReadArchiveMetadata(string archivePath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var manifest = archive.GetEntry("vectorlaunch.modpack.json")
                ?? archive.GetEntry("manifest.json")
                ?? archive.GetEntry("modrinth.index.json")
                ?? archive.GetEntry("mmc-pack.json");

            var minecraftVersion = string.Empty;
            var loader = string.Empty;
            if (manifest is not null)
            {
                using var stream = manifest.Open();
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;

                static string ReadString(JsonElement element, string propertyName)
                {
                    return element.ValueKind == JsonValueKind.Object &&
                           element.TryGetProperty(propertyName, out var value) &&
                           value.ValueKind == JsonValueKind.String
                        ? value.GetString() ?? string.Empty
                        : string.Empty;
                }

                static string NormalizeLoader(string identifier)
                {
                    var value = identifier.Trim().ToLowerInvariant();
                    if (value.StartsWith("fabric", StringComparison.Ordinal) ||
                        value.StartsWith("net.fabricmc", StringComparison.Ordinal))
                        return "Fabric";
                    if (value.StartsWith("forge", StringComparison.Ordinal) ||
                        value.StartsWith("net.minecraftforge", StringComparison.Ordinal))
                        return "Forge";
                    if (value.StartsWith("neoforge", StringComparison.Ordinal) ||
                        value.StartsWith("net.neoforged", StringComparison.Ordinal))
                        return "NeoForge";
                    if (value.StartsWith("quilt", StringComparison.Ordinal) ||
                        value.StartsWith("org.quiltmc", StringComparison.Ordinal))
                        return "Quilt";
                    if (value.StartsWith("vanilla", StringComparison.Ordinal))
                        return "Vanilla";
                    return string.Empty;
                }

                minecraftVersion = ReadString(root, "minecraftVersion");
                loader = NormalizeLoader(ReadString(root, "loader"));

                if (root.TryGetProperty("minecraft", out var minecraft))
                {
                    if (minecraft.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrWhiteSpace(minecraftVersion))
                            minecraftVersion = ReadString(minecraft, "version");

                        if (minecraft.TryGetProperty("modLoaders", out var modLoaders) &&
                            modLoaders.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in modLoaders.EnumerateArray())
                            {
                                var id = ReadString(item, "id");
                                var resolved = NormalizeLoader(id);
                                if (!string.IsNullOrWhiteSpace(resolved))
                                {
                                    loader = resolved;
                                    break;
                                }
                            }
                        }
                    }
                    else if (minecraft.ValueKind == JsonValueKind.String &&
                             string.IsNullOrWhiteSpace(minecraftVersion))
                    {
                        minecraftVersion = minecraft.GetString() ?? string.Empty;
                    }
                }

                if (root.TryGetProperty("dependencies", out var dependencies) &&
                    dependencies.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrWhiteSpace(minecraftVersion))
                        minecraftVersion = ReadString(dependencies, "minecraft");

                    foreach (var pair in new[]
                             {
                                 ("fabric-loader", "Fabric"),
                                 ("forge", "Forge"),
                                 ("neoforge", "NeoForge"),
                                 ("quilt-loader", "Quilt")
                             })
                    {
                        if (dependencies.TryGetProperty(pair.Item1, out var dependency) &&
                            dependency.ValueKind == JsonValueKind.String)
                        {
                            loader = pair.Item2;
                            break;
                        }
                    }
                }

                if (root.TryGetProperty("components", out var components) &&
                    components.ValueKind == JsonValueKind.Array)
                {
                    foreach (var component in components.EnumerateArray())
                    {
                        var uid = ReadString(component, "uid");
                        var version = ReadString(component, "version");
                        if (uid.Contains("minecraft", StringComparison.OrdinalIgnoreCase) &&
                            string.IsNullOrWhiteSpace(minecraftVersion))
                        {
                            minecraftVersion = version;
                        }

                        var resolved = NormalizeLoader(uid);
                        if (!string.IsNullOrWhiteSpace(resolved))
                            loader = resolved;
                    }
                }
            }

            // Shared Drive folders often contain only mods/config folders and no manifest.
            // Read a bounded number of small mod JARs to infer the required loader from their metadata.
            if (string.IsNullOrWhiteSpace(loader))
                loader = TryInferModLoaderFromJars(archive) ?? string.Empty;

            if (string.IsNullOrWhiteSpace(loader))
                return null;

            // The folder upload format has no reliable Minecraft-version marker. Keep the existing
            // launcher's default in that case, but do not guess the mod loader when JAR metadata exists.
            if (string.IsNullOrWhiteSpace(minecraftVersion))
                minecraftVersion = "1.20.1";

            return (minecraftVersion.Trim(), loader);
        }
        catch (Exception ex) when (
            ex is JsonException or InvalidDataException or IOException or
            UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string? TryInferModLoaderFromJars(ZipArchive archive)
    {
        const int maximumJarsToInspect = 40;
        const long maximumJarBytes = 24L * 1024L * 1024L;
        const long maximumTotalBytes = 96L * 1024L * 1024L;

        var inspected = 0;
        long totalBytes = 0;
        var hasFabric = false;
        var hasForge = false;
        var hasNeoForge = false;
        var hasQuilt = false;

        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Length <= 0 || entry.Length > maximumJarBytes ||
                totalBytes + entry.Length > maximumTotalBytes ||
                inspected >= maximumJarsToInspect)
            {
                continue;
            }

            inspected++;
            totalBytes += entry.Length;
            try
            {
                using var source = entry.Open();
                using var memory = new MemoryStream((int)entry.Length);
                source.CopyTo(memory);
                memory.Position = 0;

                using var jar = new ZipArchive(memory, ZipArchiveMode.Read);
                foreach (var jarEntry in jar.Entries)
                {
                    var name = jarEntry.FullName.Replace('\\', '/');
                    hasFabric |= string.Equals(name, "fabric.mod.json", StringComparison.OrdinalIgnoreCase);
                    hasQuilt |= string.Equals(name, "quilt.mod.json", StringComparison.OrdinalIgnoreCase);
                    hasForge |= string.Equals(name, "META-INF/mods.toml", StringComparison.OrdinalIgnoreCase);
                    hasNeoForge |= string.Equals(name, "META-INF/neoforge.mods.toml", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) when (
                ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // A non-mod JAR or a broken nested archive does not prevent inspecting other files.
            }

            if (hasNeoForge || hasQuilt || hasFabric || hasForge)
                break;
        }

        if (hasNeoForge)
            return "NeoForge";
        if (hasQuilt)
            return "Quilt";
        if (hasFabric)
            return "Fabric";
        if (hasForge)
            return "Forge";
        return null;
    }

    public async Task<LocalModpack> ImportFromGoogleDriveAsync(
        string shareUrl,
        string? name = null,
        string? description = null,
        string? creatorNicknameSnapshot = null,
        CancellationToken cancellationToken = default,
        IProgress<GoogleDriveImportProgress>? progress = null)
    {
        if (!TryParseGoogleDriveShareUrl(shareUrl, out var itemId, out var isFolder, out var resourceKey))
            throw new ArgumentException(
                "Вставь ссылку Google Drive на файл ZIP/MRPACK или на общедоступную папку.",
                nameof(shareUrl));

        GoogleDriveCertificateErrors.Clear();

        var temporaryRoot = Path.Combine(
            Path.GetTempPath(), "VectorLauncher", "GoogleDriveImport", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryRoot);

        try
        {
            if (isFolder)
            {
                var downloadDirectory = Path.Combine(temporaryRoot, "folder");
                Directory.CreateDirectory(downloadDirectory);
                var state = new GoogleDriveDownloadState();
                var folderName = await DownloadGoogleDriveFolderAsync(
                    itemId,
                    resourceKey,
                    downloadDirectory,
                    depth: 0,
                    state: state,
                    cancellationToken: cancellationToken,
                    progress: progress);

                if (state.CompletedFiles == 0)
                    throw new InvalidDataException(
                        "Папка Google Drive пуста или не содержит файлов, доступных по ссылке.");

                progress?.Report(new GoogleDriveImportProgress(
                    "Упаковываю папку в сборку", null, 0, null,
                    state.TotalBytes, state.CompletedFiles, IsFolder: true));
                var importedPack = await CreateFromFolderAsync(
                    downloadDirectory,
                    name ?? folderName,
                    description,
                    creatorNicknameSnapshot,
                    cancellationToken);

                var metadata = TryReadArchiveMetadata(importedPack.ArchivePath);
                if (metadata is not null)
                {
                    importedPack.MinecraftVersion = metadata.Value.MinecraftVersion;
                    importedPack.Loader = metadata.Value.Loader;
                    await UpdateMetadataAsync(importedPack, cancellationToken);
                }

                return importedPack;
            }

            var archivePath = Path.Combine(temporaryRoot, "google-drive-pack.zip");
            var remoteFile = await DownloadGoogleDriveFileAsync(
                itemId,
                resourceKey,
                archivePath,
                maximumBytes: 2L * 1024L * 1024L * 1024L,
                cancellationToken: cancellationToken,
                progress: progress,
                state: null,
                displayName: "ZIP/MRPACK");
            var remoteFileName = remoteFile.FileName;

            var extension = Path.GetExtension(remoteFileName);
            if (string.IsNullOrWhiteSpace(extension))
            {
                remoteFileName += ".zip";
                extension = ".zip";
            }

            if (!string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".mrpack", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Файл Google Drive «{remoteFileName}» не похож на ZIP/MRPACK. Загрузи архив сборки.");
            }

            progress?.Report(new GoogleDriveImportProgress(
                "Добавляю архив в коллекцию", remoteFileName,
                remoteFile.Bytes, remoteFile.Bytes, remoteFile.Bytes, 1, IsFolder: false));
            return await ImportArchiveAsync(
                archivePath,
                name ?? Path.GetFileNameWithoutExtension(remoteFileName),
                description,
                creatorNicknameSnapshot,
                cancellationToken);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporaryRoot))
                    Directory.Delete(temporaryRoot, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool TryParseGoogleDriveShareUrl(
        string? value,
        out string id,
        out bool isFolder,
        out string resourceKey)
    {
        id = string.Empty;
        resourceKey = string.Empty;
        isFolder = false;

        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.Host, "drive.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var folderMatch = Regex.Match(
            uri.AbsolutePath,
            @"/folders/([A-Za-z0-9_-]+)",
            RegexOptions.IgnoreCase);
        if (folderMatch.Success)
        {
            id = folderMatch.Groups[1].Value;
            isFolder = true;
        }
        else
        {
            var fileMatch = Regex.Match(
                uri.AbsolutePath,
                @"/(?:file/d|uc/|document/d|spreadsheets/d|presentation/d)/?([A-Za-z0-9_-]+)",
                RegexOptions.IgnoreCase);
            if (fileMatch.Success)
                id = fileMatch.Groups[1].Value;
            else
                id = GetGoogleDriveQueryParameter(uri, "id") ?? string.Empty;
        }

        resourceKey = GetGoogleDriveQueryParameter(uri, "resourcekey") ?? string.Empty;
        return Regex.IsMatch(id, @"^[A-Za-z0-9_-]{10,}$");
    }

    private static string? GetGoogleDriveQueryParameter(Uri uri, string parameterName)
    {
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length > 0 &&
                string.Equals(Uri.UnescapeDataString(pair[0].Replace('+', ' ')), parameterName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return pair.Length == 2
                    ? Uri.UnescapeDataString(pair[1].Replace('+', ' '))
                    : string.Empty;
            }
        }

        return null;
    }

    private static async Task<string> DownloadGoogleDriveFolderAsync(
        string folderId,
        string resourceKey,
        string destinationDirectory,
        int depth,
        GoogleDriveDownloadState state,
        CancellationToken cancellationToken,
        IProgress<GoogleDriveImportProgress>? progress)
    {
        const int maximumDepth = 12;
        const int maximumEntries = 10000;
        const long maximumSingleFileBytes = 512L * 1024L * 1024L;
        const long maximumTotalBytes = 2L * 1024L * 1024L * 1024L;

        cancellationToken.ThrowIfCancellationRequested();
        if (depth > maximumDepth)
            throw new InvalidDataException("Вложенность папок Google Drive слишком большая.");
        if (!state.VisitedFolders.Add(folderId))
            return "Папка";

        progress?.Report(new GoogleDriveImportProgress(
            "Читаю содержимое папки", null, 0, null,
            state.TotalBytes, state.CompletedFiles, IsFolder: true));
        var folder = await ListGoogleDriveFolderAsync(folderId, resourceKey, cancellationToken);
        Directory.CreateDirectory(destinationDirectory);

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in folder.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            state.EntryCount++;
            if (state.EntryCount > maximumEntries)
                throw new InvalidDataException("В папке Google Drive слишком много файлов.");

            var safeName = MakeSafeDriveEntryName(entry.Name);
            safeName = MakeUniqueDriveEntryName(safeName, usedNames);
            var destinationPath = Path.Combine(destinationDirectory, safeName);

            if (entry.IsFolder)
            {
                Directory.CreateDirectory(destinationPath);
                await DownloadGoogleDriveFolderAsync(
                    entry.Id,
                    entry.ResourceKey.Length > 0 ? entry.ResourceKey : resourceKey,
                    destinationPath,
                    depth + 1,
                    state,
                    cancellationToken,
                    progress);
                continue;
            }

            var downloadedFile = await DownloadGoogleDriveFileAsync(
                entry.Id,
                entry.ResourceKey.Length > 0 ? entry.ResourceKey : resourceKey,
                destinationPath,
                maximumSingleFileBytes,
                cancellationToken,
                progress,
                state,
                entry.Name);

            state.TotalBytes = checked(state.TotalBytes + downloadedFile.Bytes);
            state.CompletedFiles++;
            if (state.TotalBytes > maximumTotalBytes)
                throw new InvalidDataException("Общий размер файлов в папке Google Drive превышает 2 ГБ.");
        }

        return folder.Name;
    }

    private static async Task<(string Name, List<GoogleDriveEntry> Entries)> ListGoogleDriveFolderAsync(
        string folderId,
        string resourceKey,
        CancellationToken cancellationToken)
    {
        var query = $"id={Uri.EscapeDataString(folderId)}";
        if (!string.IsNullOrWhiteSpace(resourceKey))
            query += $"&resourcekey={Uri.EscapeDataString(resourceKey)}";

        var requestUri = new Uri("https://drive.google.com/embeddedfolderview?" + query);
        using var response = await SendGoogleDriveGetAsync(
            requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Google Drive не открыл папку (HTTP {(int)response.StatusCode}). Проверь доступ «Все, у кого есть ссылка — Читатель».");
        }

        if (response.Content.Headers.ContentLength is long htmlLength && htmlLength > 15L * 1024L * 1024L)
            throw new InvalidDataException("Страница папки Google Drive слишком большая.");

        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        var titleMatch = Regex.Match(
            html, @"<title[^>]*>(?<title>.*?)</title>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var folderName = titleMatch.Success
            ? WebUtility.HtmlDecode(Regex.Replace(titleMatch.Groups["title"].Value, "<[^>]+>", " ")).Trim()
            : "Google Drive сборка";
        folderName = Regex.Replace(folderName, @"\s*-\s*Google Drive\s*$", string.Empty, RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(folderName))
            folderName = "Google Drive сборка";

        var entries = new List<GoogleDriveEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var anchorMatches = Regex.Matches(
            html,
            @"<a\b(?<attrs>[^>]*)>(?<body>.*?)</a>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        foreach (Match anchor in anchorMatches)
        {
            var hrefMatch = Regex.Match(
                anchor.Groups["attrs"].Value,
                @"\bhref\s*=\s*['""](?<href>[^'""]+)['""]",
                RegexOptions.IgnoreCase);
            if (!hrefMatch.Success)
                continue;

            var href = WebUtility.HtmlDecode(hrefMatch.Groups["href"].Value);
            if (!Uri.TryCreate(requestUri, href, out var target) ||
                target.Scheme != Uri.UriSchemeHttps ||
                !string.Equals(target.Host, "drive.google.com", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var childFolder = Regex.Match(target.AbsolutePath, @"/folders/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
            var childFile = Regex.Match(target.AbsolutePath, @"/file/d/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase);
            var isFolder = childFolder.Success;
            var id = isFolder
                ? childFolder.Groups[1].Value
                : childFile.Success
                    ? childFile.Groups[1].Value
                    : GetGoogleDriveQueryParameter(target, "id") ?? string.Empty;

            if (!Regex.IsMatch(id, @"^[A-Za-z0-9_-]{10,}$") ||
                string.Equals(id, folderId, StringComparison.Ordinal) ||
                !seen.Add(id))
            {
                continue;
            }

            var visibleName = Regex.Replace(anchor.Groups["body"].Value, "<[^>]+>", " ");
            visibleName = WebUtility.HtmlDecode(visibleName);
            visibleName = Regex.Replace(visibleName, @"\s+", " ").Trim();
            if (string.IsNullOrWhiteSpace(visibleName))
            {
                var titleAttribute = Regex.Match(
                    anchor.Groups["attrs"].Value,
                    @"\b(?:title|aria-label|data-tooltip)\s*=\s*['""](?<value>[^'""]+)['""]",
                    RegexOptions.IgnoreCase);
                visibleName = titleAttribute.Success
                    ? WebUtility.HtmlDecode(titleAttribute.Groups["value"].Value).Trim()
                    : id;
            }

            var childResourceKey = GetGoogleDriveQueryParameter(target, "resourcekey") ?? string.Empty;
            entries.Add(new GoogleDriveEntry(id, visibleName, isFolder, childResourceKey));
        }

        if (entries.Count == 0 &&
            html.Contains("Sign in", StringComparison.OrdinalIgnoreCase) &&
            !html.Contains("folderview", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Google Drive требует входа. Открой доступ к папке: «Все, у кого есть ссылка — Читатель».");
        }

        return (folderName, entries);
    }

    private static async Task<GoogleDriveDownloadResult> DownloadGoogleDriveFileAsync(
        string fileId,
        string resourceKey,
        string destinationPath,
        long maximumBytes,
        CancellationToken cancellationToken,
        IProgress<GoogleDriveImportProgress>? progress,
        GoogleDriveDownloadState? state,
        string? displayName)
    {
        var query = $"export=download&id={Uri.EscapeDataString(fileId)}";
        if (!string.IsNullOrWhiteSpace(resourceKey))
            query += $"&resourcekey={Uri.EscapeDataString(resourceKey)}";

        var downloadUri = new Uri("https://drive.google.com/uc?" + query);
        using var response = await SendGoogleDriveGetAsync(
            downloadUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Не удалось скачать файл с Google Drive (HTTP {(int)response.StatusCode}). Проверь доступ по ссылке.");
        }

        HttpResponseMessage finalResponse = response;
        HttpResponseMessage? confirmedResponse = null;
        try
        {
            if (IsGoogleDriveHtmlResponse(response))
            {
                var responseHtml = await response.Content.ReadAsStringAsync(cancellationToken);
                var candidateUris = new List<Uri>();
                var parsedUri = TryGetGoogleDriveConfirmationUri(responseHtml);
                if (parsedUri is not null)
                    candidateUris.Add(EnsureGoogleDriveResourceKey(parsedUri, resourceKey));

                candidateUris.Add(BuildGoogleDriveDirectDownloadUri(fileId, resourceKey));

                var attemptedUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var lastDiagnostic = BuildGoogleDriveHtmlDiagnostic(response, responseHtml);
                for (var index = 0; index < candidateUris.Count && index < 4; index++)
                {
                    var candidateUri = candidateUris[index];
                    if (!attemptedUris.Add(candidateUri.AbsoluteUri))
                        continue;

                    var attempt = await SendGoogleDriveGetAsync(
                        candidateUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (!attempt.IsSuccessStatusCode)
                    {
                        lastDiagnostic =
                            $"Google Drive вернул HTTP {(int)attempt.StatusCode} при попытке получить файл.";
                        attempt.Dispose();
                        continue;
                    }

                    if (!IsGoogleDriveHtmlResponse(attempt))
                    {
                        confirmedResponse = attempt;
                        finalResponse = attempt;
                        break;
                    }

                    var attemptHtml = await attempt.Content.ReadAsStringAsync(cancellationToken);
                    lastDiagnostic = BuildGoogleDriveHtmlDiagnostic(attempt, attemptHtml);
                    var nestedUri = TryGetGoogleDriveConfirmationUri(attemptHtml);
                    attempt.Dispose();

                    if (nestedUri is not null)
                        candidateUris.Add(EnsureGoogleDriveResourceKey(nestedUri, resourceKey));
                }

                if (confirmedResponse is null)
                {
                    throw new InvalidOperationException(
                        lastDiagnostic + " Проверь доступ «Все, у кого есть ссылка — Читатель», лимит скачиваний и правильность ссылки.");
                }
            }

            if (finalResponse.Content.Headers.ContentLength is long contentLength &&
                contentLength > maximumBytes)
            {
                throw new InvalidDataException("Размер файла Google Drive превышает допустимый лимит 2 ГБ.");
            }

            var directory = Path.GetDirectoryName(destinationPath)
                ?? throw new InvalidOperationException("Не удалось определить временную папку загрузки.");
            Directory.CreateDirectory(directory);

            await using var source = await finalResponse.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            var buffer = new byte[81920];
            long totalBytes = 0;
            long lastReportedBytes = 0;
            var downloadContentLength = finalResponse.Content.Headers.ContentLength;
            var fileLabel = string.IsNullOrWhiteSpace(displayName)
                ? Path.GetFileName(destinationPath)
                : displayName;
            progress?.Report(new GoogleDriveImportProgress(
                "Скачиваю файл", fileLabel, 0, downloadContentLength,
                state?.TotalBytes ?? 0, state?.CompletedFiles ?? 0, IsFolder: state is not null));
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0)
                    break;

                totalBytes = checked(totalBytes + read);
                if (totalBytes > maximumBytes)
                    throw new InvalidDataException("Размер файла Google Drive превышает допустимый лимит 2 ГБ.");

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                if (progress is not null && totalBytes - lastReportedBytes >= 1024L * 1024L)
                {
                    progress.Report(new GoogleDriveImportProgress(
                        "Скачиваю файл", fileLabel, totalBytes, downloadContentLength,
                        checked((state?.TotalBytes ?? 0) + totalBytes),
                        (state?.CompletedFiles ?? 0) + 1,
                        IsFolder: state is not null));
                    lastReportedBytes = totalBytes;
                }
            }

            await target.FlushAsync(cancellationToken);
            if (totalBytes == 0)
                throw new InvalidDataException("Google Drive вернул пустой файл.");

            progress?.Report(new GoogleDriveImportProgress(
                "Файл скачан", fileLabel, totalBytes, downloadContentLength,
                checked((state?.TotalBytes ?? 0) + totalBytes),
                (state?.CompletedFiles ?? 0) + 1,
                IsFolder: state is not null));

            var remoteName = finalResponse.Content.Headers.ContentDisposition?.FileNameStar
                ?? finalResponse.Content.Headers.ContentDisposition?.FileName
                ?? "Google Drive сборка.zip";
            remoteName = WebUtility.UrlDecode(remoteName.Trim('"'));
            remoteName = Path.GetFileName(remoteName);
            return new GoogleDriveDownloadResult(
                string.IsNullOrWhiteSpace(remoteName) ? "Google Drive сборка.zip" : remoteName,
                totalBytes);
        }
        catch
        {
            if (File.Exists(destinationPath))
                File.Delete(destinationPath);
            throw;
        }
        finally
        {
            confirmedResponse?.Dispose();
        }
    }

    private static async Task<HttpResponseMessage> SendGoogleDriveGetAsync(
        Uri requestUri,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GoogleDriveHttpClient.GetAsync(
                requestUri, completionOption, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException(
                BuildGoogleDriveNetworkDiagnostic(requestUri, exception),
                exception);
        }
    }

    private static string BuildGoogleDriveNetworkDiagnostic(
        Uri requestUri,
        HttpRequestException exception)
    {
        var host = exception.RequestMessage?.RequestUri?.Host ?? requestUri.Host;
        var deepest = exception;
        while (deepest.InnerException is not null)
            deepest = deepest.InnerException;

        var reason = deepest.Message;
        if (GoogleDriveCertificateErrors.TryGetValue(host, out var certificateError))
        {
            reason = certificateError;
        }
        else if (GoogleDriveCertificateErrors.Count > 0)
        {
            var recordedError = GoogleDriveCertificateErrors.First();
            reason += $" ({recordedError.Key}: {recordedError.Value})";
        }

        return
            $"Не удалось установить HTTPS-соединение с Google Drive ({host}). Причина: {reason}. " +
            "Проверь дату и время Windows, обновления Windows и корневые сертификаты. " +
            "Соединение также может перехватываться HTTPS-фильтром антивируса, прокси или VPN; " +
            "для проверки попробуй другую сеть. Vector не отключает проверку сертификатов.";
    }

    private static Uri BuildGoogleDriveDirectDownloadUri(string fileId, string resourceKey)
    {
        var query = $"id={Uri.EscapeDataString(fileId)}&export=download&confirm=t";
        if (!string.IsNullOrWhiteSpace(resourceKey))
            query += $"&resourcekey={Uri.EscapeDataString(resourceKey)}";
        return new Uri("https://drive.usercontent.google.com/download?" + query);
    }

    private static Uri EnsureGoogleDriveResourceKey(Uri uri, string resourceKey)
    {
        if (string.IsNullOrWhiteSpace(resourceKey) ||
            !string.IsNullOrWhiteSpace(GetGoogleDriveQueryParameter(uri, "resourcekey")))
        {
            return uri;
        }

        var builder = new UriBuilder(uri);
        var query = builder.Query.TrimStart('?');
        if (query.Length > 0)
            query += "&";
        builder.Query = query + "resourcekey=" + Uri.EscapeDataString(resourceKey);
        return builder.Uri;
    }

    private static string BuildGoogleDriveHtmlDiagnostic(HttpResponseMessage response, string html)
    {
        var titleMatch = Regex.Match(
            html, @"<title[^>]*>(?<title>.*?)</title>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var title = titleMatch.Success
            ? WebUtility.HtmlDecode(Regex.Replace(titleMatch.Groups["title"].Value, "<[^>]+>", " ")).Trim()
            : string.Empty;
        var body = Regex.Replace(html, @"<(script|style)\b[^>]*>.*?</\1>", " ",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        body = WebUtility.HtmlDecode(Regex.Replace(body, "<[^>]+>", " "));
        body = Regex.Replace(body, @"\s+", " ").Trim();
        if (body.Length > 220)
            body = body[..220] + "…";

        var host = response.RequestMessage?.RequestUri?.Host ?? "unknown";
        var details = string.IsNullOrWhiteSpace(body) ? title : body;
        return string.IsNullOrWhiteSpace(details)
            ? $"Google Drive вернул HTML вместо файла (HTTP {(int)response.StatusCode}, {host})."
            : $"Google Drive вернул страницу вместо файла (HTTP {(int)response.StatusCode}, {host}): {details}";
    }

    private static bool IsGoogleDriveHtmlResponse(HttpResponseMessage response)
    {
        var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        return contentType.Contains("html", StringComparison.OrdinalIgnoreCase);
    }

    private static Uri? TryGetGoogleDriveConfirmationUri(string html)
    {
        var forms = Regex.Matches(
            html,
            @"<form\b(?<attrs>[^>]*)>(?<body>.*?)</form>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        foreach (Match form in forms)
        {
            var attrs = form.Groups["attrs"].Value;
            var actionMatch = Regex.Match(
                attrs, @"\baction\s*=\s*['""](?<action>[^'""]+)['""]",
                RegexOptions.IgnoreCase);
            if (!actionMatch.Success)
                continue;

            var action = WebUtility.HtmlDecode(actionMatch.Groups["action"].Value);
            if (!Uri.TryCreate(new Uri("https://drive.google.com/"), action, out var actionUri) ||
                !IsAllowedGoogleDriveDownloadHost(actionUri))
            {
                continue;
            }

            var formId = ReadHtmlAttribute(attrs, "id") ?? string.Empty;
            var queryParts = new List<string>();
            var existingQuery = actionUri.Query.TrimStart('?');
            if (existingQuery.Length > 0)
                queryParts.Add(existingQuery);

            var hasDownloadFields = formId.Equals("download-form", StringComparison.OrdinalIgnoreCase);
            foreach (Match input in Regex.Matches(
                         form.Groups["body"].Value,
                         @"<input\b[^>]*>",
                         RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                var inputTag = input.Value;
                var type = ReadHtmlAttribute(inputTag, "type");
                var name = ReadHtmlAttribute(inputTag, "name");
                var value = ReadHtmlAttribute(inputTag, "value");
                if (string.IsNullOrWhiteSpace(name) || value is null)
                    continue;

                var decodedName = WebUtility.HtmlDecode(name);
                var isDownloadField = decodedName.Equals("id", StringComparison.OrdinalIgnoreCase) ||
                                      decodedName.Equals("export", StringComparison.OrdinalIgnoreCase) ||
                                      decodedName.Equals("confirm", StringComparison.OrdinalIgnoreCase) ||
                                      decodedName.Equals("uuid", StringComparison.OrdinalIgnoreCase) ||
                                      decodedName.Equals("resourcekey", StringComparison.OrdinalIgnoreCase);
                if (!string.Equals(type, "hidden", StringComparison.OrdinalIgnoreCase) && !isDownloadField)
                    continue;

                hasDownloadFields |= isDownloadField;
                queryParts.Add(Uri.EscapeDataString(decodedName) + "=" +
                               Uri.EscapeDataString(WebUtility.HtmlDecode(value)));
            }

            if (!hasDownloadFields)
                continue;

            var builder = new UriBuilder(actionUri) { Query = string.Join("&", queryParts) };
            if (IsAllowedGoogleDriveDownloadHost(builder.Uri))
                return builder.Uri;
        }

        var downloadUrlMatch = Regex.Match(
            html, @"""downloadUrl""\s*:\s*""(?<url>[^""]+)""",
            RegexOptions.IgnoreCase);
        if (downloadUrlMatch.Success)
        {
            var rawUrl = downloadUrlMatch.Groups["url"].Value
                .Replace("\\u003d", "=", StringComparison.OrdinalIgnoreCase)
                .Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase)
                .Replace("\\/", "/")
                .Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var directUri) &&
                IsAllowedGoogleDriveDownloadHost(directUri))
            {
                return directUri;
            }
        }

        var hrefMatch = Regex.Match(
            html,
            @"href\s*=\s*['""](?<href>(?:https://(?:drive\.google\.com|drive\.usercontent\.google\.com)|/)(?:uc\?|download\?)[^'""]+)['""]",
            RegexOptions.IgnoreCase);
        if (hrefMatch.Success)
        {
            var href = WebUtility.HtmlDecode(hrefMatch.Groups["href"].Value);
            if (Uri.TryCreate(new Uri("https://drive.google.com/"), href, out var hrefUri) &&
                IsAllowedGoogleDriveDownloadHost(hrefUri))
            {
                return hrefUri;
            }
        }

        return null;
    }

    private static bool IsAllowedGoogleDriveDownloadHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("docs.google.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("drive.usercontent.google.com", StringComparison.OrdinalIgnoreCase));

    private static string? ReadHtmlAttribute(string tag, string attributeName)
    {
        var match = Regex.Match(
            tag,
            @"\b" + Regex.Escape(attributeName) + @"\s*=\s*(['""])(?<value>.*?)\1",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? match.Groups["value"].Value : null;
    }

    private static string MakeSafeDriveEntryName(string value)
    {
        var name = WebUtility.HtmlDecode(value ?? string.Empty).Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        foreach (var invalid in new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })
            name = name.Replace(invalid, '_');
        name = name.Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
            return "drive-entry";
        return name.Length > 180 ? name[..180] : name;
    }

    private static string MakeUniqueDriveEntryName(string candidate, HashSet<string> usedNames)
    {
        if (usedNames.Add(candidate))
            return candidate;

        var extension = Path.GetExtension(candidate);
        var stem = Path.GetFileNameWithoutExtension(candidate);
        for (var index = 2; index < 10000; index++)
        {
            var suffix = $" ({index})";
            var unique = stem + suffix + extension;
            if (usedNames.Add(unique))
                return unique;
        }

        throw new InvalidDataException("В папке Google Drive есть слишком много файлов с одинаковыми именами.");
    }

    public async Task<LocalModpack> ImportArchiveAsync(
        string archivePath,
        string? name = null,
        string? description = null,
        string? creatorNicknameSnapshot = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            throw new FileNotFoundException("ZIP-архив не найден.", archivePath);
        var extension = Path.GetExtension(archivePath);
        if (!string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(extension, ".mrpack", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Поддерживаются ZIP и Modrinth MRPACK архивы.");
        }

        var packName = NormalizeName(name, Path.GetFileNameWithoutExtension(archivePath));
        var packDescription = NormalizeDescription(description);
        var creator = NormalizeNickname(creatorNicknameSnapshot);

        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(directory);

        try
        {
            var destination = Path.Combine(directory, "pack.zip");
            await using (var source = File.OpenRead(archivePath))
            await using (var target = new FileStream(
                destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await source.CopyToAsync(target, cancellationToken);
            }

            // Opening the archive validates the ZIP container before it enters the local library.
            using (ZipFile.OpenRead(destination)) { }

            var embeddedMetadata = TryReadArchiveMetadata(destination);
            var now = DateTimeOffset.UtcNow;
            var pack = new LocalModpack
            {
                Id = id,
                Name = packName,
                Description = packDescription,
                CreatedByNicknameSnapshot = creator,
                ArchivePath = destination,
                MinecraftVersion = embeddedMetadata?.MinecraftVersion ?? "1.20.1",
                Loader = embeddedMetadata?.Loader ?? "Forge",
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                SizeBytes = new FileInfo(destination).Length,
            };

            await SaveNewMetadataAsync(pack, directory, cancellationToken);
            return pack;
        }
        catch
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
            throw;
        }
    }

    public async Task UpdateMetadataAsync(LocalModpack pack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);

        var archivePath = Path.GetFullPath(pack.ArchivePath);
        var root = Path.GetFullPath(_rootDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!archivePath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(archivePath))
            throw new InvalidOperationException("Файл сборки не принадлежит локальной библиотеке Vector.");

        var directory = Path.GetDirectoryName(archivePath)
            ?? throw new InvalidOperationException("Не удалось определить папку сборки.");
        var metadataPath = Path.Combine(directory, "modpack.json");
        if (!File.Exists(metadataPath))
            throw new FileNotFoundException("Метаданные сборки не найдены.", metadataPath);

        pack.Name = NormalizeName(pack.Name, pack.Name);
        pack.Description = NormalizeDescription(pack.Description);
        pack.CreatedByNicknameSnapshot = NormalizeNickname(pack.CreatedByNicknameSnapshot);
        var workspace = GetWorkspaceDirectory(pack);
        if (workspace is not null)
            await SaveEmbeddedPackMetadataAsync(pack, workspace, cancellationToken);

        pack.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var temporaryPath = metadataPath + ".tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
            {
                await JsonSerializer.SerializeAsync(stream, pack, JsonOptions, cancellationToken);
            }

            File.Move(temporaryPath, metadataPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static string NormalizeName(string? value, string? fallback)
    {
        var name = string.IsNullOrWhiteSpace(value) ? fallback?.Trim() : value.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Укажи название сборки.");
        if (name.Length > 48)
            throw new ArgumentException("Название сборки не должно быть длиннее 48 символов.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Название сборки содержит недопустимые символы.");
        return name;
    }

    private static string NormalizeDescription(string? value)
    {
        var description = (value ?? string.Empty).Trim();
        if (description.Length > 1200)
            throw new ArgumentException("Описание не должно быть длиннее 1200 символов.");
        return description;
    }

    private static string NormalizeNickname(string? value)
    {
        var nickname = (value ?? string.Empty).Trim();
        if (nickname.Length == 0)
            return "Не указан";
        return nickname.Length > 25 ? nickname[..25] : nickname;
    }

    private static async Task SaveNewMetadataAsync(
        LocalModpack pack,
        string directory,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            Path.Combine(directory, "modpack.json"),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            true);
        await JsonSerializer.SerializeAsync(stream, pack, JsonOptions, cancellationToken);
    }
}