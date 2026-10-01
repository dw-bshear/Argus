namespace Argus.Tests;

public class ArgusUiContractTests
{
    private static readonly string RepositoryRoot = LocateRepositoryRoot();

    [Fact]
    public void Map_page_hides_operator_only_zoom_and_tile_details_from_users()
    {
        var mapPage = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "Pages", "Map.cshtml"));

        Assert.DoesNotContain("Initial zoom", mapPage);
        Assert.DoesNotContain("Maximum zoom", mapPage);
        Assert.DoesNotContain("Tile path", mapPage);
        Assert.DoesNotContain("zoom level", mapPage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("data-min-zoom=\"@MapDefaults.MinimumZoom\"", mapPage);
    }

    [Fact]
    public void Main_layout_uses_dense_scalable_status_surfaces()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "wwwroot", "css", "site.css"));

        Assert.Contains("max-width: 1600px", css);
        Assert.Contains("grid-template-columns: repeat(auto-fill, minmax(210px, 1fr))", css);
        Assert.Contains("max-height: 70vh", css);
        Assert.Contains("position: sticky", css);
    }

    [Fact]
    public void Map_script_clamps_world_view_to_available_offline_tiles()
    {
        var script = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "wwwroot", "js", "argus-map.js"));

        Assert.Contains("minZoom", script);
        Assert.Contains("maxBounds", script);
        Assert.Contains("noWrap: true", script);
        Assert.Contains("worldCopyJump: false", script);
    }

    [Fact]
    public void Map_tile_admin_page_is_admin_only_and_accepts_tile_package_uploads()
    {
        var page = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "Pages", "Admin", "MapTiles.cshtml"));
        var model = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "Pages", "Admin", "MapTiles.cshtml.cs"));
        var layout = File.ReadAllText(Path.Combine(RepositoryRoot, "Argus.Web", "Pages", "Shared", "_Layout.cshtml"));

        Assert.Contains("enctype=\"multipart/form-data\"", page);
        Assert.Contains("asp-for=\"TilePackage\"", page);
        Assert.Contains("Update offline map tiles", page);
        Assert.Contains("AdministratorOnly", model);
        Assert.Contains("[Authorize", model);
        Assert.Contains("asp-page=\"/Admin/MapTiles\"", layout);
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
