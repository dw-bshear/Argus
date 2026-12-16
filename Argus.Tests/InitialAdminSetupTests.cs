using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class InitialAdminSetupTests
{
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static AccountService Service(ArgusDbContext db) => new(db, new PasswordHasher<ArgusUserEntity>(), new NoDirectory());
    private sealed class NoDirectory : IDirectoryAuthenticator
    {
        public Task<bool> AuthenticateAsync(ArgusUserEntity user, string password, CancellationToken ct = default) => Task.FromResult(false);
    }

    [Fact]
    public async Task Fresh_setup_prompts_and_creates_password_backed_admin()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db);
        var prompts = 0;
        await Service(db).BootstrapAsync(null, () => { prompts++; return "installer-chosen-password"; });
        var admin = await db.Users.SingleAsync();
        Assert.Equal(1, prompts); Assert.Equal("admin", admin.UserKey); Assert.Equal(3, admin.RoleId);
        Assert.NotEqual("installer-chosen-password", admin.PasswordHash);
        Assert.NotNull(await Service(db).LoginAsync("admin", "installer-chosen-password"));
    }

    [Fact]
    public async Task Repeated_setup_never_prompts_or_changes_existing_admin()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var service = Service(db);
        await service.BootstrapAsync("original-password-123");
        var admin = await db.Users.SingleAsync();
        admin.IsActive = false; await db.SaveChangesAsync();
        var hash = admin.PasswordHash; var stamp = admin.SecurityStamp;
        await service.BootstrapAsync(null, () => throw new Exception("Must not prompt"));
        Assert.Single(await db.Users.ToListAsync()); Assert.Equal(hash, admin.PasswordHash);
        Assert.Equal(stamp, admin.SecurityStamp); Assert.False(admin.IsActive);
    }

    [Fact]
    public async Task Configured_password_does_not_prompt()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db);
        await Service(db).BootstrapAsync("configured-password-123", () => throw new Exception("Must not prompt"));
        Assert.NotNull(await Service(db).LoginAsync("admin", "configured-password-123"));
    }

    private static (string Password, string Output) Prompt(string keys, bool redirected = false)
    {
        var input = new Queue<char>(keys); var output = new System.Text.StringBuilder();
        var password = InitialAdminPasswordPrompt.Read(
            () => { var c = input.Dequeue(); return new ConsoleKeyInfo(c, c == '\r' ? ConsoleKey.Enter : c == '\b' ? ConsoleKey.Backspace : ConsoleKey.A, false, false, false); },
            text => output.Append(text), redirected);
        return (password, output.ToString());
    }

    [Fact]
    public void Prompt_confirms_password_without_echoing_secret()
    {
        var result = Prompt("installer-password-123\rinstaller-password-123\r");
        Assert.Equal("installer-password-123", result.Password);
        Assert.Contains("Initial administrator password", result.Output);
        Assert.Contains("Confirm password", result.Output);
        Assert.DoesNotContain(result.Password, result.Output);
    }

    [Theory]
    [InlineData("first-password-123\rdifferent-password-123\r", "do not match")]
    [InlineData("short\rshort\r", "12 and 1024")]
    [InlineData("            \r            \r", "12 and 1024")]
    public void Prompt_rejects_invalid_or_mismatched_password_and_allows_retry(string rejected, string message)
    {
        var result = Prompt(rejected + "accepted-password-123\raccepted-password-123\r");
        Assert.Equal("accepted-password-123", result.Password);
        Assert.Contains(message, result.Output);
        Assert.DoesNotContain("accepted-password-123", result.Output);
    }

    [Fact]
    public void Prompt_supports_backspace()
    {
        Assert.Equal("installer-password-123", Prompt("installer-password-12X\b3\rinstaller-password-123\r").Password);
    }

    [Fact]
    public void Prompt_accepts_maximum_length_but_does_not_truncate_overlong_input()
    {
        var maximum = new string('x', 1024);
        Assert.Equal(maximum, Prompt(maximum + "\r" + maximum + "\r").Password);
        var result = Prompt(maximum + "x\r" + maximum + "x\raccepted-password-123\raccepted-password-123\r");
        Assert.Equal("accepted-password-123", result.Password);
        Assert.Contains("12 and 1024", result.Output);
    }

    [Fact]
    public async Task Cancelled_prompt_creates_no_account()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Service(db).BootstrapAsync(null,
            () => InitialAdminPasswordPrompt.Read(() => new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, false, false, false), _ => { }, false)));
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Fact]
    public void Redirected_setup_fails_without_reading_password_from_stdin()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Prompt("", true));
        Assert.Contains("InitialAdminPasswordFile", error.Message);
    }

    [Fact]
    public void Setup_host_uses_prompt_only_for_database_initialization()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var host = File.ReadAllText(Path.Combine(root, "Argus.Web/Program.cs"));
        Assert.Contains("initializeDatabase ? InitialAdminPasswordPrompt.Read()", host);
        Assert.Contains("!initializeDatabase && app.Environment.IsDevelopment()", host);
    }
}
