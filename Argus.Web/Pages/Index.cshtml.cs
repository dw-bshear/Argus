using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class IndexModel(IArgusRepository repository, ArgusDbContext db) : PageModel
{
    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());
    public LocationManagerWorkQueue WorkQueue { get; private set; } = new(0, 0, 0);
    public SyncRunEntity? LastSync { get; private set; }

    public void OnGet()
    {
        Dashboard = ArgusDashboard.Build(repository);
        WorkQueue = LocationManagerWorkQueue.Build(repository);
        LastSync = db.SyncRuns.AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefault();
    }
}
