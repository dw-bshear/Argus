using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class MapModel(IArgusRepository repository, MonitoringViewService views) : PageModel
{
    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public MonitoringView SelectedView { get; private set; } = new();
    public IReadOnlyList<MonitoringView> AvailableViews { get; private set; } = [];
    public IActionResult OnGet(string? view = null)
    {
        try
        {
            AvailableViews = views.Visible(User,"Map",MonitoringViewService.Membership(HttpContext));
            SelectedView = ViewSelection.Select(HttpContext,views,"Map",view);
            ViewData["ViewBanner"] = views.Banner(SelectedView);
            ViewData["ViewSelection"] = new ViewSelection(SelectedView,AvailableViews);
            Dashboard = ArgusDashboard.Build(views.Scope(repository,SelectedView));
            return Page();
        }
        catch(UnauthorizedAccessException) { return Forbid(); }
    }
}
