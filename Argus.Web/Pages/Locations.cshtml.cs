using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;

namespace Argus.Web.Pages;

// Retains legacy POST handlers while sharing the canonical inventory workflow.
[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class LocationsModel(IArgusRepository repository, ArgusDbContext db, LocationManagementService management) : PageModel
{
    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public bool CanManage => User.Identity?.IsAuthenticated == true && User.IsInRole("Administrator");
    public IReadOnlyList<ArgusLocationEntity> Locations { get; private set; } = [];
    public IReadOnlyList<ManagedNodeRecord> Nodes { get; private set; } = [];
    public string SelectedTab { get; private set; } = "locations";
    public int? EditingNodeId { get; private set; }

    public virtual IActionResult OnGet(string? tab = null) => CanManage ? RedirectToPage("/Inventory", new { tab = "locations" }) : Forbid();

    protected void LoadInventory(string? tab)
    {
        SelectedTab = tab == "nodes" ? "nodes" : "locations";
        Dashboard = ArgusDashboard.Build(repository);
        Locations = db.Locations.AsNoTracking().OrderBy(x => x.Name).ToArray();
        Nodes = repository.GetNodes()
            .OrderBy(x => x.LocationName != null)
            .ThenBy(x => x.LocationName)
            .ThenBy(x => x.Node.DisplayName)
            .ToArray();
    }

    public Task<IActionResult> OnPostSaveLocationAsync(int? id, string? name, string? description, decimal latitude, decimal longitude, bool active) =>
        RunAsync("locations", null, async () => { await management.SaveLocationAsync(User, id, name, description, latitude, longitude, active); });

    public Task<IActionResult> OnPostAssignAsync(int nodeId, int locationId) =>
        RunAsync("nodes", nodeId, () => management.AssignAsync(User, nodeId, locationId));

    public Task<IActionResult> OnPostAnnotateAsync(int nodeId, string? friendlyName, string? notes) =>
        RunAsync("nodes", nodeId, () => management.AnnotateAsync(User, nodeId, friendlyName, notes));

    private async Task<IActionResult> RunAsync(string tab, int? nodeId, Func<Task> action)
    {
        if (!CanManage) return Forbid();
        EditingNodeId = nodeId;
        if (!ModelState.IsValid) { LoadInventory(tab); return Page(); }
        try
        {
            await action();
            return RedirectToPage("/Inventory", new { tab });
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DbUpdateException)
        {
            ModelState.AddModelError("", error is DbUpdateException ? "Unable to save; check for duplicate names or reload and retry." : error.Message);
            LoadInventory(tab);
            return Page();
        }
    }
}
