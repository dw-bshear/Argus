using Argus.Web.Data;
using Argus.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace Argus.Web.Services;

public interface IArgusRepository
{
    IReadOnlyList<WanLocationRecord> GetLocations();
    IReadOnlyList<ManagedNodeRecord> GetNodes();
    Task UpsertSolarWindsNodeAsync(SolarWindsNode node, CancellationToken cancellationToken = default);
    Task<int> CreateLocationAsync(string name, string description, decimal latitude, decimal longitude, CancellationToken cancellationToken = default);
    Task AssignNodeToLocationAsync(int solarWindsNodeId, int locationId, CancellationToken cancellationToken = default);
    Task UpdateNodeAnnotationAsync(int solarWindsNodeId, string? friendlyName, string? notes, CancellationToken cancellationToken = default);
}

public sealed record ManagedNodeRecord(
    SolarWindsNode Node,
    string? LocationName,
    decimal? Latitude = null,
    decimal? Longitude = null,
    string? Notes = null);

public sealed record WanLocationRecord(
    string Name,
    string Description,
    decimal Latitude,
    decimal Longitude,
    IReadOnlyList<SolarWindsNode> Nodes,
    int Id = 0);

public sealed class EfArgusRepository : IArgusRepository
{
    private readonly ArgusDbContext _db;

    public EfArgusRepository(ArgusDbContext db)
    {
        _db = db;
    }

    public IReadOnlyList<WanLocationRecord> GetLocations()
    {
        var annotations = _db.NodeAnnotations.AsNoTracking().ToDictionary(annotation => annotation.SolarWindsNodeId);

        return _db.Locations
            .AsNoTracking()
            .Where(location => location.IsActive)
            .Include(location => location.Assignments)
            .ThenInclude(assignment => assignment.Node)
            .OrderBy(location => location.SortOrder)
            .ThenBy(location => location.Name)
            .AsEnumerable()
            .Select(location => new WanLocationRecord(
                location.Name,
                location.Description,
                location.Latitude,
                location.Longitude,
                location.Assignments
                    .OrderBy(assignment => assignment.Node.Caption)
                    .Select(assignment => ToDomainNode(assignment.Node, annotations.GetValueOrDefault(assignment.SolarWindsNodeId)))
                    .ToArray(), location.Id))
            .ToArray();
    }

    public IReadOnlyList<ManagedNodeRecord> GetNodes()
    {
        var annotations = _db.NodeAnnotations.AsNoTracking().ToDictionary(annotation => annotation.SolarWindsNodeId);
        var assignments = _db.NodeLocationAssignments
            .AsNoTracking()
            .Include(assignment => assignment.Location)
            .ToDictionary(assignment => assignment.SolarWindsNodeId);

        return _db.SolarWindsNodes
            .AsNoTracking()
            .OrderBy(node => node.Caption)
            .AsEnumerable()
            .Select(node =>
            {
                assignments.TryGetValue(node.SolarWindsNodeId, out var assignment);
                if (assignment?.Location.IsActive == false) assignment = null;
                annotations.TryGetValue(node.SolarWindsNodeId, out var annotation);
                return new ManagedNodeRecord(
                    ToDomainNode(node, annotation),
                    assignment?.Location.Name,
                    assignment?.Location.Latitude,
                    assignment?.Location.Longitude,
                    annotation?.Notes);
            })
            .ToArray();
    }

    public async Task UpsertSolarWindsNodeAsync(SolarWindsNode node, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);

        var entity = await _db.SolarWindsNodes.FindAsync([node.SolarWindsNodeId], cancellationToken);
        if (entity is null)
        {
            entity = new SolarWindsNodeEntity { SolarWindsNodeId = node.SolarWindsNodeId };
            _db.SolarWindsNodes.Add(entity);
        }

        entity.Caption = node.Caption.Trim();
        entity.IpAddress = node.IpAddress.Trim();
        entity.Status = node.Status;
        entity.Vendor = node.Vendor;
        entity.MachineType = node.MachineType;
        entity.LastPolledUtc = node.LastPolledUtc;
        entity.LastImportedUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> CreateLocationAsync(string name, string description, decimal latitude, decimal longitude, CancellationToken cancellationToken = default)
    {
        var normalizedName = string.IsNullOrWhiteSpace(name)
            ? throw new ArgumentException("A location name is required.", nameof(name))
            : name.Trim();

        var existing = await _db.Locations.SingleOrDefaultAsync(location => location.Name == normalizedName, cancellationToken);
        if (existing is not null)
        {
            existing.Description = description.Trim();
            existing.Latitude = latitude;
            existing.Longitude = longitude;
            existing.IsActive = true;
            await _db.SaveChangesAsync(cancellationToken);
            return existing.Id;
        }

        var entity = new ArgusLocationEntity
        {
            Name = normalizedName,
            Description = description.Trim(),
            Latitude = latitude,
            Longitude = longitude,
            SortOrder = await _db.Locations.CountAsync(cancellationToken) + 1
        };

        _db.Locations.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return entity.Id;
    }

    public async Task AssignNodeToLocationAsync(int solarWindsNodeId, int locationId, CancellationToken cancellationToken = default)
    {
        if (!await _db.SolarWindsNodes.AnyAsync(node => node.SolarWindsNodeId == solarWindsNodeId, cancellationToken))
        {
            throw new InvalidOperationException($"SolarWinds node {solarWindsNodeId} has not been imported.");
        }

        if (!await _db.Locations.AnyAsync(location => location.Id == locationId, cancellationToken))
        {
            throw new InvalidOperationException($"Argus location {locationId} does not exist.");
        }

        var assignment = await _db.NodeLocationAssignments.SingleOrDefaultAsync(item => item.SolarWindsNodeId == solarWindsNodeId, cancellationToken);
        if (assignment is null)
        {
            _db.NodeLocationAssignments.Add(new NodeLocationAssignmentEntity
            {
                SolarWindsNodeId = solarWindsNodeId,
                LocationId = locationId,
                AssignmentMethod = "Manual",
                AssignedUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            assignment.LocationId = locationId;
            assignment.AssignmentMethod = "Manual";
            assignment.AssignedUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateNodeAnnotationAsync(int solarWindsNodeId, string? friendlyName, string? notes, CancellationToken cancellationToken = default)
    {
        if (!await _db.SolarWindsNodes.AnyAsync(node => node.SolarWindsNodeId == solarWindsNodeId, cancellationToken))
        {
            throw new InvalidOperationException($"SolarWinds node {solarWindsNodeId} has not been imported.");
        }

        var annotation = await _db.NodeAnnotations.SingleOrDefaultAsync(item => item.SolarWindsNodeId == solarWindsNodeId, cancellationToken);
        if (annotation is null)
        {
            annotation = new NodeAnnotationEntity { SolarWindsNodeId = solarWindsNodeId };
            _db.NodeAnnotations.Add(annotation);
        }

        annotation.FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? null : friendlyName.Trim();
        annotation.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        annotation.UpdatedUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
    }

    private static SolarWindsNode ToDomainNode(SolarWindsNodeEntity entity, NodeAnnotationEntity? annotation) =>
        new(entity.SolarWindsNodeId, entity.Caption, entity.IpAddress, entity.Status)
        {
            FriendlyName = annotation?.FriendlyName,
            Vendor = entity.Vendor,
            MachineType = entity.MachineType,
            LastPolledUtc = entity.LastPolledUtc
        };
}

public sealed class DemoArgusRepository : IArgusRepository
{
    private readonly IReadOnlyList<WanLocationRecord> _locations;
    private readonly IReadOnlyList<ManagedNodeRecord> _nodes;

    public DemoArgusRepository()
    {
        _locations = new[]
        {
            new WanLocationRecord(
                "Norfolk",
                "Primary coastal WAN site",
                36.8508m,
                -76.2859m,
                new[]
                {
                    new SolarWindsNode(1001, "NOR-SW-CORE-01", "10.10.1.10", NodeStatus.Up) { FriendlyName = "Norfolk Core Switch" },
                    new SolarWindsNode(1002, "NOR-WAN-RTR-01", "10.10.1.1", NodeStatus.Up) { FriendlyName = "Norfolk WAN Router" },
                    new SolarWindsNode(1003, "NOR-FW-PAIR-A", "10.10.1.2", NodeStatus.Up) { FriendlyName = "Norfolk Firewall A" }
                }),
            new WanLocationRecord(
                "Atlanta",
                "Regional office with one down access switch",
                33.7490m,
                -84.3880m,
                new[]
                {
                    new SolarWindsNode(2001, "ATL-SW-CORE-01", "10.20.1.10", NodeStatus.Up) { FriendlyName = "Atlanta Core Switch" },
                    new SolarWindsNode(2002, "ATL-SW-ACCESS-02", "10.20.1.12", NodeStatus.Down) { FriendlyName = "Atlanta Access Switch 2" },
                    new SolarWindsNode(2003, "ATL-WAN-RTR-01", "10.20.1.1", NodeStatus.Up) { FriendlyName = "Atlanta WAN Router" }
                }),
            new WanLocationRecord(
                "Dallas",
                "WAN site currently unavailable in demo data",
                32.7767m,
                -96.7970m,
                new[]
                {
                    new SolarWindsNode(3001, "DAL-SW-CORE-01", "10.30.1.10", NodeStatus.Down) { FriendlyName = "Dallas Core Switch" },
                    new SolarWindsNode(3002, "DAL-WAN-RTR-01", "10.30.1.1", NodeStatus.Down) { FriendlyName = "Dallas WAN Router" }
                })
        };

        _nodes = _locations
            .SelectMany(location => location.Nodes.Select(node => new ManagedNodeRecord(node, location.Name, location.Latitude, location.Longitude)))
            .Concat(new[]
            {
                new ManagedNodeRecord(new SolarWindsNode(9001, "UNASSIGNED-SW-01", "10.99.1.10", NodeStatus.Up), null),
                new ManagedNodeRecord(new SolarWindsNode(9002, "LAB-WAN-RTR-01", "10.99.1.1", NodeStatus.Unknown), null)
            })
            .ToArray();
    }

    public IReadOnlyList<WanLocationRecord> GetLocations() => _locations;
    public IReadOnlyList<ManagedNodeRecord> GetNodes() => _nodes;
    public Task UpsertSolarWindsNodeAsync(SolarWindsNode node, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<int> CreateLocationAsync(string name, string description, decimal latitude, decimal longitude, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task AssignNodeToLocationAsync(int solarWindsNodeId, int locationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task UpdateNodeAnnotationAsync(int solarWindsNodeId, string? friendlyName, string? notes, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed record DashboardLocationCard(
    string Name,
    string Description,
    LocationHealth Health,
    string StatusText,
    int TotalNodeCount,
    int UpNodeCount,
    int DownNodeCount,
    decimal Latitude,
    decimal Longitude);

public sealed record ArgusDashboard(IReadOnlyList<DashboardLocationCard> Locations)
{
    public static ArgusDashboard Build(IArgusRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var cards = repository.GetLocations()
            .Select(location =>
            {
                var wanLocation = new WanLocation(location.Name);
                foreach (var node in location.Nodes)
                {
                    wanLocation.WithNode(node);
                }

                var summary = LocationHealthCalculator.Summarize(wanLocation);
                return new DashboardLocationCard(
                    location.Name,
                    location.Description,
                    summary.Health,
                    summary.TotalNodeCount == 0 ? "No assignments" : $"{summary.UpNodeCount} of {summary.TotalNodeCount} up",
                    summary.TotalNodeCount,
                    summary.UpNodeCount,
                    summary.DownNodeCount,
                    location.Latitude,
                    location.Longitude);
            })
            .OrderBy(card => card.Name)
            .ToArray();

        return new ArgusDashboard(cards);
    }
}

public sealed record LocationManagerWorkQueue(
    int TotalNodeCount,
    int AssignedNodeCount,
    int UnassignedNodeCount)
{
    public static LocationManagerWorkQueue Build(IArgusRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var nodes = repository.GetNodes();
        var assigned = nodes.Count(node => !string.IsNullOrWhiteSpace(node.LocationName));
        return new LocationManagerWorkQueue(nodes.Count, assigned, nodes.Count - assigned);
    }
}
