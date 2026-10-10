using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
namespace Argus.Web.Services;
public sealed class LocationManagementService(ArgusDbContext db, IArgusRepository repository)
{
    public static bool CanManage(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true && (user.IsInRole("LocationManager") || user.IsInRole("Administrator"));
    private static void Demand(ClaimsPrincipal user)
    {
        if (!CanManage(user)) throw new UnauthorizedAccessException();
    }
    public async Task<int> SaveLocationAsync(ClaimsPrincipal user, int? id, string? name, string? description, decimal latitude, decimal longitude, bool active)
    {
        Demand(user);
        name = name?.Trim(); description = description?.Trim() ?? "";
        if (string.IsNullOrEmpty(name) || name.Length > 160 || description.Length > 512 || latitude is < -90 or > 90 || longitude is < -180 or > 180)
            throw new ArgumentException("Use a name (160 characters maximum), description (512 maximum) and valid coordinates.");
        if (await db.Locations.AnyAsync(x => x.Id != id && x.Name.ToUpper() == name.ToUpper()))
            throw new ArgumentException("A location with this name already exists.");
        var entity = id.HasValue ? await db.Locations.FindAsync(id.Value) : new ArgusLocationEntity();
        if (entity is null) throw new ArgumentException("Location not found.");
        entity.Name = name; entity.Description = description; entity.Latitude = latitude; entity.Longitude = longitude; entity.IsActive = active;
        if (!id.HasValue) db.Locations.Add(entity);
        await db.SaveChangesAsync(); return entity.Id;
    }
    public async Task AssignAsync(ClaimsPrincipal user, int nodeId, int locationId)
    {
        Demand(user);
        if (!await db.Locations.AnyAsync(x => x.Id == locationId && x.IsActive)) throw new ArgumentException("Choose an active location.");
        await repository.AssignNodeToLocationAsync(nodeId, locationId);
    }
    public async Task AnnotateAsync(ClaimsPrincipal user, int nodeId, string? friendlyName, string? notes)
    {
        Demand(user);
        if (friendlyName?.Length > 256 || notes?.Length > 2000) throw new ArgumentException("Friendly name maximum 256 characters; notes maximum 2000.");
        await repository.UpdateNodeAnnotationAsync(nodeId, friendlyName, notes);
    }
}
