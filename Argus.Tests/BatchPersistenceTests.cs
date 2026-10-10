using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
namespace Argus.Tests;
public class BatchPersistenceTests
{
    [Fact] public void Upstream_and_reference_keys_are_not_database_generated()
    {
        using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer("Server=localhost;Database=Argus;Integrated Security=True").Options);
        Assert.Equal(ValueGenerated.Never, db.Model.FindEntityType(typeof(SolarWindsNodeEntity))!.FindProperty("SolarWindsNodeId")!.ValueGenerated);
        Assert.Equal(ValueGenerated.Never, db.Model.FindEntityType(typeof(ArgusRoleEntity))!.FindProperty("Id")!.ValueGenerated);
    }
    [Fact] public async Task Seeding_preserves_custom_settings_and_roles()
    {
        await using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await ArgusDbSeeder.SeedAsync(db);
        (await db.Settings.FirstAsync()).Value = "custom";
        await db.SaveChangesAsync();
        await ArgusDbSeeder.SeedAsync(db);
        Assert.Contains(await db.Settings.ToListAsync(), x => x.Value == "custom");
        Assert.Equal(3, await db.Roles.CountAsync());
    }
    [Fact] public void Production_requires_SQL_and_explicit_schema_setup()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var source = File.ReadAllText(Path.Combine(root, "Argus.Web/Program.cs"));
        Assert.Contains("Database:Initialize", source);
        Assert.Contains("Demo:SeedData", source);
        Assert.Contains("Production requires", source);
    }
}
