using Argus.Web.Domain;

namespace Argus.Web.Services;

public interface IArgusRepository
{
    IReadOnlyList<WanLocationRecord> GetLocations();
    IReadOnlyList<ManagedNodeRecord> GetNodes();
}

public sealed record ManagedNodeRecord(
    SolarWindsNode Node,
    string? LocationName,
    decimal? Latitude = null,
    decimal? Longitude = null);

public sealed record WanLocationRecord(
    string Name,
    string Description,
    decimal Latitude,
    decimal Longitude,
    IReadOnlyList<SolarWindsNode> Nodes);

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
                    summary.StatusText,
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
