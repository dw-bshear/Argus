using Argus.Web.Domain;
namespace Argus.Tests;
public class OfflineMapBoundaryTests
{
    [Fact] public void All_unknown_nodes_roll_up_unknown()
    {
        var location = new WanLocation("Unknown").WithNode(new SolarWindsNode(1, "Node", "10.0.0.1", NodeStatus.Unknown));
        Assert.Equal(LocationHealth.Unknown, LocationHealthCalculator.Summarize(location).Health);
    }
    [Fact] public void Browser_map_uses_only_same_origin_assets()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var js = File.ReadAllText(Path.Combine(root, "wwwroot/js/argus-map.js"));
        Assert.DoesNotContain("https://", js); Assert.DoesNotContain("http://", js);
        Assert.Contains("'/map-tiles/{z}/{x}/{y}.png'", js);
        Assert.Contains("initialZoom || 3", js); Assert.Contains("maxZoom || 8", js);
    }
}
