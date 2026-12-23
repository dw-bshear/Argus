using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Server.IIS;
using Microsoft.AspNetCore.Server.IISIntegration;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/LocalLogin");
    options.Conventions.AllowAnonymousToPage("/SignedOut");
    options.Conventions.AllowAnonymousToPage("/AccessDenied");
    options.Conventions.AllowAnonymousToPage("/Error");
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/Login"; options.AccessDeniedPath = "/AccessDenied";
    options.Cookie.Name = "Argus.Session.v2"; options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8); options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = async context =>
    {
        var resolved = await context.HttpContext.RequestServices.GetRequiredService<StoredIdentityResolver>().ResolveAsync(context.Principal!);
        if (resolved.Identity?.IsAuthenticated != true) { context.RejectPrincipal(); await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); }
        else context.ReplacePrincipal(resolved);
    };
});
var keyPath = builder.Configuration["Authentication:KeyRingPath"];
if (string.IsNullOrWhiteSpace(keyPath) && !builder.Environment.IsDevelopment()) throw new InvalidOperationException("Production requires Authentication:KeyRingPath outside the publish directory.");
if (string.IsNullOrWhiteSpace(keyPath)) keyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Argus", "keys");
keyPath = KeyRingPathGuard.Validate(keyPath, builder.Environment.ContentRootPath);
if (!OperatingSystem.IsWindows()) Directory.CreateDirectory(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
else Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection().SetApplicationName("Argus").PersistKeysToFileSystem(new DirectoryInfo(keyPath));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("argus:admitted", "true").Build();
    options.AddPolicy(ArgusPolicies.AdministratorOnly, policy => policy.RequireAuthenticatedUser().RequireClaim("argus:admitted", "true").RequireRole("Administrator"));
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

string? writableConnectionFile = null;
if (!string.IsNullOrWhiteSpace(connectionFile))
{
    try
    {
        var file = Path.GetFullPath(connectionFile);
        var directory = KeyRingPathGuard.Validate(Path.GetDirectoryName(file)!, builder.Environment.ContentRootPath);
        if (new FileInfo(file).LinkTarget is null) writableConnectionFile = Path.Combine(directory, Path.GetFileName(file));
    }
    catch (ArgumentException) { /* Existing host configuration still works; Settings saving stays disabled. */ }
}
builder.Services.AddSingleton(new DatabaseConnectionRuntime(connectionString, writableConnectionFile,
    builder.Configuration.GetSection("Database:ApprovedServers").Get<string[]>() ?? []));
builder.Services.AddScoped<IDatabaseConnectionProbe, DatabaseConnectionProbe>();
builder.Services.AddScoped<DatabaseConnectionSettingsService>();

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
builder.Services.AddScoped<MonitoringViewService>();
builder.Services.AddScoped<IArgusRepository, EfArgusRepository>();
builder.Services.AddScoped<LocationManagementService>();
builder.Services.AddScoped<StoredIdentityResolver>();
builder.Services.AddScoped<IPasswordHasher<ArgusUserEntity>, PasswordHasher<ArgusUserEntity>>();
builder.Services.AddScoped<AccountService>();
builder.Services.Configure<IISServerOptions>(options => options.AutomaticAuthentication = false);
builder.Services.Configure<IISOptions>(options => options.AutomaticAuthentication = false);
builder.Services.AddSingleton(new WindowsAuthenticationOptions { Enabled = builder.Configuration.GetValue<bool?>("Authentication:WindowsEnabled") ?? OperatingSystem.IsWindows() });
builder.Services.AddSingleton<IWindowsGroupLookup, NativeWindowsGroupLookup>();
builder.Services.AddScoped<IWindowsTokenReader, NativeWindowsTokenReader>();
builder.Services.AddScoped<WindowsGroupMappingService>();
builder.Services.AddScoped<WindowsSignInService>();
var swisOptions = builder.Configuration.GetSection("SolarWinds").Get<SwisOptions>() ?? new SwisOptions();
builder.Services.AddSingleton(swisOptions);
builder.Services.AddSingleton(SolarWindsSyncGate.Shared);
builder.Services.AddHttpClient<SwisClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = 16 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = swisOptions.UseDefaultCredentials, AllowAutoRedirect = false });
builder.Services.AddScoped<SolarWindsSyncService>();
builder.Services.AddScoped<SolarWindsConsoleLinks>();
builder.Services.AddHostedService<SolarWindsPollingService>();
builder.Services.AddScoped<IMapTileImportService, MapTileImportService>();
var mapStorage = builder.Configuration["MapData:StoragePath"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Argus", "maps");
// Reuse the existing ancestor/symlink-aware external-storage guard.
mapStorage = KeyRingPathGuard.Validate(mapStorage, builder.Environment.ContentRootPath);
var mapUploadLimit = builder.Configuration.GetValue<long?>("MapData:MaximumUploadBytes") ?? 512L * 1024 * 1024;
builder.Services.AddSingleton(new PmTilesStore(mapStorage, mapUploadLimit));
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.MultipartBodyLengthLimit = mapUploadLimit + 1024 * 1024);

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
    var initialPasswordFile = builder.Configuration["Authentication:InitialAdminPasswordFile"];
    var initialPassword = string.IsNullOrWhiteSpace(initialPasswordFile)
        ? builder.Configuration["Authentication:InitialAdminPassword"] ?? (!initializeDatabase && app.Environment.IsDevelopment() ? "password1234" : null)
        : (await File.ReadAllTextAsync(initialPasswordFile)).TrimEnd('\r', '\n');
    await scope.ServiceProvider.GetRequiredService<AccountService>().BootstrapAsync(initialPassword,
        () => initializeDatabase ? InitialAdminPasswordPrompt.Read() : null);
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
app.UseMiddleware<WindowsAuthenticationMiddleware>();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseAuthorization();
// Runtime-imported offline map tiles are intentionally not part of the
// build-time static asset manifest, so serve wwwroot files from disk too.
app.UseStaticFiles();
app.MapStaticAssets().AllowAnonymous();
app.MapGet("/api/map/locations", (IArgusRepository repository, MonitoringViewService views, HttpContext context, string? view) =>
{
    try
    {
        var selected = ViewSelection.Select(context, views, "Map", view);
        return (IResult)Results.Ok(MapLocationFeed.Build(views.Scope(repository, selected)));
    }
    catch (UnauthorizedAccessException) { return Results.Forbid(); }
})
    .WithName("GetMapLocations");
app.MapGet("/api/map/source", (PmTilesStore store) => store.Active is { } archive
    ? (IResult)Results.Ok(archive) : Results.Text("null", "application/json"));
app.MapMethods("/map-data/{id}.pmtiles", new[] { "GET", "HEAD" }, (string id, PmTilesStore store, HttpContext context) =>
{
    var path = store.ArchivePath(id);
    if (path is null) return (IResult)Results.NotFound();
    context.Response.Headers.XContentTypeOptions = "nosniff";
    return Results.File(path, "application/vnd.pmtiles", enableRangeProcessing: true,
        entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + id + "\""));
});
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
