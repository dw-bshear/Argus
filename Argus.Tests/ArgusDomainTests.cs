using Argus.Web.Domain;

namespace Argus.Tests;

public class ArgusDomainTests
{
    [Fact]
    public void Location_is_green_when_all_assigned_nodes_are_up()
    {
        var location = new WanLocation("Norfolk")
            .WithNode(new SolarWindsNode(1, "NOR-SW-01", "10.1.0.10", NodeStatus.Up))
            .WithNode(new SolarWindsNode(2, "NOR-RTR-01", "10.1.0.1", NodeStatus.Up));

        var summary = LocationHealthCalculator.Summarize(location);

        Assert.Equal(LocationHealth.Green, summary.Health);
        Assert.Equal("2 of 2 nodes up", summary.StatusText);
    }

    [Fact]
    public void Location_is_yellow_when_some_but_not_all_nodes_are_down()
    {
        var location = new WanLocation("Atlanta")
            .WithNode(new SolarWindsNode(1, "ATL-SW-01", "10.2.0.10", NodeStatus.Up))
            .WithNode(new SolarWindsNode(2, "ATL-SW-02", "10.2.0.11", NodeStatus.Down))
            .WithNode(new SolarWindsNode(3, "ATL-RTR-01", "10.2.0.1", NodeStatus.Up));

        var summary = LocationHealthCalculator.Summarize(location);

        Assert.Equal(LocationHealth.Yellow, summary.Health);
        Assert.Equal(2, summary.UpNodeCount);
        Assert.Equal(3, summary.TotalNodeCount);
    }

    [Fact]
    public void Location_is_red_when_all_assigned_nodes_are_down()
    {
        var location = new WanLocation("Dallas")
            .WithNode(new SolarWindsNode(1, "DAL-SW-01", "10.3.0.10", NodeStatus.Down))
            .WithNode(new SolarWindsNode(2, "DAL-RTR-01", "10.3.0.1", NodeStatus.Down));

        var summary = LocationHealthCalculator.Summarize(location);

        Assert.Equal(LocationHealth.Red, summary.Health);
        Assert.Equal("0 of 2 nodes up", summary.StatusText);
    }

    [Fact]
    public void Location_without_nodes_is_unknown()
    {
        var summary = LocationHealthCalculator.Summarize(new WanLocation("Unassigned"));

        Assert.Equal(LocationHealth.Unknown, summary.Health);
        Assert.Equal("No assigned nodes", summary.StatusText);
    }

    [Fact]
    public void Friendly_name_overrides_solarwinds_caption_for_display()
    {
        var node = new SolarWindsNode(42, "ATL-SW-3750X-02", "10.2.0.12", NodeStatus.Up)
        {
            FriendlyName = "Atlanta Access Switch 2"
        };

        Assert.Equal("Atlanta Access Switch 2", node.DisplayName);
    }

    [Fact]
    public void Solarwinds_caption_is_displayed_when_friendly_name_is_blank()
    {
        var node = new SolarWindsNode(42, "ATL-SW-3750X-02", "10.2.0.12", NodeStatus.Up)
        {
            FriendlyName = "   "
        };

        Assert.Equal("ATL-SW-3750X-02", node.DisplayName);
    }

    [Fact]
    public void Map_defaults_match_offline_world_view_requirements()
    {
        Assert.Equal(3, MapDefaults.MinimumZoom);
        Assert.Equal(3, MapDefaults.InitialZoom);
        Assert.Equal(8, MapDefaults.MaximumZoom);
        Assert.Equal(8, MapDefaults.LocationFocusZoom);
    }

    [Fact]
    public void User_roles_separate_viewers_from_group_managers()
    {
        Assert.False(ArgusRole.Viewer.CanManageLocations());
        Assert.True(ArgusRole.LocationManager.CanManageLocations());
        Assert.True(ArgusRole.Administrator.CanManageLocations());
    }
}
