using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class IndexModel(IArgusRepository repository, ArgusDbContext db) : PageModel
{
    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public LocationManagerWorkQueue WorkQueue { get; private set; } = new(0, 0, 0);
    public DateTimeOffset? LastSuccessfulSyncUtc { get; private set; }

    public MonitoringView SelectedView { get; private set; } = new();
    public IReadOnlyList<MonitoringView> AvailableViews { get; private set; } = [];
    public IActionResult OnGet(string? view = null)
    {
        var views = new MonitoringViewService(db);
        try
        {
            AvailableViews = views.Visible(User, "Dashboard", MonitoringViewService.Membership(HttpContext));
            SelectedView = ViewSelection.Select(HttpContext, views, "Dashboard", view);
            ViewData["ViewBanner"] = views.Banner(SelectedView);
            ViewData["ViewSelection"] = new ViewSelection(SelectedView, AvailableViews);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        var scoped = views.Scope(repository, SelectedView);
        Dashboard = ArgusDashboard.Build(scoped);
        // Preserve legacy all-location work-queue totals only for administrators.
        WorkQueue = LocationManagerWorkQueue.Build(User.IsInRole("Administrator") && SelectedView.AllLocations ? repository : scoped);
        LastSuccessfulSyncUtc = db.SyncRuns.AsNoTracking()
            .Where(x => x.Status == "Succeeded" && x.FinishedUtc != null)
            .OrderByDescending(x => x.FinishedUtc)
            .Select(x => x.FinishedUtc)
            .FirstOrDefault();
        return Page();
    }
}
