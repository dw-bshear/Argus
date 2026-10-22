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
        db.Users.AddRange(User("z-match", 2, "Directory", false), User("z-other-role", 1, "Directory", false), User("z-other-source", 2, "Local", false), User("z-other-status", 2, "Directory", true));
        db.SaveChanges();
        var model = Model(db); Filter(model, "UserRole", "2"); Filter(model, "UserSource", "Directory"); Filter(model, "UserStatus", "Disabled");
        model.OnGet();
        Assert.Equal("z-match", Assert.Single(model.Users).Username);
        model.Q = "missing"; model.OnGet(); Assert.Empty(model.Users);
        model.Q = " Z-MATCH "; model.OnGet(); Assert.Single(model.Users);
    }

    [Theory]
    [InlineData("Active", "ready")]
    [InlineData("Disabled", "blocked,off")]
    public void Status_filters_match_effective_status_including_directory_unavailability(string status, string names)
    {
        using var db = Db(); db.Users.AddRange(User("ready"), User("off", active: false), User("blocked", source: "Directory", unavailable: true)); db.SaveChanges();
        var model = Model(db); Filter(model, "UserStatus", status); model.OnGet();
        Assert.Equal(names.Split(','), model.Users.Select(u => u.Username));
    }

    [Fact] public void Search_includes_email_without_matching_edit_actions()
    {
        using var db = Db(); db.Users.Add(User("alice")); db.SaveChanges(); var model = Model(db);
        model.Q = "alice@example.test"; model.OnGet(); Assert.Single(model.Users);
        model.Q = "Reset password"; model.OnGet(); Assert.Empty(model.Users);
    }

    [Fact] public async Task Directory_validation_returns_general_panel_without_writing()
    {
        using var db = Db(); var model = Model(db); model.ModelState.AddModelError("config.Port", "invalid");
        Assert.IsType<PageResult>(await model.OnPostDirectoryAsync(new(), null));
        Assert.Equal("settings-general", model.ActiveSection); Assert.Empty(db.Settings);
    }

    private sealed class NoNetworkDirectory : ILdapClient
    {
        public Task<DirectorySnapshot> SearchAsync(DirectoryConfiguration config, string secret, CancellationToken ct = default) => throw new InvalidOperationException("private LDAP diagnostic");
        public Task<bool> AuthenticateAsync(DirectoryConfiguration config, string secret, ArgusUserEntity user, string password, CancellationToken ct = default) => throw new InvalidOperationException("Unexpected authentication");
    }

    [Fact] public async Task Directory_save_and_test_return_general_with_sanitized_notice()
    {
        using var db = Db(); var admin = User("admin", 3); db.Users.Add(admin); await db.SaveChangesAsync();
        var directory = new DirectoryService(db, new NoNetworkDirectory(), new EphemeralDataProtectionProvider(), new DirectoryRuntimeOptions());
        var model = new SettingsModel(db, null!, directory: directory) { PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = AccountService.Principal(admin) } } };
        var config = new DirectoryConfiguration { Host = "dc.example.test", BaseDn = "dc=example,dc=test", BindDn = "cn=read,dc=example,dc=test" };
        Assert.Equal("settings-general", Assert.IsType<RedirectToPageResult>(await model.OnPostDirectoryAsync(config, "ephemeral-bind-password")).Fragment);
        Assert.Equal("settings-general", Assert.IsType<RedirectToPageResult>(await model.OnPostTestDirectoryAsync(default)).Fragment);
        Assert.Contains("failed", model.Notice); Assert.DoesNotContain("private LDAP diagnostic", model.Notice); Assert.DoesNotContain("ephemeral-bind-password", model.Notice);
        Assert.Single(db.Users);
    }

    [Fact] public async Task Directory_test_binding_errors_stay_in_general()
    {
        using var db = Db(); var model = Model(db); model.ModelState.AddModelError("config.Port", "invalid");
        Assert.IsType<PageResult>(await model.OnPostTestDirectoryAsync(default)); Assert.Equal("settings-general", model.ActiveSection);
    }

    [Fact] public async Task Create_validation_reopens_form_without_retaining_password()
    {
        using var db = Db(); var model = Model(db); model.ModelState.AddModelError("roleId", "invalid");
        Assert.IsType<PageResult>(await model.OnPostCreateUserAsync("user", "User", null, 0, "must-not-render"));
        Assert.Equal(true, typeof(SettingsModel).GetProperty("ShowCreateUser")?.GetValue(model));
        Assert.Equal("settings-users", model.ActiveSection); Assert.Empty(db.Users);
        Assert.DoesNotContain("must-not-render", string.Join(" ", model.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
    }

    [Fact] public void Directory_is_nested_in_general_without_a_standalone_tab_or_panel()
    {
        var shell = Read("Pages/Admin/Settings.cshtml");
        Assert.DoesNotContain("settings-tab-directory", shell);
        Assert.True(shell.IndexOf("id=\"settings-general\"") < shell.IndexOf("name=\"_DirectorySettings\""));
        Assert.DoesNotContain("data-settings-panel", Read("Pages/Admin/_DirectorySettings.cshtml"));
        Assert.Contains("\"settings-general\"", Read("Pages/Admin/Settings.cshtml.cs"));
    }

    [Fact] public void Create_button_and_visible_access_note_precede_the_search_and_table()
    {
        var users = Read("Pages/Admin/_UserManagement.cshtml");
        Assert.Contains("aria-controls=\"create-local-user\"", users);
        Assert.Contains("aria-expanded=", users); Assert.Contains("Model.ShowCreateUser", users);
        Assert.DoesNotContain("<summary>Create local user", users); Assert.DoesNotContain("<summary>Access levels", users);
        Assert.True(users.IndexOf("Access levels") < users.IndexOf("class=\"user-search\""));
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
}
