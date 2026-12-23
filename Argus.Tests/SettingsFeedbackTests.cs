using Argus.Web.Data;
using Argus.Web.Pages.Admin;
using Argus.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Argus.Tests;

public class SettingsFeedbackTests
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static SettingsModel Model(ArgusDbContext db) => new(db, null!) { PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Administrator")], "test")) } } };
    private static void Filter(SettingsModel model, string property, string value)
    {
        var field = typeof(SettingsModel).GetProperty(property);
        Assert.NotNull(field);
        field.SetValue(model, value);
    }
    private static ArgusUserEntity User(string name, int role = 1, string source = "Local", bool active = true, bool unavailable = false) => new() { UserKey = name, NormalizedUsername = name.ToUpperInvariant(), DisplayName = name, Email = name + "@example.test", RoleId = role, Source = source, IsActive = active, DirectoryDisabled = unavailable };

    [Fact] public void Combined_filters_run_before_the_500_account_limit()
    {
        using var db = Db();
        db.Users.AddRange(Enumerable.Range(0, 501).Select(i => User($"a{i:0000}")));
        db.Users.AddRange(User("z-match", 2, "Directory", false), User("z-other-role", 1, "Directory", false), User("z-other-source", 2, "Local", false), User("z-match-enabled", 2, "Directory", true));
        db.SaveChanges();
        var model = Model(db); Filter(model, "UserRole", "2"); Filter(model, "UserSource", "Directory"); Filter(model, "UserStatus", "Disabled");
        model.OnGet();
        Assert.Equal(new[] { "z-match", "z-match-enabled" }, model.Users.Select(u => u.Username));
        model.Q = "missing"; model.OnGet(); Assert.Empty(model.Users);
        model.Q = " Z-MATCH-ENABLED "; model.OnGet(); Assert.Equal("z-match-enabled", Assert.Single(model.Users).Username);
    }

    [Theory]
    [InlineData("Active", "ready,windows-ready")]
    [InlineData("Disabled", "blocked,off")]
    public void Status_filters_match_effective_status_including_directory_unavailability(string status, string names)
    {
        using var db = Db(); db.Users.AddRange(User("ready"), User("windows-ready", source: "Windows"), User("off", active: false), User("blocked", unavailable: true)); db.SaveChanges();
        var model = Model(db); Filter(model, "UserStatus", status); model.OnGet();
        Assert.Equal(names.Split(','), model.Users.Select(u => u.Username));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Retired_directory_accounts_are_disabled_regardless_of_legacy_flags(bool active, bool unavailable)
    {
        using var db = Db();
        db.Users.Add(User("retired", source: "Directory", active: active, unavailable: unavailable));
        db.SaveChanges();
        var model = Model(db);
        foreach (var source in new[] { "", "Directory" })
        {
            model.UserSource = source;
            model.UserStatus = "Active"; model.OnGet(); Assert.Empty(model.Users);
            model.UserStatus = "Disabled"; model.OnGet(); Assert.Equal("retired", Assert.Single(model.Users).Username);
        }
    }

    [Fact] public void Search_includes_email_without_matching_edit_actions()
    {
        using var db = Db(); db.Users.Add(User("alice")); db.SaveChanges(); var model = Model(db);
        model.Q = "alice@example.test"; model.OnGet(); Assert.Single(model.Users);
        model.Q = "Reset password"; model.OnGet(); Assert.Empty(model.Users);
    }

    [Fact] public async Task Group_validation_returns_users_panel_without_writing()
    {
        using var db = Db(); var model = Model(db); model.ModelState.AddModelError("config.Port", "invalid");
        Assert.IsType<PageResult>(await model.OnPostAddWindowsGroupAsync(null, 0, default));
        Assert.Equal("settings-users", model.ActiveSection); Assert.Empty(db.Settings);
    }

    [Fact] public async Task Create_validation_reopens_form_without_retaining_password()
    {
        using var db = Db(); var model = Model(db); model.ModelState.AddModelError("roleId", "invalid");
        Assert.IsType<PageResult>(await model.OnPostCreateUserAsync("user", "User", null, 0, "must-not-render"));
        Assert.Equal(true, typeof(SettingsModel).GetProperty("ShowCreateUser")?.GetValue(model));
        Assert.Equal("settings-users", model.ActiveSection); Assert.Empty(db.Users);
        Assert.DoesNotContain("must-not-render", string.Join(" ", model.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
    }

    [Fact] public void Windows_groups_replace_the_directory_connector()
    {
        var shell = Read("Pages/Admin/Settings.cshtml");
        Assert.DoesNotContain("settings-tab-directory", shell);
        Assert.DoesNotContain("_DirectorySettings", shell);
        Assert.Contains("_WindowsGroups", Read("Pages/Admin/_UserManagement.cshtml"));
        Assert.Contains("\"settings-general\"", Read("Pages/Admin/Settings.cshtml.cs"));
    }

    [Fact] public void Settings_start_with_general_and_group_directory_and_sql_configuration()
    {
        var shell = Read("Pages/Admin/Settings.cshtml");
        Assert.True(shell.IndexOf("id=\"settings-tab-general\"") < shell.IndexOf("id=\"settings-tab-integration\""));
        Assert.True(shell.IndexOf("id=\"settings-tab-integration\"") < shell.IndexOf("id=\"settings-tab-users\""));
        Assert.Contains("ActiveSection { get; private set; } = \"settings-general\"", Read("Pages/Admin/Settings.cshtml.cs"));
        Assert.Contains("Windows authentication", shell);
        var sql = Read("Pages/Admin/_DatabaseSettings.cshtml");
        foreach (var field in new[] { "database.Server", "database.Database", "database.Authentication", "database.Username", "databasePassword" }) Assert.Contains(field, sql);
        Assert.Contains("Test connection", sql); Assert.Contains("Save for restart", sql);
        Assert.DoesNotContain("value=\"@Model.DatabasePassword", sql);
    }

    [Fact] public void Concise_access_summary_precedes_controls_and_optional_help_stays_after_the_table()
    {
        var users = Read("Pages/Admin/_UserManagement.cshtml");
        Assert.Contains("aria-controls=\"create-local-user\"", users);
        Assert.Contains("aria-expanded=", users); Assert.Contains("Model.ShowCreateUser", users);
        Assert.DoesNotContain("<summary>Create local user", users); Assert.DoesNotContain("<summary>Access levels", users);
        Assert.Contains("id=\"settings-users-help\"", users);
        Assert.DoesNotContain("<aside class=\"access-level-note\"", users);
        Assert.True(users.IndexOf("id=\"access-level-summary\"") >= 0);
        Assert.True(users.IndexOf("id=\"access-level-summary\"") < users.IndexOf("Create local user"));
        Assert.True(users.IndexOf("id=\"settings-users-help\"") > users.IndexOf("</table>"));
        Assert.True(users.IndexOf("Create local user") < users.IndexOf("class=\"user-search\""));
        foreach (var filter in new[] { "UserRole", "UserSource", "UserStatus" }) Assert.Contains($"name=\"{filter}\"", users);
        Assert.Contains("asp-fragment=\"settings-users\"", users);
        Assert.Contains("data-user-search", users); Assert.Contains("data-user-role", users); Assert.Contains("data-user-source", users); Assert.Contains("data-user-status", users);
        Assert.DoesNotContain("value=\"@Model.Password", users);
    }

    [Fact] public void Integration_actions_have_separate_groups_with_spacing()
    {
        var shell = Read("Pages/Admin/Settings.cshtml");
        Assert.Contains("integration-group", shell); Assert.Contains("integration-actions", shell);
        var css = Read("wwwroot/css/settings-access.css");
        Assert.Contains(".integration-group", css); Assert.Contains(".integration-actions", css); Assert.Contains("gap:", css);
    }

    [Fact] public async Task Integration_errors_do_not_send_the_user_back_to_the_new_general_default()
    {
        using var db = Db(); var model = Model(db);
        Assert.IsType<PageResult>(await model.OnPostIntegrationAsync("https://example.test/Json/Query", 0));
        Assert.Equal("settings-integration", model.ActiveSection);
    }
}
