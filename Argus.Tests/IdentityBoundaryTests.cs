using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
namespace Argus.Tests;
public class IdentityBoundaryTests
{
    [Fact] public async Task Stored_role_replaces_cookie_role_and_disabled_users_are_denied()
    {
        await using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await ArgusDbSeeder.SeedAsync(db);
        db.Users.Add(new ArgusUserEntity { UserKey = @"EXAMPLE\person", DisplayName = "Person", RoleId = 2 }); await db.SaveChangesAsync();
        var stored = await db.Users.SingleAsync();
        var windows = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, stored.Id.ToString()), new Claim("argus:stamp", stored.SecurityStamp), new Claim(ClaimTypes.Role, "Administrator") }, "Cookies"));
        var resolver = new Argus.Web.Services.StoredIdentityResolver(db);
        var mapped = await resolver.ResolveAsync(windows);
        Assert.True(mapped.IsInRole("User")); Assert.False(mapped.IsInRole("Administrator")); Assert.True(mapped.HasClaim("argus:admitted", "true"));
        (await db.Users.SingleAsync()).IsActive = false; await db.SaveChangesAsync();
        Assert.False((await resolver.ResolveAsync(windows)).HasClaim("argus:admitted", "true"));
        Assert.Equal(1, await db.Users.CountAsync());
    }
    [Fact] public async Task Unknown_and_unauthenticated_identities_cannot_self_provision()
    {
        await using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var resolver = new Argus.Web.Services.StoredIdentityResolver(db);
        var unknown = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, @"EXAMPLE\unknown"), new Claim(ClaimTypes.Role, "Administrator") }, "Windows"));
        Assert.False((await resolver.ResolveAsync(unknown)).IsInRole("Administrator"));
        Assert.False((await resolver.ResolveAsync(new ClaimsPrincipal())).HasClaim("argus:admitted", "true")); Assert.Empty(db.Users);
    }
    [Fact] public void Production_uses_credentials_and_default_deny_not_request_headers()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var source = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.Contains("AddCookie", source); Assert.Contains("FallbackPolicy", source); Assert.Contains("ResolveAsync", source);
        Assert.DoesNotContain("X-Remote-User", source);
        Assert.Contains("LoginAsync", File.ReadAllText(Path.Combine(root, "Pages/LocalLogin.cshtml.cs")));
        Assert.DoesNotContain("DemoLoginEnabled", File.ReadAllText(Path.Combine(root, "Pages/Login.cshtml.cs")));
    }
}
