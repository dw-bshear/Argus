using Argus.Web.Data;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;
public class AuthReviewRegressionTests
{
    [Fact]
    public void Keyring_rejects_symlinked_parent_with_missing_child()
    {
        if (OperatingSystem.IsWindows()) return; // Creating links requires optional Windows privileges.
        var root = Path.Combine(Path.GetTempPath(), "argus-link-test-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root, "repo", ".git"));
        Directory.CreateSymbolicLink(Path.Combine(root, "alias"), Path.Combine(root, "repo"));
        try {
            Assert.Throws<ArgumentException>(() => KeyRingPathGuard.Validate(Path.Combine(root, "alias", "missing", "keys"), Path.Combine(root, "repo", "app")));
            Assert.Throws<ArgumentException>(() => KeyRingPathGuard.Validate(Path.Combine(root, "repo", "keys"), Path.Combine(root, "alias", "app")));
        } finally { Directory.Delete(Path.Combine(root, "alias")); Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Login_operational_failure_is_generic_and_clears_password()
    {
        using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new() { UserKey = "alice", NormalizedUsername = "ALICE", DisplayName = "Alice", Source = "Directory", RoleId = 1 });
        await db.SaveChangesAsync();
        var model = Model(db, new FailingDirectory(), "secret-password");
        Assert.IsType<PageResult>(await model.OnPostAsync(default));
        Assert.Null(model.Password);
        Assert.Equal("Sign in failed. Check your credentials or try again later.", Assert.Single(model.ModelState[""]!.Errors).ErrorMessage);
    }

    [Fact]
    public async Task Login_database_failure_is_generic()
    {
        var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Dispose();
        var model = Model(db, new FailingDirectory(), "secret-password");
        Assert.IsType<PageResult>(await model.OnPostAsync(default));
        Assert.Null(model.Password);
    }

    [Fact]
    public async Task Login_preserves_request_cancellation_and_clears_password()
    {
        using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var model = Model(db, new FailingDirectory(), "secret-password");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.OnPostAsync(cancellation.Token));
        Assert.Null(model.Password);
    }

    private static LoginModel Model(ArgusDbContext db, IDirectoryAuthenticator directory, string password) => new(new AccountService(db, new PasswordHasher<ArgusUserEntity>(), directory)) {
        Username = "alice", Password = password,
        PageContext = new PageContext { HttpContext = new DefaultHttpContext() }
    };
    private sealed class FailingDirectory : IDirectoryAuthenticator
    {
        public Task<bool> AuthenticateAsync(ArgusUserEntity user, string password, CancellationToken ct = default) => throw new InvalidOperationException("Sensitive operational diagnostic");
    }
}
