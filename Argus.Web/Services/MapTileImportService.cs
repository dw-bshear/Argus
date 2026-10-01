using System.IO.Compression;
using Microsoft.AspNetCore.Http;

namespace Argus.Web.Services;

public interface IMapTileImportService
{
    Task<MapTileImportResult> ImportAsync(IFormFile tilePackage, string destinationPath, int minimumZoom, int maximumZoom, CancellationToken cancellationToken = default);
}

public sealed class MapTileImportService : IMapTileImportService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".txt"
    };

    public async Task<MapTileImportResult> ImportAsync(IFormFile tilePackage, string destinationPath, int minimumZoom, int maximumZoom, CancellationToken cancellationToken = default)
    {
        if (tilePackage.Length == 0)
        {
            throw new MapTileImportException("Choose a non-empty tile package.");
        }

        if (!Path.GetExtension(tilePackage.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new MapTileImportException("Argus currently accepts .zip tile packages containing raster XYZ folders.");
        }

        if (minimumZoom < 0 || maximumZoom < minimumZoom || maximumZoom > 18)
        {
            throw new MapTileImportException("Choose a valid zoom range between 0 and 18.");
        }

        var requiredZoomLevels = Enumerable.Range(minimumZoom, maximumZoom - minimumZoom + 1).ToArray();
        var tempRoot = Path.Combine(Path.GetTempPath(), "ArgusMapTileImport-" + Guid.NewGuid().ToString("N"));
        var extractedRoot = Path.Combine(tempRoot, "extracted");

        try
        {
            Directory.CreateDirectory(extractedRoot);
            await using (var stream = tilePackage.OpenReadStream())
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(entry.Name))
                    {
                        continue;
                    }

                    var relativePath = NormalizeEntryPath(entry.FullName);
                    var extension = Path.GetExtension(relativePath);
                    if (!AllowedExtensions.Contains(extension))
                    {
                        throw new MapTileImportException($"Tile package contains unsupported file type '{extension}'.");
                    }

                    var destination = Path.GetFullPath(Path.Combine(extractedRoot, relativePath));
                    var extractedRootFullPath = Path.GetFullPath(extractedRoot + Path.DirectorySeparatorChar);
                    if (!destination.StartsWith(extractedRootFullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new MapTileImportException("Tile package contains an unsafe path.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, overwrite: true);
                }
            }

            var importRoot = FindImportRoot(extractedRoot, requiredZoomLevels)
                ?? throw new MapTileImportException($"Tile package is missing required zoom folders: {string.Join(", ", requiredZoomLevels)}.");

            var missingZoomLevels = requiredZoomLevels
                .Where(zoom => !Directory.Exists(Path.Combine(importRoot, zoom.ToString())))
                .ToArray();
            if (missingZoomLevels.Length > 0)
            {
                throw new MapTileImportException($"Tile package is missing required zoom folders: {string.Join(", ", missingZoomLevels)}.");
            }

            Directory.CreateDirectory(destinationPath);
            foreach (var zoom in requiredZoomLevels)
            {
                var destinationZoom = Path.Combine(destinationPath, zoom.ToString());
                if (Directory.Exists(destinationZoom))
                {
                    Directory.Delete(destinationZoom, recursive: true);
                }

                CopyDirectory(Path.Combine(importRoot, zoom.ToString()), destinationZoom);
            }

            var attributionSource = Path.Combine(importRoot, "ATTRIBUTION.txt");
            if (File.Exists(attributionSource))
            {
                File.Copy(attributionSource, Path.Combine(destinationPath, "ATTRIBUTION.txt"), overwrite: true);
            }

            var tileCount = requiredZoomLevels
                .Select(zoom => Path.Combine(destinationPath, zoom.ToString()))
                .Where(Directory.Exists)
                .SelectMany(zoomPath => Directory.EnumerateFiles(zoomPath, "*.*", SearchOption.AllDirectories))
                .Count(IsTileFile);

            return new MapTileImportResult(tileCount, requiredZoomLevels, destinationPath, DateTimeOffset.UtcNow);
        }
        catch (InvalidDataException exception)
        {
            throw new MapTileImportException("Tile package is not a valid zip archive.", exception);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static string NormalizeEntryPath(string entryPath)
    {
        var normalized = entryPath.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0 || normalized.Contains("../", StringComparison.Ordinal) || normalized.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(normalized))
        {
            throw new MapTileImportException("Tile package contains an unsafe path.");
        }

        return normalized.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string? FindImportRoot(string extractedRoot, int[] requiredZoomLevels)
    {
        var candidates = new[] { extractedRoot }
            .Concat(Directory.EnumerateDirectories(extractedRoot))
            .ToArray();

        return candidates.FirstOrDefault(candidate => requiredZoomLevels.All(zoom => HasZoomFolder(candidate, zoom)))
            ?? candidates.FirstOrDefault(candidate => requiredZoomLevels.Any(zoom => HasZoomFolder(candidate, zoom)));
    }

    private static bool HasZoomFolder(string root, int zoom)
    {
        var zoomPath = Path.Combine(root, zoom.ToString());
        if (!Directory.Exists(zoomPath))
        {
            return false;
        }

        return Directory.EnumerateFiles(zoomPath, "*.*", SearchOption.AllDirectories)
            .Where(IsTileFile)
            .Any(file => Path.GetRelativePath(zoomPath, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length >= 2);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(directory.Replace(source, destination, StringComparison.Ordinal));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories))
        {
            if (!IsTileFile(file))
            {
                continue;
            }

            var target = file.Replace(source, destination, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static bool IsTileFile(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record MapTileImportResult(int TileCount, int[] ZoomLevels, string DestinationPath, DateTimeOffset ImportedUtc);

public sealed class MapTileImportException : Exception
{
    public MapTileImportException(string message) : base(message)
    {
    }

    public MapTileImportException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
