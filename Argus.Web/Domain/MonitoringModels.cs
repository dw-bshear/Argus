namespace Argus.Web.Domain;

public enum NodeStatus
{
    Unknown = 0,
    Up = 1,
    Down = 2,
    Warning = 3,
    Unmanaged = 4
}

public enum LocationHealth
{
    Unknown = 0,
    Green = 1,
    Yellow = 2,
    Red = 3
}

public enum ArgusRole
{
    Viewer = 0,
    LocationManager = 1,
    Administrator = 2
}

public static class ArgusRoleExtensions
{
    public static bool CanManageLocations(this ArgusRole role) =>
        role is ArgusRole.LocationManager or ArgusRole.Administrator;
}

public sealed record SolarWindsNode(
    int SolarWindsNodeId,
    string Caption,
    string IpAddress,
    NodeStatus Status)
{
    public string? FriendlyName { get; init; }
    public string? Vendor { get; init; }
    public string? MachineType { get; init; }
    public DateTimeOffset? LastPolledUtc { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(FriendlyName)
        ? Caption
        : FriendlyName.Trim();

    public bool CountsAsUp => Status is NodeStatus.Up or NodeStatus.Warning;
    public bool CountsAsDown => Status is NodeStatus.Down;
}

public sealed class WanLocation
{
    private readonly List<SolarWindsNode> _nodes = new();

    public WanLocation(string name)
    {
        Name = string.IsNullOrWhiteSpace(name)
            ? throw new ArgumentException("A location name is required.", nameof(name))
            : name.Trim();
    }

    public string Name { get; }
    public string? Description { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public IReadOnlyList<SolarWindsNode> Nodes => _nodes;

    public WanLocation WithNode(SolarWindsNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _nodes.Add(node);
        return this;
    }
}

public sealed record LocationHealthSummary(
    LocationHealth Health,
    int UpNodeCount,
    int DownNodeCount,
    int TotalNodeCount,
    string StatusText);

public static class LocationHealthCalculator
{
    public static LocationHealthSummary Summarize(WanLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);

        var total = location.Nodes.Count;
        if (total == 0)
        {
            return new LocationHealthSummary(LocationHealth.Unknown, 0, 0, 0, "No assigned nodes");
        }

        var up = location.Nodes.Count(node => node.CountsAsUp);
        var down = location.Nodes.Count(node => node.CountsAsDown);
        var health = up switch
        {
            0 when down == 0 => LocationHealth.Unknown,
            0 when down == total => LocationHealth.Red,
            var count when count == total => LocationHealth.Green,
            _ => LocationHealth.Yellow
        };

        return new LocationHealthSummary(health, up, down, total, $"{up} of {total} nodes up");
    }
}

public static class MapDefaults
{
    public const int MinimumZoom = 3;
    public const int InitialZoom = 3;
    public const int MaximumZoom = 8;
    public const int LocationFocusZoom = 8;
}
