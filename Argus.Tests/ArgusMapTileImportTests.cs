using System.IO.Compression;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;

namespace Argus.Tests;

public class ArgusMapTileImportTests
{
    [Fact]
    public async Task Zip_import_replaces_requested_zoom_folders_and_reports_imported_tiles()
    {
        using var workspace = TemporaryWorkspace.Create();
        var packagePath = Path.Combine(workspace.Root, "tiles.zip");
        CreateTileZip(packagePath, new[] { 3, 4 });
        var file = OpenFormFile(packagePath);
        var importer = new MapTileImportService();

        var result = await importer.ImportAsync(file, workspace.Destination, 3, 4, CancellationToken.None);

        Assert.Equal(24, result.TileCount);
        Assert.Equal(new[] { 3, 4 }, result.ZoomLevels);
        Assert.True(File.Exists(Path.Combine(workspace.Destination, "3", "0", "0.png")));
        Assert.True(File.Exists(Path.Combine(workspace.Destination, "4", "0", "0.png")));
        Assert.True(File.Exists(Path.Combine(workspace.Destination, "ATTRIBUTION.txt")));
    }

    [Fact]
    public async Task Zip_import_rejects_archives_with_path_traversal_entries()
    {
        using var workspace = TemporaryWorkspace.Create();
        var packagePath = Path.Combine(workspace.Root, "bad.zip");
        using (var archive = ZipFile.Open(packagePath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("3/0/0.png");
            archive.CreateEntry("../outside.png");
        }
        var importer = new MapTileImportService();

        var exception = await Assert.ThrowsAsync<MapTileImportException>(() => importer.ImportAsync(OpenFormFile(packagePath), workspace.Destination, 3, 3, CancellationToken.None));

        Assert.Contains("unsafe path", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(workspace.Root, "outside.png")));
    }

    [Fact]
    public async Task Zip_import_rejects_packages_missing_required_zoom_folders()
    {
        using var workspace = TemporaryWorkspace.Create();
        var packagePath = Path.Combine(workspace.Root, "missing.zip");
        CreateTileZip(packagePath, new[] { 3 });
        var importer = new MapTileImportService();

        var exception = await Assert.ThrowsAsync<MapTileImportException>(() => importer.ImportAsync(OpenFormFile(packagePath), workspace.Destination, 3, 4, CancellationToken.None));

        Assert.Contains("missing required zoom folders: 4", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static IFormFile OpenFormFile(string path)
    {
        var stream = new MemoryStream(File.ReadAllBytes(path));
        return new FormFile(stream, 0, stream.Length, "TilePackage", Path.GetFileName(path));
    }

    private static void CreateTileZip(string path, int[] zoomLevels)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var zoom in zoomLevels)
        {
            var max = 1 << zoom;
            for (var x = 0; x < max; x++)
            {
                archive.CreateEntryFromFile(CreatePngStub(), $"{zoom}/{x}/0.png");
            }
        }
        var attribution = archive.CreateEntry("ATTRIBUTION.txt");
        using var writer = new StreamWriter(attribution.Open());
        writer.Write("Test attribution");
    }

    private static string CreatePngStub()
    {
        var path = Path.GetTempFileName();
        File.WriteAllBytes(path, new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        return path;
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        private TemporaryWorkspace(string root)
        {
            Root = root;
            Destination = Path.Combine(root, "map-tiles");
        }

        public string Root { get; }
        public string Destination { get; }

        public static TemporaryWorkspace Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "ArgusTileImportTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new TemporaryWorkspace(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
