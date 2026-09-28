using Argus.Web.Services;
using Argus.Web.Domain;

namespace Argus.Tests;

public class ArgusRepositoryTests
{
    [Fact]
    public void Demo_repository_exposes_locations_nodes_and_unassigned_nodes()
    {
        IArgusRepository repository = new DemoArgusRepository();

        Assert.NotEmpty(repository.GetLocations());
        Assert.NotEmpty(repository.GetNodes());
        Assert.Contains(repository.GetNodes(), node => node.LocationName is null);
    }

    [Fact]
    public void Dashboard_view_model_summarizes_locations_for_read_only_users()
    {
        IArgusRepository repository = new DemoArgusRepository();
        var model = ArgusDashboard.Build(repository);

        Assert.NotEmpty(model.Locations);
        Assert.All(model.Locations, location => Assert.False(string.IsNullOrWhiteSpace(location.StatusText)));
        Assert.Contains(model.Locations, location => location.Health == LocationHealth.Yellow);
    }

    [Fact]
    public void Location_manager_work_queue_counts_unassigned_nodes()
    {
        IArgusRepository repository = new DemoArgusRepository();
        var workQueue = LocationManagerWorkQueue.Build(repository);

        Assert.True(workQueue.UnassignedNodeCount > 0);
        Assert.True(workQueue.TotalNodeCount >= workQueue.AssignedNodeCount);
    }
}
