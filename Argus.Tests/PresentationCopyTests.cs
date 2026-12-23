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
    public void Dashboard_keeps_location_health_and_sync_status_without_summary_boxes()
    {
        var page = Page("Index.cshtml");
        Assert.DoesNotContain("hero-panel", page);
        Assert.DoesNotContain("hero-metrics", page);
        Assert.DoesNotContain("@Model.WorkQueue.", page);
        Assert.DoesNotContain("<h1>Dashboard</h1>", page);
        Assert.Contains("<h1 class=\"h2\">WAN locations</h1>", page);
        Assert.Contains("_ViewSelector", page);
        Assert.Contains("~/js/monitoring-views.js", page);
        Assert.Contains("Status sync completed: ·", page);
        Assert.Contains("Model.LastSuccessfulSyncUtc?.ToString(\"u\")", page);
        Assert.Contains("Awaiting first status update.", page);
        Assert.DoesNotContain("SolarWinds sync:", page);
        Assert.DoesNotContain("LastSync?.Status", page);
        Assert.DoesNotContain("LastSync?.Message", page);
        Assert.Contains("@location.StatusText", page);
        Assert.Contains("@location.UpNodeCount", page);
        Assert.Contains("@location.DownNodeCount", page);
        Assert.Contains("@location.TotalNodeCount", page);
        Assert.DoesNotContain("Total nodes", page, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dashboard_does_not_duplicate_map_navigation()
    {
        var page = Page("Index.cshtml");
        Assert.DoesNotContain("Open map", page);
        Assert.DoesNotContain("asp-page=\"/Map\"", page);
        Assert.Contains("asp-page=\"/Map\"", Page("Shared/_Layout.cshtml"));
    }

    [Fact]
    public void Dashboard_selector_auto_opens_with_a_no_script_fallback_and_keeps_map_behavior()
    {
        var selector = Page("Shared/_ViewSelector.cshtml");
        Assert.Contains("Model.Selected.Kind == \"Dashboard\"", selector);
        Assert.Contains("data-auto-open", selector);
        Assert.Contains("<noscript>", selector);
        Assert.Contains("method=\"get\"", selector);
        Assert.Contains("name=\"view\"", selector);
        Assert.Contains("Model.Available", selector);
    }

    [Theory]
    [InlineData("Admin/Settings.cshtml", "Connection help")]
    [InlineData("Admin/_WindowsGroups.cshtml", "Group mapping help")]
    [InlineData("Admin/MapTiles.cshtml", "Package requirements")]
    [InlineData("Admin/_Banners.cshtml", "Help")]
    [InlineData("Admin/_MonitoringViews.cshtml", "Help")]
    [InlineData("Admin/_UserManagement.cshtml", "Help")]
    [InlineData("Admin/_DatabaseSettings.cshtml", "SQL help")]
    [InlineData("Admin/Settings.cshtml", "Recent sync runs")]
    public void Technical_guidance_is_collapsed_by_default(string path, string title)
    {
        var markup = Page(path);
        var disclosure = Regex.Match(markup, @"<details\b(?<attributes>[^>]*)>\s*<summary>" + Regex.Escape(title) + @"</summary>(?<body>[\s\S]*?)</details>");
        Assert.True(disclosure.Success, $"Missing collapsed help: {title}");
        Assert.DoesNotContain("open", disclosure.Groups["attributes"].Value);
    }

    [Fact]
    public void User_management_shows_a_separate_concise_description_for_each_access_level()
    {
        var markup = Page("Admin/_UserManagement.cshtml");
        var summary = Regex.Match(markup, "<div[^>]*id=\"access-level-summary\"[^>]*>(?<body>[\\s\\S]*?)</div>");
        Assert.True(summary.Success);
        Assert.True(summary.Index < markup.IndexOf("_WindowsGroups", StringComparison.Ordinal));
        var body = summary.Groups["body"].Value;
        Assert.Equal(3, Regex.Matches(body, "<p\\b").Count);
        Assert.Contains("<strong>View</strong> — View permitted dashboards and maps.", body);
        Assert.Contains("<strong>User</strong> — Same viewing access as View; no administrative access.", body);
        Assert.Contains("<strong>Administrator</strong> — Access all dashboards and maps; manage inventory, settings and users.", body);
        Assert.DoesNotContain("<strong>View / User</strong>", markup);
        Assert.Contains("aria-describedby=\"access-level-summary\"", markup);
    }

    [Fact]
    public void Admin_pages_keep_action_warnings_and_controls()
    {
        var groups = Page("Admin/_WindowsGroups.cshtml");
        Assert.Contains("local recovery administrator", groups);
        Assert.Contains("No matching group", groups);
        foreach (var handler in new[] { "AddWindowsGroup", "RemoveWindowsGroup" }) Assert.Contains($"asp-page-handler=\"{handler}\"", groups);
        var tiles = Page("Admin/MapTiles.cshtml");
        Assert.Contains("replaces", tiles);
        Assert.Contains("asp-for=\"TilePackage\"", tiles);
        Assert.Contains("asp-for=\"MaximumZoom\"", tiles);
        Assert.Contains("asp-validation-summary", tiles);
        Assert.Contains("@Model.RequestId", Page("Error.cshtml"));
    }
}
