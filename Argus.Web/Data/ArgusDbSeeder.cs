using Argus.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace Argus.Web.Data;

public static class ArgusDbSeeder
{
    public static async Task SeedAsync(ArgusDbContext db, CancellationToken cancellationToken = default)
    {
        if (!await db.Roles.AnyAsync(cancellationToken))
        {
            db.Roles.AddRange(
                new ArgusRoleEntity { Id = 1, Name = "View", CanManageLocations = false, CanManageSettings = false },
                new ArgusRoleEntity { Id = 2, Name = "User", CanManageLocations = true, CanManageSettings = false },
                new ArgusRoleEntity { Id = 3, Name = "Administrator", CanManageLocations = true, CanManageSettings = true });
        }

        await UpsertSettingAsync(db, ArgusSettingKeys.MapInitialZoom, MapDefaults.InitialZoom.ToString(), "Initial offline map zoom level.", cancellationToken);
        await UpsertSettingAsync(db, ArgusSettingKeys.MapMaximumZoom, MapDefaults.MaximumZoom.ToString(), "Maximum offline map zoom level.", cancellationToken);
        await UpsertSettingAsync(db, ArgusSettingKeys.MapLocationFocusZoom, MapDefaults.LocationFocusZoom.ToString(), "Zoom level used when focusing a location marker.", cancellationToken);
        await UpsertSettingAsync(db, ArgusSettingKeys.SolarWindsEndpoint, string.Empty, "SolarWinds SWIS/API endpoint.", cancellationToken);
        await UpsertSettingAsync(db, ArgusSettingKeys.SolarWindsWebConsoleUrl, string.Empty, "HTTPS SolarWinds web-console origin for administrator-only node links; blank disables links.", cancellationToken);
        await UpsertSettingAsync(db, ArgusSettingKeys.SolarWindsPollIntervalSeconds, "60", "SolarWinds node-status sync interval in seconds.", cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
    }

    public static async Task SeedDemoDataAsync(ArgusDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.SolarWindsNodes.AnyAsync(cancellationToken))
        {
            return;
        }

        var repository = new Services.EfArgusRepository(db);
        var norfolkId = await repository.CreateLocationAsync("Norfolk", "Primary coastal WAN site", 36.8508m, -76.2859m, cancellationToken);
        var atlantaId = await repository.CreateLocationAsync("Atlanta", "Regional office with one down access switch", 33.7490m, -84.3880m, cancellationToken);
        var dallasId = await repository.CreateLocationAsync("Dallas", "WAN site currently unavailable in demo data", 32.7767m, -96.7970m, cancellationToken);

        await AddDemoNodeAsync(repository, 1001, "NOR-SW-CORE-01", "10.10.1.10", NodeStatus.Up, norfolkId, "Norfolk Core Switch", cancellationToken);
        await AddDemoNodeAsync(repository, 1002, "NOR-WAN-RTR-01", "10.10.1.1", NodeStatus.Up, norfolkId, "Norfolk WAN Router", cancellationToken);
        await AddDemoNodeAsync(repository, 1003, "NOR-FW-PAIR-A", "10.10.1.2", NodeStatus.Up, norfolkId, "Norfolk Firewall A", cancellationToken);
        await AddDemoNodeAsync(repository, 2001, "ATL-SW-CORE-01", "10.20.1.10", NodeStatus.Up, atlantaId, "Atlanta Core Switch", cancellationToken);
        await AddDemoNodeAsync(repository, 2002, "ATL-SW-ACCESS-02", "10.20.1.12", NodeStatus.Down, atlantaId, "Atlanta Access Switch 2", cancellationToken);
        await AddDemoNodeAsync(repository, 2003, "ATL-WAN-RTR-01", "10.20.1.1", NodeStatus.Up, atlantaId, "Atlanta WAN Router", cancellationToken);
        await AddDemoNodeAsync(repository, 3001, "DAL-SW-CORE-01", "10.30.1.10", NodeStatus.Down, dallasId, "Dallas Core Switch", cancellationToken);
        await AddDemoNodeAsync(repository, 3002, "DAL-WAN-RTR-01", "10.30.1.1", NodeStatus.Down, dallasId, "Dallas WAN Router", cancellationToken);
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(9001, "UNASSIGNED-SW-01", "10.99.1.10", NodeStatus.Up), cancellationToken);
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(9002, "LAB-WAN-RTR-01", "10.99.1.1", NodeStatus.Unknown), cancellationToken);
    }

    private static async Task AddDemoNodeAsync(
        Services.EfArgusRepository repository,
        int nodeId,
        string caption,
        string ipAddress,
        NodeStatus status,
        int locationId,
        string friendlyName,
        CancellationToken cancellationToken)
    {
        await repository.UpsertSolarWindsNodeAsync(new SolarWindsNode(nodeId, caption, ipAddress, status), cancellationToken);
        await repository.AssignNodeToLocationAsync(nodeId, locationId, cancellationToken);
        await repository.UpdateNodeAnnotationAsync(nodeId, friendlyName, null, cancellationToken);
    }

    private static async Task UpsertSettingAsync(
        ArgusDbContext db,
        string key,
        string value,
        string description,
        CancellationToken cancellationToken)
    {
        var setting = await db.Settings.SingleOrDefaultAsync(item => item.Key == key, cancellationToken);
        if (setting is null)
        {
            db.Settings.Add(new ArgusSettingEntity { Key = key, Value = value, Description = description });
        }
    }
}
