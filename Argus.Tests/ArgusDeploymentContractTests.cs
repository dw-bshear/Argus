namespace Argus.Tests;

public class ArgusDeploymentContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();

    [Fact]
    public void Gitignore_excludes_imported_map_tiles_from_source_control()
    {
        var gitignore = File.ReadAllText(Path.Combine(RepositoryRoot, ".gitignore"));

        Assert.Contains("Argus.Web/wwwroot/map-tiles/", gitignore);
        Assert.Contains("!Argus.Web/wwwroot/map-tiles/README.txt", gitignore);
    }

    [Fact]
    public void Tile_import_script_documents_zoom_three_through_eight_and_iis_target_path()
    {
        var scriptPath = Path.Combine(RepositoryRoot, "tools", "Import-ArgusMapTiles.ps1");
        var script = File.ReadAllText(scriptPath);

        Assert.Contains("3..8", script);
        Assert.Contains("C:\\inetpub\\Argus\\wwwroot\\map-tiles", script);
        Assert.Contains("map-tiles", script);
        Assert.Contains("Get-FileHash", script);
    }

    [Fact]
    public void Offline_map_documentation_describes_separate_tile_package_post_install_step()
    {
        var doc = File.ReadAllText(Path.Combine(RepositoryRoot, "docs", "offline-map-tiles.md"));

        Assert.Contains("ArgusMapTiles-z3-z8", doc);
        Assert.Contains("post-install", doc, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/map-tiles/{z}/{x}/{y}.png", doc);
        Assert.Contains("Leaflet", doc);
    }

    [Fact]
    public void Offline_map_documentation_lists_three_map_data_sources()
    {
        var doc = File.ReadAllText(Path.Combine(RepositoryRoot, "docs", "offline-map-tiles.md"));

        Assert.Contains("https://openmaptiles.org/", doc);
        Assert.Contains("https://www.maptiler.com/maps/", doc);
        Assert.Contains("https://protomaps.com/", doc);
        Assert.Contains("raster XYZ", doc);
    }

    private static string LocateRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Argus.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
