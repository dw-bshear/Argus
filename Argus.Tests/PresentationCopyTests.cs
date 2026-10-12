using System.Text.RegularExpressions;

namespace Argus.Tests;
public class PresentationCopyTests
{
    private static string Page(string path) => File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web/Pages", path)));

    [Theory]
    [InlineData("Index.cshtml", "A many-eyed watcher")]
    [InlineData("Map.cshtml", "Use the map to move")]
    [InlineData("Inventory/_Workspace.cshtml", "Organize imported SolarWinds")]
    [InlineData("Inventory/_Locations.cshtml", "Maintain local site names")]
    [InlineData("Inventory/_Nodes.cshtml", "Review imported inventory")]
    [InlineData("Admin/Settings.cshtml", "can later be stored per account")]
    [InlineData("Admin/MapTiles.cshtml", "GitHub repository")]
    [InlineData("Error.cshtml", "Development Mode")]
    public void Pages_do_not_present_product_or_developer_explanations(string page, string removedCopy) => Assert.DoesNotContain(removedCopy, Page(page));

    [Fact]
    public void Dashboard_keeps_live_counts_and_sync_status()
    {
        var page = Page("Index.cshtml");
        Assert.Contains("<h1>Dashboard</h1>", page);
        Assert.Contains("@Model.WorkQueue.UnassignedNodeCount", page);
        Assert.Contains("Model.LastSync?.Status", page);
        Assert.Contains("@location.StatusText", page);
    }

    [Theory]
    [InlineData("Admin/Settings.cshtml", "Connection help")]
    [InlineData("Admin/_DirectorySettings.cshtml", "Directory setup help")]
    [InlineData("Admin/_UserManagement.cshtml", "Access levels")]
    [InlineData("Admin/MapTiles.cshtml", "Package requirements")]
    public void Technical_guidance_is_collapsed_by_default(string path, string title)
    {
        var markup = Page(path);
        var disclosure = Regex.Match(markup, @"<details\b(?<attributes>[^>]*)>\s*<summary>" + Regex.Escape(title) + @"</summary>(?<body>[\s\S]*?)</details>");
        Assert.True(disclosure.Success, $"Missing collapsed help: {title}");
        Assert.DoesNotContain("open", disclosure.Groups["attributes"].Value);
    }

    [Fact]
    public void Admin_pages_keep_action_warnings_and_controls()
    {
        var directory = Page("Admin/_DirectorySettings.cshtml");
        Assert.Contains("deactivates", directory);
        Assert.Contains("disabled View", directory);
        foreach (var handler in new[] { "Directory", "TestDirectory", "ImportDirectory" }) Assert.Contains($"asp-page-handler=\"{handler}\"", directory);
        var tiles = Page("Admin/MapTiles.cshtml");
        Assert.Contains("replaces", tiles);
        Assert.Contains("asp-for=\"TilePackage\"", tiles);
        Assert.Contains("asp-for=\"MaximumZoom\"", tiles);
        Assert.Contains("asp-validation-summary", tiles);
        Assert.Contains("@Model.RequestId", Page("Error.cshtml"));
    }
}
