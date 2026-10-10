using Argus.Web.Data;
using Argus.Web.Domain;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;
namespace Argus.Tests;
[Collection("SQLLab")]
public class SqlLabTests
{
    [SqlLabFact] public async Task Dedicated_SQL_roundtrip_survives_context_restart()
    {
        var file = Environment.GetEnvironmentVariable("ARGUS_SQL_TEST_CONFIG");
        var connection = await File.ReadAllTextAsync(file!);
        var options = new DbContextOptionsBuilder<ArgusDbContext>().UseSqlServer(connection.Trim()).Options;
        await using (var db = new ArgusDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            await ArgusDbSeeder.SeedAsync(db);
            await ArgusDbSeeder.SeedDemoDataAsync(db);
            if (!await db.Users.AnyAsync()) db.Users.Add(new ArgusUserEntity { UserKey = @"EXAMPLE\lab-viewer", DisplayName = "SQL Lab Viewer", RoleId = 1 });
            if (!await db.SyncRuns.AnyAsync()) db.SyncRuns.Add(new SyncRunEntity { Status = "LabVerified", ImportedNodeCount = 10, FinishedUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        await using var restarted = new ArgusDbContext(options);
        Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", restarted.Database.ProviderName);
        Assert.Equal(3, await restarted.Roles.CountAsync());
        Assert.Equal(5, await restarted.Settings.CountAsync());
        Assert.Equal(10, await restarted.SolarWindsNodes.CountAsync());
        Assert.Equal(3, await restarted.Locations.CountAsync());
        Assert.Equal(8, await restarted.NodeLocationAssignments.CountAsync());
        Assert.Equal(8, await restarted.NodeAnnotations.CountAsync());
        Assert.True(await restarted.Users.AnyAsync());
        Assert.True(await restarted.SyncRuns.AnyAsync());
        Assert.Equal(2, LocationManagerWorkQueue.Build(new EfArgusRepository(restarted)).UnassignedNodeCount);
    }
}
