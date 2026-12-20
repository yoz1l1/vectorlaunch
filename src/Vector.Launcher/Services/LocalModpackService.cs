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

    public LocalModpackService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _rootDirectory = Path.Combine(appData, "VectorLauncher", "modpacks");
    }

    public async Task<IReadOnlyList<LocalModpack>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_rootDirectory))
            return [];

        var packs = new List<LocalModpack>();
        foreach (var metadataFile in Directory.EnumerateFiles(_rootDirectory, "modpack.json", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var stream = File.OpenRead(metadataFile);
                var pack = await JsonSerializer.DeserializeAsync<LocalModpack>(stream, JsonOptions, cancellationToken);
                if (pack is not null && File.Exists(pack.ArchivePath))
                    packs.Add(pack);
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return packs.OrderByDescending(pack => pack.CreatedAtUtc).ToArray();
    }

    public async Task<LocalModpack> CreateFromFolderAsync(string sourceDirectory, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory))
            throw new DirectoryNotFoundException("Выбранная папка не найдена.");

        var source = Path.GetFullPath(sourceDirectory);
        var root = Path.GetFullPath(_rootDirectory);
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (source.Equals(root, StringComparison.OrdinalIgnoreCase) || source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Нельзя создавать архив из папки, где Vector хранит архивы сборок.");

        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(directory);
        var archive = Path.Combine(directory, "pack.zip");
        try
        {
            await Task.Run(() => ZipFile.CreateFromDirectory(source, archive, CompressionLevel.Optimal, false), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var pack = new LocalModpack
            {
                Id = id,
                Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source)),
                ArchivePath = archive,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                SizeBytes = new FileInfo(archive).Length
            };
            await SaveMetadataAsync(pack, directory, cancellationToken);
            return pack;
        }
        catch
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            throw;
        }
    }

    public async Task<LocalModpack> ImportArchiveAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            throw new FileNotFoundException("ZIP-архив не найден.", archivePath);
        if (!string.Equals(Path.GetExtension(archivePath), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Пока поддерживаются только ZIP-архивы.");

        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_rootDirectory, id);
        Directory.CreateDirectory(directory);
        try
        {
            var destination = Path.Combine(directory, "pack.zip");
            await using (var source = File.OpenRead(archivePath))
            await using (var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await source.CopyToAsync(target, cancellationToken);

            var pack = new LocalModpack
            {
                Id = id,
                Name = Path.GetFileNameWithoutExtension(archivePath),
                ArchivePath = destination,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                SizeBytes = new FileInfo(destination).Length
            };
            await SaveMetadataAsync(pack, directory, cancellationToken);
            return pack;
        }
        catch
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            throw;
        }
    }

    private static async Task SaveMetadataAsync(LocalModpack pack, string directory, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(Path.Combine(directory, "modpack.json"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, true);
        await JsonSerializer.SerializeAsync(stream, pack, JsonOptions, cancellationToken);
    }
}