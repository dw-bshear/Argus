using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class IndexModel : PageModel
{
    private readonly IArgusRepository _repository;

    public IndexModel(IArgusRepository repository)
    {
        _repository = repository;
    }

    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public LocationManagerWorkQueue WorkQueue { get; private set; } = new(0, 0, 0);

    public void OnGet()
    {
        Dashboard = ArgusDashboard.Build(_repository);
        WorkQueue = LocationManagerWorkQueue.Build(_repository);
    }
}
