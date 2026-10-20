using System.Security.Claims;
using Argus.Web.Data;
using Argus.Web.Pages.Admin;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class SolarWindsConsoleTests
{
    private static ClaimsPrincipal Principal(string? role, bool authenticated = true) => role is null
        ? new ClaimsPrincipal()
        : new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, authenticated ? "Test" : null));
    private static PageContext Context(string? role) => new() { HttpContext = new DefaultHttpContext { User = Principal(role) } };
    private static ArgusDbContext Database() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData(null)]
    [InlineData("View")]
    [InlineData("User")]
    public void Non_administrators_never_resolve_console_configuration_or_destinations(string? role)
    {
        var links = new SolarWindsConsoleLinks(null!);
        Assert.Null(links.GetNodeUrl(Principal(role), 1001));
        Assert.Null(links.GetNodeUrl(Principal("Administrator", false), 1001));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://solarwinds.example.com")]
    [InlineData("//solarwinds.example.com")]
    [InlineData("https://user:password@solarwinds.example.com")]
    [InlineData("https://solarwinds.example.com/Orion/Login.aspx")]
    [InlineData("https://solarwinds.example.com/?redirect=https://evil.example.com")]
    [InlineData("https://solarwinds.example.com/#fragment")]
    [InlineData("https://solarwinds.example.com\\evil")]
    public void Console_setting_rejects_non_https_origins_and_embedded_navigation(string value) =>
        Assert.Throws<ArgumentException>(() => SolarWindsConsoleLinks.ValidateConsoleUrl(value));

    [Theory]
    [InlineData("https://solarwinds.example.com", "https://solarwinds.example.com/")]
    [InlineData(" https://solarwinds.example.com:8443/ ", "https://solarwinds.example.com:8443/")]
    public void Console_origin_is_normalized_independently_of_the_api(string value, string expected) =>
        Assert.Equal(expected, SolarWindsConsoleLinks.ValidateConsoleUrl(value)!.AbsoluteUri);

    [Fact]
    public async Task Administrator_links_use_only_the_console_origin_and_imported_node_id()
    {
        using var db = Database();
        await ArgusDbSeeder.SeedAsync(db);
        db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl).Value = "https://solarwinds.example.com:8443/";
        db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsEndpoint).Value = "https://api.example.com:17774/SolarWinds/InformationService/v3/Json/Query";
        await db.SaveChangesAsync();
        var links = new SolarWindsConsoleLinks(db);
        Assert.Equal("https://solarwinds.example.com:8443/Orion/NetPerfMon/NodeDetails.aspx?NetObject=N:1001", links.GetNodeUrl(Principal("Administrator"), 1001));
        Assert.Null(links.GetNodeUrl(Principal("Administrator"), 0));
        Assert.Null(links.GetNodeUrl(Principal("Administrator"), -1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    public async Task Unconfigured_or_invalid_saved_origins_disable_links(string value)
    {
        using var db = Database();
        db.Settings.Add(new ArgusSettingEntity { Key = ArgusSettingKeys.SolarWindsWebConsoleUrl, Value = value });
        await db.SaveChangesAsync();
        Assert.Null(new SolarWindsConsoleLinks(db).GetNodeUrl(Principal("Administrator"), 1001));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("View")]
    [InlineData("User")]
    public async Task Console_handlers_deny_non_administrators_before_dependencies(string? role)
    {
        var settings = new SettingsModel(null!, null!) { PageContext = Context(role) };
        Assert.IsType<ForbidResult>(await settings.OnPostConsoleAsync("https://solarwinds.example.com"));
        var redirect = new SolarWindsNodeModel(null!, null!) { PageContext = Context(role) };
        Assert.IsType<ForbidResult>(redirect.OnGet(1001));
    }

    [Fact]
    public async Task Console_setting_can_be_saved_and_disabled_without_configuring_the_api()
    {
        using var db = Database();
        await ArgusDbSeeder.SeedAsync(db);
        var settings = new SettingsModel(db, null!) { PageContext = Context("Administrator") };
        Assert.IsType<RedirectToPageResult>(await settings.OnPostConsoleAsync("https://solarwinds.example.com:8443"));
        Assert.Equal("https://solarwinds.example.com:8443/", db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl).Value);
        Assert.Equal("", db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsEndpoint).Value);
        await ArgusDbSeeder.SeedAsync(db);
        Assert.Equal("https://solarwinds.example.com:8443/", db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl).Value);
        Assert.IsType<RedirectToPageResult>(await settings.OnPostConsoleAsync(""));
        Assert.Null(new SolarWindsConsoleLinks(db).GetNodeUrl(Principal("Administrator"), 1001));
    }

    [Fact]
    public async Task Invalid_console_setting_does_not_overwrite_the_saved_value()
    {
        using var db = Database();
        await ArgusDbSeeder.SeedAsync(db);
        var settings = new SettingsModel(db, null!) { PageContext = Context("Administrator") };
        await settings.OnPostConsoleAsync("https://solarwinds.example.com");
        Assert.IsType<PageResult>(await settings.OnPostConsoleAsync("https://evil.example.com/path"));
        Assert.Equal("https://solarwinds.example.com/", db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl).Value);
    }

    [Fact]
    public async Task Redirect_requires_an_existing_imported_node_and_valid_console_setting()
    {
        using var db = Database();
        await ArgusDbSeeder.SeedAsync(db);
        await ArgusDbSeeder.SeedDemoDataAsync(db);
        var model = new SolarWindsNodeModel(db, new SolarWindsConsoleLinks(db)) { PageContext = Context("Administrator") };
        Assert.IsType<NotFoundResult>(model.OnGet(1001));
        db.Settings.Single(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl).Value = "https://solarwinds.example.com/";
        await db.SaveChangesAsync();
        model = new SolarWindsNodeModel(db, new SolarWindsConsoleLinks(db)) { PageContext = Context("Administrator") };
        Assert.Equal("https://solarwinds.example.com/Orion/NetPerfMon/NodeDetails.aspx?NetObject=N:1001", Assert.IsType<RedirectResult>(model.OnGet(1001)).Url);
        Assert.IsType<NotFoundResult>(model.OnGet(999999));
        Assert.IsType<NotFoundResult>(model.OnGet(-1));
        Assert.Contains(typeof(SolarWindsNodeModel).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>(), x => x.Policy == ArgusPolicies.AdministratorOnly);
    }

    [Fact]
    public void Node_links_are_new_tab_role_gated_and_not_added_to_map_api_payloads()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var partial = File.ReadAllText(Path.Combine(root, "Pages/Shared/_SolarWindsNodeLink.cshtml"));
        Assert.Contains("ConsoleLinks.GetNodeUrl(User, Model)", partial);
        Assert.Contains("asp-page=\"/Admin/SolarWindsNode\"", partial);
        Assert.Contains("target=\"_blank\"", partial);
        Assert.Contains("rel=\"noopener noreferrer\"", partial);
        Assert.Contains("Open in SolarWinds", partial);
        Assert.Contains("_SolarWindsNodeLink", File.ReadAllText(Path.Combine(root, "Pages/Inventory/_Nodes.cshtml")));
        Assert.DoesNotContain("SolarWindsConsoleLinks", File.ReadAllText(Path.Combine(root, "Services/MapLocationFeed.cs")));
        var settings = File.ReadAllText(Path.Combine(root, "Pages/Admin/Settings.cshtml"));
        Assert.Contains("asp-page-handler=\"Console\"", settings);
        Assert.Contains("name=\"consoleUrl\"", settings);
    }
}
