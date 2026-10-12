using System.Security.Claims;
using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;
public class CredentialAccessTests
{
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static AccountService Service(ArgusDbContext db) => new(db, new PasswordHasher<ArgusUserEntity>(), new NoDirectory());
    private sealed class NoDirectory : IDirectoryAuthenticator { public Task<bool> AuthenticateAsync(ArgusUserEntity user, string password, CancellationToken ct = default) => Task.FromResult(false); }
    [Fact] public async Task Bootstrap_hashes_once_and_preserves_changed_password_and_disabled_state()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db);
        await service.BootstrapAsync("password1234"); var admin = await db.Users.SingleAsync();
        Assert.NotEqual("password1234", admin.PasswordHash);
        Assert.Equal(3, admin.RoleId); Assert.NotNull(await service.LoginAsync(" ADMIN ", "password1234"));
        await service.ChangePasswordAsync(admin.Id, "password1234", "changedpassword5678");
        admin.IsActive = false; await db.SaveChangesAsync(); await service.BootstrapAsync("password1234");
        Assert.False(admin.IsActive); Assert.Null(await service.LoginAsync("admin", "password1234"));
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<ArgusUserEntity>().VerifyHashedPassword(admin, admin.PasswordHash!, "changedpassword5678"));
    }
    [Fact] public void Whitespace_passwords_cannot_create_an_unusable_local_account()
    {
        Assert.Throws<ArgumentException>(() => AccountService.ValidatePassword(new string(' ', 12)));
    }
    [Fact] public async Task Login_denies_wrong_unknown_blank_disabled_and_locks_after_five_failures()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234");
        Assert.Null(await service.LoginAsync("missing", "password1234")); Assert.Null(await service.LoginAsync("admin", ""));
        for (var i = 0; i < 5; i++) Assert.Null(await service.LoginAsync("admin", "bad"));
        Assert.Null(await service.LoginAsync("admin", "password1234")); Assert.True((await db.Users.SingleAsync()).LockoutUntilUtc > DateTimeOffset.UtcNow);
    }
    [Fact] public async Task User_edits_revoke_stamp_and_protect_self_and_last_admin_and_directory_passwords()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234"); var admin = await db.Users.SingleAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => service.EditAsync(admin.Id, admin.Id, "Admin", null, 1, false));
        var id = await service.CreateLocalAsync(admin.Id, "alice", "Alice", null, 2, "alicepassword1234");
        var user = await db.Users.FindAsync(id); var stamp = user!.SecurityStamp;
        await service.EditAsync(admin.Id, id, "Alice", null, 1, false); Assert.NotEqual(stamp, user.SecurityStamp);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateLocalAsync(admin.Id, " ALICE ", "Another", null, 1, "password1234"));
        user.Source = "Directory"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => service.ResetPasswordAsync(admin.Id, id, "password1234"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateLocalAsync(id, "b", "b", null, 1, "password1234"));
    }
    [Fact] public async Task Cookie_requires_id_stamp_and_current_active_role()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234"); var admin = await db.Users.SingleAsync();
        var cookie = AccountService.Principal(admin); var resolver = new StoredIdentityResolver(db);
        Assert.True((await resolver.ResolveAsync(cookie)).IsInRole("Administrator"));
        admin.RoleId = 1; await db.SaveChangesAsync(); Assert.True((await resolver.ResolveAsync(cookie)).IsInRole("View"));
        admin.SecurityStamp = Guid.NewGuid().ToString("N"); await db.SaveChangesAsync(); Assert.False((await resolver.ResolveAsync(cookie)).Identity!.IsAuthenticated);
        var demo = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "Demo Administrator"), new Claim(ClaimTypes.Role, "Administrator") }, "Cookies"));
        Assert.False((await resolver.ResolveAsync(demo)).Identity!.IsAuthenticated);
    }
    [Fact] public void Login_is_standalone_without_role_picker_and_navigation_is_permission_gated()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var login = File.ReadAllText(Path.Combine(root, "Pages/Login.cshtml"));
        Assert.Contains("_LoginLayout", login); Assert.Contains("Username", login); Assert.Contains("type=\"password\"", login); Assert.DoesNotContain("asp-for=\"Role\"", login);
        var layout = File.ReadAllText(Path.Combine(root, "Pages/Shared/_Layout.cshtml")); Assert.Contains("User.IsInRole(\"Administrator\")", layout);
        var standalone = File.ReadAllText(Path.Combine(root, "Pages/Shared/_LoginLayout.cshtml")); Assert.DoesNotContain("<nav", standalone); Assert.DoesNotContain("Identity", standalone); Assert.DoesNotContain("/Admin", standalone);
    }
    [Fact] public void Keyring_cannot_live_in_the_publish_tree_or_source_repository()
    {
        var root = Path.Combine(Path.GetTempPath(), "argus-keyring-test-" + Guid.NewGuid()); Directory.CreateDirectory(Path.Combine(root, "repo", ".git"));
        try {
            var content = Path.Combine(root, "repo", "Argus.Web");
            Assert.Throws<ArgumentException>(() => KeyRingPathGuard.Validate(Path.Combine(content, "wwwroot", "keys"), content));
            Assert.Throws<ArgumentException>(() => KeyRingPathGuard.Validate(Path.Combine(root, "repo", "keys"), content));
            Assert.Equal(Path.Combine(root, "keys"), KeyRingPathGuard.Validate(Path.Combine(root, "keys"), content));
        } finally { Directory.Delete(root, true); }
    }
    [Fact] public void Login_and_user_management_styles_use_the_existing_light_dark_palette()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var login = File.ReadAllText(Path.Combine(root, "wwwroot/css/login.css"));
        Assert.Contains("var(--surface-strong)", login); Assert.Contains("var(--text)", login); Assert.Contains("color-scheme:dark", login);
        var settings = File.ReadAllText(Path.Combine(root, "wwwroot/css/settings-access.css"));
        Assert.DoesNotContain("var(--border)", settings); Assert.DoesNotContain("var(--accent)", settings);
        Assert.Contains("overflow-x:auto", settings);
    }
    [Fact] public async Task Last_local_recovery_admin_cannot_be_disabled_by_a_directory_admin()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234");
        var admin = await db.Users.SingleAsync(); var id = await service.CreateLocalAsync(admin.Id, "directory-admin", "Directory admin", null, 3, "password1234");
        var directory = (await db.Users.FindAsync(id))!; directory.Source = "Directory"; directory.PasswordHash = null; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => service.EditAsync(id, admin.Id, "Administrator", null, 3, false));
    }
    [Fact] public async Task Settings_invalid_model_binding_cannot_disable_an_active_user()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234");
        var admin = await db.Users.SingleAsync(); var id = await service.CreateLocalAsync(admin.Id, "binding-user", "Binding user", null, 1, "password1234");
        var model = new Argus.Web.Pages.Admin.SettingsModel(db, null!, service) { PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = AccountService.Principal(admin) } } };
        model.ModelState.AddModelError("active", "Invalid boolean binding");
        Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(await model.OnPostEditUserAsync(id, "Binding user", null, 1, false));
        Assert.True((await db.Users.FindAsync(id))!.IsActive);
        Assert.Equal("settings-users", model.ActiveSection);
    }
    [Fact] public async Task Malformed_stored_hash_denies_with_no_authentication_exception()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db); await service.BootstrapAsync("password1234");
        (await db.Users.SingleAsync()).PasswordHash = "not a password hash"; await db.SaveChangesAsync();
        Assert.Null(await service.LoginAsync("admin", "password1234"));
    }
    [Fact] public void Anonymous_pages_use_the_menu_free_layout()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        Assert.Contains("IsAuthenticated", File.ReadAllText(Path.Combine(root, "Pages/_ViewStart.cshtml")));
    }
    [Fact] public async Task Roles_keep_original_ids_with_exact_new_names()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db);
        Assert.Equal(new[] { "View", "User", "Administrator" }, await db.Roles.OrderBy(x => x.Id).Select(x => x.Name).ToArrayAsync());
        Assert.False(LocationManagementService.CanManage(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "LocationManager") }, "Test"))));
        Assert.True(LocationManagementService.CanManage(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "User") }, "Test"))));
    }
}
