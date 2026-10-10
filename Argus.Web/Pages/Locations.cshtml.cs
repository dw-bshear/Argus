using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class LocationsModel(IArgusRepository repository, ArgusDbContext db, LocationManagementService management) : PageModel
{
    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public bool CanManage => LocationManagementService.CanManage(User);
    public IReadOnlyList<ArgusLocationEntity> Locations { get; private set; } = [];
    public IReadOnlyList<ManagedNodeRecord> Nodes { get; private set; } = [];

    public void OnGet()
    {
        Dashboard = ArgusDashboard.Build(repository);
        Locations = db.Locations.AsNoTracking().OrderBy(x => x.Name).ToArray();
        Nodes = repository.GetNodes();
    }
    public Task<IActionResult> OnPostSaveLocationAsync(int? id, string? name, string? description, decimal latitude, decimal longitude, bool active) => RunAsync(async () => { await management.SaveLocationAsync(User, id, name, description, latitude, longitude, active); });
    public Task<IActionResult> OnPostAssignAsync(int nodeId, int locationId) => RunAsync(() => management.AssignAsync(User, nodeId, locationId));
    public Task<IActionResult> OnPostAnnotateAsync(int nodeId, string? friendlyName, string? notes) => RunAsync(() => management.AnnotateAsync(User, nodeId, friendlyName, notes));
    private async Task<IActionResult> RunAsync(Func<Task> action)
    {
        if (!CanManage) return Forbid();
        if (!ModelState.IsValid) { OnGet(); return Page(); }
        try { await action(); return RedirectToPage(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DbUpdateException)
        {
            ModelState.AddModelError("", error is DbUpdateException ? "Unable to save; check for duplicate names or reload and retry." : error.Message);
            OnGet(); return Page();
        }
    }
}
