using System.Security.Claims;
using Argus.Web.Data;
using Argus.Web.Domain;
using Argus.Web.Services;
using Microsoft.EntityFrameworkCore;
namespace Argus.Tests;
public class LocationWorkflowTests
{
    private static ClaimsPrincipal User(string role) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, "Test"));
    [Fact] public async Task Manager_edits_and_disables_location_preserving_identity()
    {
        await using var db = Context(); var service = new LocationManagementService(db, new EfArgusRepository(db));
        var id = await service.SaveLocationAsync(User("LocationManager"), null, "Site", "Notes", 12, 23, true);
        await service.SaveLocationAsync(User("LocationManager"), id, "New Site", "Updated", 13, 24, false);
        Assert.False((await db.Locations.SingleAsync()).IsActive);
        Assert.Equal("New Site", (await db.Locations.SingleAsync()).Name);
        Assert.Empty(new EfArgusRepository(db).GetLocations());
    }
    [Theory] [InlineData("Viewer")] [InlineData("0")] [InlineData("2")] public async Task Viewer_and_numeric_roles_cannot_mutate(string role)
    {
        await using var db = Context(); var service = new LocationManagementService(db, new EfArgusRepository(db));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveLocationAsync(User(role), null, "Site", "", 0, 0, true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AssignAsync(User(role), 1, 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AnnotateAsync(User(role), 1, "Friendly", "Notes"));
        Assert.Empty(db.Locations);
    }
    [Fact] public async Task Assignment_and_annotations_do_not_change_upstream_fields()
    {
        await using var db = Context(); var repo = new EfArgusRepository(db); var service = new LocationManagementService(db, repo);
        await repo.UpsertSolarWindsNodeAsync(new SolarWindsNode(42, "Original", "10.0.0.42", NodeStatus.Up));
        var id = await service.SaveLocationAsync(User("Administrator"), null, "Site", "", 0, 0, true);
        await service.AssignAsync(User("LocationManager"), 42, id);
        await service.AnnotateAsync(User("LocationManager"), 42, "Friendly", "Note");
        var node = Assert.Single(repo.GetNodes()); Assert.Equal("Original", node.Node.Caption); Assert.Equal("10.0.0.42", node.Node.IpAddress); Assert.Equal("Note", node.Notes);
        await service.SaveLocationAsync(User("LocationManager"), id, "Site", "", 0, 0, false);
        Assert.Null(Assert.Single(repo.GetNodes()).LocationName);
        await Assert.ThrowsAsync<ArgumentException>(() => service.AssignAsync(User("LocationManager"), 42, id));
    }
    [Fact] public async Task Invalid_coordinates_and_duplicate_name_are_rejected()
    {
        await using var db = Context(); var service = new LocationManagementService(db, new EfArgusRepository(db));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveLocationAsync(User("LocationManager"), null, "Site", "", 91, 0, true));
        await service.SaveLocationAsync(User("LocationManager"), null, "Site", "", 0, 0, true);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveLocationAsync(User("LocationManager"), null, "Site", "", 0, 0, true));
    }
    private static ArgusDbContext Context() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
