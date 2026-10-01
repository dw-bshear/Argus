using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/AccessDenied";
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(ArgusPolicies.AdministratorOnly, policy => policy.RequireRole("Administrator"));
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var usingSqlServer = !string.IsNullOrWhiteSpace(connectionString);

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
builder.Services.AddScoped<IMapTileImportService, MapTileImportService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
    await db.Database.EnsureCreatedAsync();
    await ArgusDbSeeder.SeedAsync(db);
    if (!usingSqlServer)
    {
        await ArgusDbSeeder.SeedDemoDataAsync(db);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
// Runtime-imported offline map tiles are intentionally not part of the
// build-time static asset manifest, so serve wwwroot files from disk too.
app.UseStaticFiles();
app.MapStaticAssets();
app.MapGet("/api/map/locations", (IArgusRepository repository) => Results.Ok(MapLocationFeed.Build(repository)))
    .WithName("GetMapLocations");
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
