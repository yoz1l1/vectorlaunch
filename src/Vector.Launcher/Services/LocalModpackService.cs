using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vector.Launcher.Models;

namespace Vector.Launcher.Services;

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
            if (manifest is null)
                return null;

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

            var minecraftVersion = ReadString(root, "minecraftVersion");
            var loader = NormalizeLoader(ReadString(root, "loader"));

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

            if (string.IsNullOrWhiteSpace(minecraftVersion) ||
                string.IsNullOrWhiteSpace(loader))
            {
                return null;
            }

            return (minecraftVersion.Trim(), loader);
        }
        catch (Exception ex) when (
            ex is JsonException or InvalidDataException or IOException or
            UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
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