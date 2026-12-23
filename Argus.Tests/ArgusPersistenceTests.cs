using Argus.Web.Data;
using Argus.Web.Domain;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class ArgusPersistenceTests
{
    [Fact]
    public async Task Database_seeding_creates_roles_and_default_settings()
    {
        await using var db = CreateContext();

        await ArgusDbSeeder.SeedAsync(db);

        Assert.Equal(3, await db.Roles.CountAsync());
        Assert.Contains(await db.Roles.ToListAsync(), role => role.Name == "View" && role.CanManageLocations == false);
        Assert.Contains(await db.Roles.ToListAsync(), role => role.Name == "User" && role.CanManageLocations);
        Assert.NotNull(await db.Settings.SingleOrDefaultAsync(setting => setting.Key == ArgusSettingKeys.MapInitialZoom));
        Assert.Equal("3", (await db.Settings.SingleAsync(setting => setting.Key == ArgusSettingKeys.MapInitialZoom)).Value);
        Assert.Equal("8", (await db.Settings.SingleAsync(setting => setting.Key == ArgusSettingKeys.MapMaximumZoom)).Value);
    }

    [Fact]
    public async Task Repository_preserves_argus_annotations_when_solarwinds_node_is_refreshed()
    {
        await using var db = CreateContext();
        await ArgusDbSeeder.SeedAsync(db);
        var repository = new EfArgusRepository(db);

        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(101, "ATL-SW-01", "10.20.1.10", NodeStatus.Up)
        {
            Vendor = "Cisco",
            MachineType = "Catalyst"
        });
        var locationId = await repository.CreateLocationAsync("Atlanta", "Regional office", 33.7490m, -84.3880m);
        await repository.AssignNodeToLocationAsync(101, locationId);
        await repository.UpdateNodeAnnotationAsync(101, "Atlanta Core Switch", "User-friendly name owned by Argus");

        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(101, "ATL-SW-CORE-RENAMED", "10.20.1.10", NodeStatus.Down)
        {
            Vendor = "Cisco",
            MachineType = "Catalyst 9300"
        });

        var node = Assert.Single(repository.GetNodes(), item => item.Node.SolarWindsNodeId == 101);
        Assert.Equal("Atlanta Core Switch", node.Node.FriendlyName);
        Assert.Equal("Atlanta Core Switch", node.Node.DisplayName);
        Assert.Equal("ATL-SW-CORE-RENAMED", node.Node.Caption);
        Assert.Equal(NodeStatus.Down, node.Node.Status);
        Assert.Equal("Atlanta", node.LocationName);
    }

    [Fact]
    public async Task Repository_returns_location_rollups_from_persisted_assignments()
    {
        await using var db = CreateContext();
        await ArgusDbSeeder.SeedAsync(db);
        var repository = new EfArgusRepository(db);

        var locationId = await repository.CreateLocationAsync("Dallas", "WAN site", 32.7767m, -96.7970m);
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(201, "DAL-SW-01", "10.30.1.10", NodeStatus.Down));
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(202, "DAL-RTR-01", "10.30.1.1", NodeStatus.Down));
        await repository.AssignNodeToLocationAsync(201, locationId);
        await repository.AssignNodeToLocationAsync(202, locationId);

        var dashboard = ArgusDashboard.Build(repository);

        var dallas = Assert.Single(dashboard.Locations, card => card.Name == "Dallas");
        Assert.Equal(LocationHealth.Red, dallas.Health);
        Assert.Equal("0 of 2 up", dallas.StatusText);
    }

    [Theory]
    [InlineData(12, 10, "10 of 12 up")]
    [InlineData(1, 1, "1 of 1 up")]
    [InlineData(1, 0, "0 of 1 up")]
    [InlineData(0, 0, "No assignments")]
    public async Task Dashboard_location_counts_omit_technical_node_terminology(int total, int up, string expected)
    {
        await using var db = CreateContext();
        var repository = new EfArgusRepository(db);
        var locationId = await repository.CreateLocationAsync("Test site", "", 10m, 20m);
        for (var id = 1; id <= total; id++)
        {
            await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(id, $"TEST-{id}", $"10.0.0.{id}", id <= up ? NodeStatus.Up : NodeStatus.Down));
            await repository.AssignNodeToLocationAsync(id, locationId);
        }

        var card = Assert.Single(ArgusDashboard.Build(repository).Locations);
        Assert.Equal(expected, card.StatusText);
        Assert.Equal(total, card.TotalNodeCount);
        Assert.Equal(up, card.UpNodeCount);
    }

    [Fact]
    public async Task Repository_work_queue_counts_unassigned_persisted_nodes()
    {
        await using var db = CreateContext();
        await ArgusDbSeeder.SeedAsync(db);
        var repository = new EfArgusRepository(db);

        var locationId = await repository.CreateLocationAsync("Norfolk", "Primary site", 36.8508m, -76.2859m);
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(301, "NOR-SW-01", "10.10.1.10", NodeStatus.Up));
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(302, "UNASSIGNED-SW-01", "10.99.1.10", NodeStatus.Up));
        await repository.AssignNodeToLocationAsync(301, locationId);

        var queue = LocationManagerWorkQueue.Build(repository);

        Assert.Equal(2, queue.TotalNodeCount);
        Assert.Equal(1, queue.AssignedNodeCount);
        Assert.Equal(1, queue.UnassignedNodeCount);
    }

    private static ArgusDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ArgusDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new ArgusDbContext(options);
    }
}
