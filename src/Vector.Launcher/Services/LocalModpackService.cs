using System.IO;
using System.IO.Compression;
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
        var workspaceDirectory = Path.Combine(_workspaceRootDirectory, id, "mods");
        var packDirectory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(workspaceDirectory);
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
            var workspaceContainer = Path.GetDirectoryName(workspaceDirectory);
            if (!string.IsNullOrWhiteSpace(workspaceContainer) && Directory.Exists(workspaceContainer))
                Directory.Delete(workspaceContainer, true);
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

    public string GetModList(LocalModpack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var workspace = GetWorkspaceDirectory(pack);

        if (workspace is not null)
        {
            foreach (var file in Directory.EnumerateFiles(workspace, "*.jar", SearchOption.TopDirectoryOnly).Take(200))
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
            await Task.Run(
                () => ZipFile.CreateFromDirectory(workspace, temporaryArchive, CompressionLevel.Optimal, false),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            File.Move(temporaryArchive, archive, true);
            pack.SizeBytes = new FileInfo(archive).Length;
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

    public async Task<LocalModpack> ImportArchiveAsync(
        string archivePath,
        string? name = null,
        string? description = null,
        string? creatorNicknameSnapshot = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            throw new FileNotFoundException("ZIP-архив не найден.", archivePath);
        if (!string.Equals(Path.GetExtension(archivePath), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Пока поддерживаются только ZIP-архивы.");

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

            var now = DateTimeOffset.UtcNow;
            var pack = new LocalModpack
            {
                Id = id,
                Name = packName,
                Description = packDescription,
                CreatedByNicknameSnapshot = creator,
                ArchivePath = destination,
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