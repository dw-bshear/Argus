using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;
public class BootstrapSecurityTests
{
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static AccountService Service(ArgusDbContext db) => new(db, new PasswordHasher<ArgusUserEntity>());
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Fresh_production_bootstrap_rejects_missing_provisioned_password(string? password)
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).BootstrapAsync(password!));
        Assert.Contains("Authentication:InitialAdminPassword", error.Message);
        Assert.DoesNotContain("outside Development", error.Message);
        Assert.Empty(await db.Users.ToListAsync());
    }
    [Fact]
    public async Task Existing_admin_without_startup_configuration_is_preserved()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db);
        await service.BootstrapAsync("provisioned-password-5678");
        var admin = await db.Users.SingleAsync();
        admin.IsActive = false; admin.Source = "Directory"; await db.SaveChangesAsync();
        var hash = admin.PasswordHash; var stamp = admin.SecurityStamp;
        await service.BootstrapAsync(null!);
        Assert.Single(await db.Users.ToListAsync()); Assert.Equal(hash, admin.PasswordHash);
        Assert.Equal(stamp, admin.SecurityStamp); Assert.False(admin.IsActive); Assert.Equal("Directory", admin.Source);
    }
    [Fact]
    public async Task Explicit_production_password_creates_usable_admin()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db);
        await service.BootstrapAsync("provisioned-password-5678");
        Assert.NotNull(await service.LoginAsync("admin", "provisioned-password-5678"));
        Assert.Null(await service.LoginAsync("admin", "password1234"));
    }
    [Fact]
    public void Host_has_no_shared_initial_password_in_any_environment()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var host = File.ReadAllText(Path.Combine(root, "Argus.Web/Program.cs"));
        Assert.DoesNotContain("password1234", host);
        Assert.Contains("initializeDatabase ? InitialAdminPasswordPrompt.Read() : null", host);
    }
    [Theory]
    [InlineData(null)]
    [InlineData("replacement-provisioned-password-5678")]
    public async Task Repeated_bootstrap_preserves_existing_local_credentials(string? configuredPassword)
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db);
        await service.BootstrapAsync("original-provisioned-password-5678");
        var admin = await db.Users.SingleAsync(); var hash = admin.PasswordHash; var stamp = admin.SecurityStamp;
        await service.BootstrapAsync(configuredPassword, () => throw new Exception("Must not prompt"));
        db.ChangeTracker.Clear();
        admin = await db.Users.SingleAsync();
        Assert.Equal(hash, admin.PasswordHash); Assert.Equal(stamp, admin.SecurityStamp);
        Assert.NotNull(await service.LoginAsync("admin", "original-provisioned-password-5678"));
        Assert.Null(await service.LoginAsync("admin", "replacement-provisioned-password-5678"));
    }
}
