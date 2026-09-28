using Argus.Web.Domain;
using Argus.Web.Services;

namespace Argus.Tests;

public class ArgusMapTests
{
    [Fact]
    public void Map_feed_returns_location_markers_with_rollup_counts_and_down_nodes()
    {
        IArgusRepository repository = new DemoArgusRepository();

        var feed = MapLocationFeed.Build(repository);

        var atlanta = Assert.Single(feed.Locations, location => location.Name == "Atlanta");
        Assert.Equal(LocationHealth.Yellow, atlanta.Health);
        Assert.Equal("2 of 3 nodes up", atlanta.StatusText);
        Assert.Equal(3, atlanta.TotalNodes);
        Assert.Equal(2, atlanta.UpNodes);
        Assert.Equal(1, atlanta.DownNodes);
        Assert.Contains("Atlanta Access Switch 2", atlanta.DownNodeNames);
        Assert.Equal(33.7490m, atlanta.Latitude);
        Assert.Equal(-84.3880m, atlanta.Longitude);
    }

    [Fact]
    public void Map_feed_excludes_locations_without_valid_coordinates()
    {
        var repository = new CoordinateTestRepository();

        var feed = MapLocationFeed.Build(repository);

        Assert.DoesNotContain(feed.Locations, location => location.Name == "Missing Coordinates");
        Assert.Contains(feed.Locations, location => location.Name == "Valid Site");
    }

    [Fact]
    public void Cluster_health_uses_worst_location_state()
    {
        Assert.Equal(LocationHealth.Red, MapClusterHealth.RollUp(new[] { LocationHealth.Green, LocationHealth.Red }));
        Assert.Equal(LocationHealth.Yellow, MapClusterHealth.RollUp(new[] { LocationHealth.Green, LocationHealth.Yellow }));
        Assert.Equal(LocationHealth.Green, MapClusterHealth.RollUp(new[] { LocationHealth.Green, LocationHealth.Green }));
        Assert.Equal(LocationHealth.Unknown, MapClusterHealth.RollUp(Array.Empty<LocationHealth>()));
    }

    private sealed class CoordinateTestRepository : IArgusRepository
    {
        public IReadOnlyList<WanLocationRecord> GetLocations() => new[]
        {
            new WanLocationRecord("Valid Site", "Has coordinates", 10m, 20m, new[]
            {
                new SolarWindsNode(1, "VALID-SW-01", "10.0.0.1", NodeStatus.Up)
            }),
            new WanLocationRecord("Missing Coordinates", "Should be excluded", 0m, 0m, new[]
            {
                new SolarWindsNode(2, "MISSING-SW-01", "10.0.0.2", NodeStatus.Up)
            })
        };

        public IReadOnlyList<ManagedNodeRecord> GetNodes() => Array.Empty<ManagedNodeRecord>();
        public Task UpsertSolarWindsNodeAsync(SolarWindsNode node, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> CreateLocationAsync(string name, string description, decimal latitude, decimal longitude, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task AssignNodeToLocationAsync(int solarWindsNodeId, int locationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateNodeAnnotationAsync(int solarWindsNodeId, string? friendlyName, string? notes, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
