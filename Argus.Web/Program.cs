using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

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
app.UseAuthorization();
app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
