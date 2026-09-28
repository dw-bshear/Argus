using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class LocationsModel : PageModel
{
    private readonly IArgusRepository _repository;

    public LocationsModel(IArgusRepository repository)
    {
        _repository = repository;
    }

    public ArgusDashboard Dashboard { get; private set; } = new(Array.Empty<DashboardLocationCard>());

    public void OnGet()
    {
        Dashboard = ArgusDashboard.Build(_repository);
    }
}
