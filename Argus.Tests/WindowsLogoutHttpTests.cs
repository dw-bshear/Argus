using Argus.Web.Data;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;

namespace Argus.Tests;

public class WindowsLogoutHttpTests
{
    private sealed class Lookup : IWindowsGroupLookup { public ResolvedWindowsGroup Resolve(string input) => throw new NotSupportedException(); }
    private sealed class FixtureReader : IWindowsTokenReader
    {
        public Task<WindowsAccountToken?> ReadAsync(HttpContext context) => Task.FromResult<WindowsAccountToken?>(new("S-1-5-21-1-2-3-2000", @"EXAMPLE\logout-fixture", sid => sid == "S-1-5-21-1-2-3-1000"));
    }
    [Fact]
    public async Task Routed_windows_only_logout_accepts_antiforgery_and_redirects_without_challenge()
    {
        // Actual Kestrel + Razor routing/authorization/antiforgery, synthetic native-token boundary only.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(LogoutModel).Assembly.FullName, EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddRazorPages().AddApplicationPart(typeof(LogoutModel).Assembly);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.Services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("argus:admitted", "true").Build();
            options.AddPolicy(ArgusPolicies.AdministratorOnly, policy => policy.RequireRole("Administrator"));
        });
        var name = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<ArgusDbContext>(options => options.UseInMemoryDatabase(name));
        builder.Services.AddSingleton(new WindowsAuthenticationOptions { Enabled = true });
        builder.Services.AddScoped<IWindowsTokenReader, FixtureReader>();
        builder.Services.AddScoped<IWindowsGroupLookup, Lookup>();
        builder.Services.AddScoped<WindowsGroupMappingService>();
        builder.Services.AddScoped<WindowsSignInService>();
        await using var app = builder.Build();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
            await ArgusDbSeeder.SeedAsync(db);
            db.Settings.Add(new() { Key = WindowsGroupMappingService.Prefix + "S-1-5-21-1-2-3-1000", Value = System.Text.Json.JsonSerializer.Serialize(new WindowsGroupMapping("S-1-5-21-1-2-3-1000", @"EXAMPLE\Readers", 1)) });
            await db.SaveChangesAsync();
        }
        app.UseRouting(); app.UseAuthentication(); app.UseMiddleware<WindowsAuthenticationMiddleware>(); app.UseAuthorization();
        app.MapGet("/fixture-token", (HttpContext context, IAntiforgery antiforgery) => Results.Text(antiforgery.GetAndStoreTokens(context).RequestToken!));
        app.MapRazorPages();
        await app.StartAsync();
        try
        {
            var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { BaseAddress = new Uri(url) };
            var token = await client.GetStringAsync("/fixture-token");
            using var response = await client.PostAsync("/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode); Assert.Equal("/SignedOut", response.Headers.Location?.OriginalString);
            Assert.Empty(response.Headers.WwwAuthenticate);
            using var signedOut = await client.GetAsync("/SignedOut");
            Assert.Equal(HttpStatusCode.OK, signedOut.StatusCode); Assert.Empty(signedOut.Headers.WwwAuthenticate);
            Assert.Contains("Signed out", await signedOut.Content.ReadAsStringAsync());
        }
        finally { await app.StopAsync(); }
    }
}
