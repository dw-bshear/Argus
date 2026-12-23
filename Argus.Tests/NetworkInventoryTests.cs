using System.Security.Claims;
using Argus.Web.Data;
using Argus.Web.Domain;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class NetworkInventoryTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
    private static string Source(string path) => File.ReadAllText(Path.Combine(Root, path));

    [Fact]
    public void Node_table_shows_friendly_name_immediately_after_display_name_with_unassigned_fallback()
    {
        var nodes = Source("Pages/Inventory/_Nodes.cshtml");
        Assert.Contains("<th scope=\"col\">Display name</th><th scope=\"col\">Friendly Name</th>", nodes);
        Assert.Contains("string.IsNullOrWhiteSpace(item.Node.FriendlyName) ? \"Unassigned\" : item.Node.FriendlyName", nodes);
        Assert.Contains("<td>@item.Node.DisplayName", nodes);
    }

    [Fact]
    public void Navigation_has_one_inventory_entry_and_two_real_subtabs()
    {
        var layout = Source("Pages/Shared/_Layout.cshtml");
        Assert.Contains("asp-page=\"/Inventory\">Node Inventory", layout);
        var administratorNavigation = System.Text.RegularExpressions.Regex.Match(layout, "@if \\(User\\.IsInRole\\(\"Administrator\"\\)\\)[\\s\\S]*?\\{(?<body>[\\s\\S]*?)\\}").Groups["body"].Value;
        Assert.Contains("asp-page=\"/Inventory\">Node Inventory", administratorNavigation);
        Assert.DoesNotContain("Network Inventory", layout);
        Assert.DoesNotContain("asp-page=\"/Nodes\"", layout);
        Assert.DoesNotContain("asp-page=\"/Locations\"", layout);
        Assert.True(File.Exists(Path.Combine(Root, "Pages/Inventory.cshtml")));
        var shell = Source("Pages/Inventory/_Workspace.cshtml");
        Assert.Contains("<h1>Node Inventory</h1>", shell);
        Assert.Contains("role=\"tablist\"", shell);
        Assert.Equal(2, shell.Split("role=\"tab\"").Length - 1);
        Assert.Equal(2, shell.Split("role=\"tabpanel\"").Length - 1);
        Assert.Contains(">Locations</button>", shell);
        Assert.Contains(">SolarWinds Nodes</button>", shell);
        Assert.Contains("hidden=\"@(Model.SelectedTab != \"locations\")\"", shell);
        Assert.Contains("hidden=\"@(Model.SelectedTab != \"nodes\")\"", shell);
    }

    [Fact]
    public void Location_sections_are_one_stack_with_creation_first_and_a_single_editable_list()
    {
        var locations = Source("Pages/Inventory/_Locations.cshtml");
        var css = Source("wwwroot/css/site.css");
        Assert.True(locations.IndexOf("Create location", StringComparison.Ordinal) < locations.IndexOf("foreach", StringComparison.Ordinal));
        Assert.Equal(1, locations.Split("foreach (var location in Model.Locations)").Length - 1);
        Assert.DoesNotContain("foreach (var location in Model.Dashboard.Locations)", locations);
        Assert.DoesNotContain("Edit / disable locations", locations);
        Assert.Contains("inventory-location-summary", locations);
        Assert.Contains("location.IsActive", locations);
        Assert.Contains("StatusText", locations);
        Assert.Contains("location.Latitude", locations);
        Assert.Contains("location.Longitude", locations);
        Assert.Contains(".inventory-location-grid { display: grid; grid-template-columns: minmax(0, 1fr);", css);
    }

    [Fact]
    public void Workflows_are_separated_and_upstream_fields_remain_read_only()
    {
        Assert.True(File.Exists(Path.Combine(Root, "Pages/Inventory/_Locations.cshtml")));
        var locations = Source("Pages/Inventory/_Locations.cshtml");
        var nodes = Source("Pages/Inventory/_Nodes.cshtml");
        Assert.Contains("asp-page-handler=\"SaveLocation\"", locations);
        Assert.DoesNotContain("asp-page-handler=\"Assign\"", locations);
        Assert.DoesNotContain("asp-page-handler=\"Annotate\"", locations);
        Assert.Contains("Unassigned nodes", nodes);
        Assert.Contains("asp-page-handler=\"Assign\"", nodes);
        Assert.Contains("asp-page-handler=\"Annotate\"", nodes);
        Assert.Contains("<details", nodes);
        foreach (var field in new[] { "Display name", "SolarWinds caption", "IP address", "Status", "Argus location" }) Assert.Contains(field, nodes);
        Assert.Contains("Model.CanManage", locations);
        Assert.Contains("Model.CanManage", nodes);
        Assert.DoesNotContain("Prism/Argus", nodes);
        Assert.Contains("asp-page=\"/Inventory\"", nodes);
        Assert.Contains("asp-page=\"/Inventory\"", locations);
        var css = Source("wwwroot/css/site.css");
        Assert.Contains(".inventory-panel[hidden]", css);
        Assert.Contains(".inventory-form", css);
    }

    [Fact]
    public void Tab_script_supports_keyboard_and_url_state_without_anchor_jumps()
    {
        Assert.True(File.Exists(Path.Combine(Root, "wwwroot/js/inventory-tabs.js")));
        var script = Source("wwwroot/js/inventory-tabs.js");
        foreach (var key in new[] { "ArrowLeft", "ArrowRight", "Home", "End", "hashchange", "popstate", "replaceState", "aria-selected", "tabIndex", ".hidden", "searchParams" }) Assert.Contains(key, script);
        Assert.DoesNotContain("location.hash =", script);
    }

    [Fact]
    public void Legacy_locations_get_redirects_to_canonical_locations_tab()
    {
        var page = Page(null!, null!);
        var redirect = Assert.IsType<RedirectToPageResult>(page.OnGet());
        Assert.Equal("/Inventory", redirect.PageName);
        Assert.Equal("locations", redirect.RouteValues!["tab"]);
    }

    [Theory]
    [InlineData("Assign", "nodes")]
    [InlineData("Annotate", "nodes")]
    [InlineData("SaveLocation", "locations")]
    public async Task Successful_posts_redirect_to_their_canonical_subtab(string handler, string expected)
    {
        await using var db = Context();
        var repository = new EfArgusRepository(db);
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(42, "Original", "10.0.0.42", NodeStatus.Up));
        db.Locations.Add(new ArgusLocationEntity { Name = "Site", IsActive = true });
        await db.SaveChangesAsync();
        var page = Page(db, repository);
        var result = handler switch
        {
            "Assign" => await page.OnPostAssignAsync(42, db.Locations.Single().Id),
            "Annotate" => await page.OnPostAnnotateAsync(42, "Friendly", "Notes"),
            _ => await page.OnPostSaveLocationAsync(null, "New Site", "", 0, 0, true)
        };
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/Inventory", redirect.PageName);
        Assert.Equal(expected, redirect.RouteValues!["tab"]);
    }

    [Theory]
    [InlineData("Assign", false, "nodes")]
    [InlineData("Annotate", false, "nodes")]
    [InlineData("SaveLocation", false, "locations")]
    [InlineData("Assign", true, "nodes")]
    [InlineData("Annotate", true, "nodes")]
    [InlineData("SaveLocation", true, "locations")]
    public async Task Validation_keeps_the_relevant_panel_selected(string handler, bool bindingError, string expected)
    {
        await using var db = Context();
        var page = Page(db, new EfArgusRepository(db));
        if (bindingError) page.ModelState.AddModelError("nodeId", "Invalid number");
        var result = handler switch
        {
            "Assign" => await page.OnPostAssignAsync(42, -1),
            "Annotate" => await page.OnPostAnnotateAsync(42, new string('x', 257), ""),
            _ => await page.OnPostSaveLocationAsync(null, "", "", 0, 0, true)
        };
        Assert.IsType<PageResult>(result);
        Assert.False(page.ModelState.IsValid);
        Assert.Equal(expected, page.SelectedTab);
    }

    private static ArgusDbContext Context() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static LocationsModel Page(ArgusDbContext db, IArgusRepository repository) => new(repository, db, new LocationManagementService(db, repository))
    {
        PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Administrator") }, "Test")) } }
    };
}
