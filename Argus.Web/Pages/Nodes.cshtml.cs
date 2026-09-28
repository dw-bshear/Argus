using Argus.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class NodesModel : PageModel
{
    private readonly IArgusRepository _repository;

    public NodesModel(IArgusRepository repository)
    {
        _repository = repository;
    }

    public IReadOnlyList<ManagedNodeRecord> Nodes { get; private set; } = Array.Empty<ManagedNodeRecord>();

    public void OnGet()
    {
        Nodes = _repository.GetNodes()
            .OrderBy(node => node.LocationName is null)
            .ThenBy(node => node.LocationName)
            .ThenBy(node => node.Node.DisplayName)
            .ToArray();
    }
}
