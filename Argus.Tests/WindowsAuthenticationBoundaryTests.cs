using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Argus.Tests;

public class WindowsAuthenticationBoundaryTests
{
    private sealed class Lookup : IWindowsGroupLookup { public ResolvedWindowsGroup Resolve(string value) => throw new NotSupportedException(); }
    private sealed class Reader(WindowsAccountToken? token) : IWindowsTokenReader
    {
        public int Calls;
        public Task<WindowsAccountToken?> ReadAsync(HttpContext context) { Calls++; return Task.FromResult(token); }
    }
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    [Fact] public async Task Raw_windows_claims_and_forwarded_headers_never_become_an_argus_session()
    {
        using var db = Db(); var context = new DefaultHttpContext();
        context.Request.Headers["X-Remote-User"] = "EXAMPLE\\admin";
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("argus:admitted", "true"), new Claim(ClaimTypes.Role, "Administrator")], "Windows"));
        var reader = new Reader(null);
        var middleware = new WindowsAuthenticationMiddleware(_ => Task.CompletedTask);
        await middleware.InvokeAsync(context, new() { Enabled = true }, reader, new(db, new(db, new Lookup())));
        Assert.False(context.User.Identity!.IsAuthenticated); Assert.Equal(1, reader.Calls); Assert.Empty(db.Users);
    }
    [Fact] public async Task Unmapped_native_token_returns_uncacheable_denial_without_login_loop()
    {
        using var db = Db(); var context = new DefaultHttpContext(); context.Response.Body = new MemoryStream();
        var called = false; var middleware = new WindowsAuthenticationMiddleware(_ => { called = true; return Task.CompletedTask; });
        await middleware.InvokeAsync(context, new() { Enabled = true }, new Reader(new("S-1-5-21-1-2-3-4000", @"EXAMPLE\alice", _ => false)), new(db, new(db, new Lookup())));
        Assert.Equal(403, context.Response.StatusCode); Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.False(called); Assert.Equal(0, context.Response.Headers.Location.Count); Assert.Empty(db.Users);
    }
    [Theory] [InlineData("/LocalLogin")] [InlineData("/SignedOut")]
    public async Task Recovery_and_signed_out_routes_do_not_trigger_windows_authentication(string path)
    {
        using var db = Db(); var context = new DefaultHttpContext(); context.Request.Path = path;
        var reader = new Reader(null); var called = false;
        await new WindowsAuthenticationMiddleware(_ => { called = true; return Task.CompletedTask; })
            .InvokeAsync(context, new() { Enabled = true }, reader, new(db, new(db, new Lookup())));
        Assert.True(called); Assert.Equal(0, reader.Calls);
    }

    [Fact] public async Task Windows_logout_retains_the_native_identity_for_authorization_and_antiforgery()
    {
        using var db = Db();
        const string group = "S-1-5-21-1-2-3-1000";
        db.Settings.Add(new() { Key = WindowsGroupMappingService.Prefix + group, Value = System.Text.Json.JsonSerializer.Serialize(new WindowsGroupMapping(group, @"EXAMPLE\Readers", 1)) });
        await db.SaveChangesAsync();
        var context = new DefaultHttpContext(); context.Request.Path = "/Logout";
        var reader = new Reader(new("S-1-5-21-1-2-3-4000", @"EXAMPLE\alice", sid => sid == group));
        await new WindowsAuthenticationMiddleware(_ => Task.CompletedTask)
            .InvokeAsync(context, new() { Enabled = true }, reader, new(db, new(db, new Lookup())));
        Assert.True(context.User.HasClaim("argus:admitted", "true"));
        Assert.Equal("ArgusWindows", context.User.Identity!.AuthenticationType);
    }

    [Fact] public async Task Recovery_link_preserves_an_iis_subapplication_path()
    {
        using var db = Db(); var context = new DefaultHttpContext();
        context.Request.PathBase = "/Argus"; context.Response.Body = new MemoryStream();
        await new WindowsAuthenticationMiddleware(_ => Task.CompletedTask)
            .InvokeAsync(context, new() { Enabled = true }, new Reader(new("S-1-5-21-1-2-3-4000", @"EXAMPLE\alice", _ => false)), new(db, new(db, new Lookup())));
        context.Response.Body.Position = 0;
        Assert.Contains("href=\"/Argus/LocalLogin\"", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }
}
