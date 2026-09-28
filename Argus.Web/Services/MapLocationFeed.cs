using Argus.Web.Domain;

namespace Argus.Web.Services;

public sealed record MapLocationFeed(IReadOnlyList<MapLocationMarker> Locations)
{
    public static MapLocationFeed Build(IArgusRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var markers = repository.GetLocations()
            .Where(location => HasUsableCoordinates(location.Latitude, location.Longitude))
            .Select(location =>
            {
                var wanLocation = new WanLocation(location.Name);
                foreach (var node in location.Nodes)
                {
                    wanLocation.WithNode(node);
                }

                var summary = LocationHealthCalculator.Summarize(wanLocation);
                var downNodeNames = location.Nodes
                    .Where(node => node.CountsAsDown)
                    .Select(node => node.DisplayName)
                    .OrderBy(name => name)
                    .ToArray();

                return new MapLocationMarker(
                    location.Name,
                    location.Description,
                    summary.Health,
                    summary.StatusText,
                    location.Latitude,
                    location.Longitude,
                    summary.TotalNodeCount,
                    summary.UpNodeCount,
                    summary.DownNodeCount,
                    downNodeNames);
            })
            .OrderBy(marker => marker.Name)
            .ToArray();

        return new MapLocationFeed(markers);
    }

    private static bool HasUsableCoordinates(decimal latitude, decimal longitude) =>
        latitude is >= -90m and <= 90m &&
        longitude is >= -180m and <= 180m &&
        (latitude != 0m || longitude != 0m);
}

public sealed record MapLocationMarker(
    string Name,
    string Description,
    LocationHealth Health,
    string StatusText,
    decimal Latitude,
    decimal Longitude,
    int TotalNodes,
    int UpNodes,
    int DownNodes,
    IReadOnlyList<string> DownNodeNames);

public static class MapClusterHealth
{
    public static LocationHealth RollUp(IEnumerable<LocationHealth> healthStates)
    {
        var states = healthStates.ToArray();
        if (states.Length == 0)
        {
            return LocationHealth.Unknown;
        }

        if (states.Contains(LocationHealth.Red))
        {
            return LocationHealth.Red;
        }

        if (states.Contains(LocationHealth.Yellow))
        {
            return LocationHealth.Yellow;
        }

        if (states.All(state => state == LocationHealth.Green))
        {
            return LocationHealth.Green;
        }

        return LocationHealth.Unknown;
    }
}
