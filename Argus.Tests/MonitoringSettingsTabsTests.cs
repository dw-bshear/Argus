using Argus.Web.Data;
using Argus.Web.Pages.Admin;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Argus.Tests;

public class MonitoringSettingsTabsTests
{
    private static ArgusDbContext Db()
    {
        var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new() { Id = 1, UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, Source = "Local", IsActive = true });
        db.SaveChanges();
        return db;
    }

    private static SettingsModel Model(ArgusDbContext db) => new(db, null!)
    {
        PageContext = new PageContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "1"), new(ClaimTypes.Role, "Administrator")], "fixture"))
            }
        }
    };

    [Fact]
    public void Banners_stay_in_general_and_each_view_kind_has_its_own_tab()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web/Pages/Admin"));
        var shell = File.ReadAllText(Path.Combine(root, "Settings.cshtml"));
        foreach (var tab in new[] { "general", "dashboards", "maps", "integration", "users" })
            Assert.Contains($"id=\"settings-tab-{tab}\" data-settings-tab=\"settings-{tab}\"", shell);
        var general = shell[shell.IndexOf("id=\"settings-general\"")..shell.IndexOf("id=\"settings-dashboards\"")];
        Assert.Contains("_Banners", general);
        Assert.DoesNotContain("_MonitoringViews", general);
        var dashboards = shell[shell.IndexOf("id=\"settings-dashboards\"")..shell.IndexOf("id=\"settings-maps\"")];
        Assert.Contains("_MonitoringViews", dashboards);
        Assert.Contains("\"Dashboard\"", dashboards);
        var maps = shell[shell.IndexOf("id=\"settings-maps\"")..shell.IndexOf("id=\"settings-integration\"")];
        Assert.Contains("_MonitoringViews", maps);
        Assert.Contains("\"Map\"", maps);
        var views = File.ReadAllText(Path.Combine(root, "_MonitoringViews.cshtml"));
        Assert.DoesNotContain("SaveBanner", views);
        Assert.DoesNotContain("Dashboards, maps and banners", views);
    }

    [Fact]
    public void View_tabs_do_not_expose_login_default_settings()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web/Pages/Admin/_MonitoringViews.cshtml"));
        var markup = File.ReadAllText(path);
        Assert.DoesNotContain("Login defaults", markup);
        Assert.DoesNotContain("SaveViewRules", markup);
        Assert.DoesNotContain("ruleGroups", markup);
        Assert.DoesNotContain("ruleViews", markup);
        Assert.DoesNotContain("priorities", markup);
        Assert.DoesNotContain("login defaults", markup);
        Assert.Contains("SaveMonitoring", markup);
        Assert.Contains("name=\"groupSids\"", markup);
    }

    [Fact]
    public void Dashboard_location_selection_has_a_conditional_checkbox_picker()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web/Pages/Admin/_MonitoringViews.cshtml"));
        var markup = File.ReadAllText(path);
        Assert.Contains("data-location-form", markup);
        Assert.Contains("data-location-picker", markup);
        Assert.Contains("hidden=\"@view.AllLocations\"", markup);
        Assert.Contains("type=\"checkbox\" name=\"locationIds\"", markup);
        Assert.Contains("checked=\"@view.LocationIds.Contains(location.Id)\"", markup);
        Assert.Contains("if (kind == \"Dashboard\")", markup);
    }

    [Theory]
    [InlineData("Dashboard", "settings-dashboards")]
    [InlineData("Map", "settings-maps")]
    public async Task Create_success_returns_to_its_view_kind_tab(string kind, string panel)
    {
        using var db = Db();
        var result = await Model(db).OnPostSaveMonitoringAsync(0, null, kind, "Operations", false, false, null, null, "inherit", false, null, null, null, default);
        Assert.Equal(panel, Assert.IsType<RedirectToPageResult>(result).Fragment);
    }

    [Theory]
    [InlineData("Dashboard", "settings-dashboards")]
    [InlineData("Map", "settings-maps")]
    public async Task Failed_create_keeps_its_view_kind_tab_selected(string kind, string panel)
    {
        using var db = Db();
        var model = Model(db);
        Assert.IsType<PageResult>(await model.OnPostSaveMonitoringAsync(0, null, kind, "", false, false, null, null, "inherit", false, null, null, null, default));
        Assert.Equal(panel, model.ActiveSection);
        Assert.Empty(db.Settings);
    }

    [Theory]
    [InlineData("default-dashboard", "Map", "settings-dashboards")]
    [InlineData("default-map", "Dashboard", "settings-maps")]
    public async Task Edit_binder_errors_use_the_persisted_view_kind_not_the_posted_kind(string id, string postedKind, string panel)
    {
        using var db = Db();
        var model = Model(db);
        model.ModelState.AddModelError("revision", "Invalid number");
        Assert.IsType<PageResult>(await model.OnPostSaveMonitoringAsync(0, id, postedKind, "Updated", false, false, null, null, "inherit", false, null, null, null, default));
        Assert.Equal(panel, model.ActiveSection);
        Assert.Empty(db.Settings);
    }

    [Theory]
    [InlineData("default-dashboard", "Dashboard", "settings-dashboards")]
    [InlineData("default-map", "Map", "settings-maps")]
    public async Task Delete_and_default_rule_errors_keep_the_relevant_tab(string id, string kind, string panel)
    {
        using var db = Db();
        var model = Model(db);
        Assert.IsType<PageResult>(await model.OnPostDeleteMonitoringAsync(0, id, default));
        Assert.Equal(panel, model.ActiveSection);
        model = Model(db);
        Assert.IsType<PageResult>(await model.OnPostSaveViewRulesAsync(0, kind, null, null, null, default));
        Assert.Equal(panel, model.ActiveSection);
    }

    [Fact]
    public async Task Banner_save_returns_to_general()
    {
        using var db = Db();
        var result = await Model(db).OnPostSaveBannerAsync(0, false, "", "blue", "white", default);
        Assert.Equal("settings-general", Assert.IsType<RedirectToPageResult>(result).Fragment);
    }
}
