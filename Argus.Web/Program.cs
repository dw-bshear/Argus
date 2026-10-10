using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Server.IISIntegration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/AccessDenied");
    options.Conventions.AllowAnonymousToPage("/Error");
});
if (builder.Environment.IsDevelopment())
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/AccessDenied";
    });
else
    builder.Services.AddAuthentication(IISDefaults.AuthenticationScheme);
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = builder.Environment.IsDevelopment()
        ? new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()
        : new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("argus:admitted", "true").Build();
    options.AddPolicy(ArgusPolicies.AdministratorOnly, policy => policy.RequireRole("Administrator"));
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var connectionFile = builder.Configuration.GetConnectionString("DefaultConnectionFile");
if (!string.IsNullOrWhiteSpace(connectionFile)) connectionString = (await File.ReadAllTextAsync(connectionFile)).Trim();
var usingSqlServer = !string.IsNullOrWhiteSpace(connectionString);
if (!usingSqlServer && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Production requires a SQL Server connection string.");

builder.Services.AddDbContext<ArgusDbContext>(options =>
{
    if (usingSqlServer)
    {
        options.UseSqlServer(connectionString);
    }
    else
    {
        options.UseInMemoryDatabase("ArgusDevelopment");
    }
});
builder.Services.AddScoped<IArgusRepository, EfArgusRepository>();
builder.Services.AddScoped<LocationManagementService>();
builder.Services.AddScoped<StoredIdentityResolver>();
var swisOptions = builder.Configuration.GetSection("SolarWinds").Get<SwisOptions>() ?? new SwisOptions();
builder.Services.AddSingleton(swisOptions);
builder.Services.AddSingleton(SolarWindsSyncGate.Shared);
builder.Services.AddHttpClient<SwisClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = 16 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = swisOptions.UseDefaultCredentials, AllowAutoRedirect = false });
builder.Services.AddScoped<SolarWindsSyncService>();
builder.Services.AddHostedService<SolarWindsPollingService>();
builder.Services.AddScoped<IMapTileImportService, MapTileImportService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
    var schemaArgument = Array.IndexOf(args, "--write-schema");
    if (schemaArgument >= 0)
    {
        if (!usingSqlServer || schemaArgument + 1 >= args.Length) throw new ArgumentException("SQL provider and schema output path are required.");
        await File.WriteAllTextAsync(args[schemaArgument + 1], db.Database.GenerateCreateScript());
        return;
    }
    var initializeDatabase = args.Contains("--initialize-database", StringComparer.Ordinal);
    if (!usingSqlServer || initializeDatabase || (app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Database:Initialize")))
        await db.Database.EnsureCreatedAsync();
    await ArgusDbSeeder.SeedAsync(db);
    if (app.Environment.IsDevelopment() && (!usingSqlServer || builder.Configuration.GetValue<bool>("Demo:SeedData")))
    {
        await ArgusDbSeeder.SeedDemoDataAsync(db);
    }
    if (initializeDatabase) return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseRouting();
app.UseAuthentication();
if (!app.Environment.IsDevelopment())
    app.Use(async (context, next) =>
    {
        context.User = await context.RequestServices.GetRequiredService<StoredIdentityResolver>().ResolveAsync(context.User);
        await next(context);
    });
app.UseAuthorization();
// Runtime-imported offline map tiles are intentionally not part of the
// build-time static asset manifest, so serve wwwroot files from disk too.
app.UseStaticFiles();
app.MapStaticAssets().AllowAnonymous();
app.MapGet("/api/map/locations", (IArgusRepository repository) => Results.Ok(MapLocationFeed.Build(repository)))
    .WithName("GetMapLocations");
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
