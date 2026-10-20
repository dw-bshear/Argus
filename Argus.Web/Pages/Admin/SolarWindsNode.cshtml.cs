using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class SolarWindsNodeModel(ArgusDbContext db, SolarWindsConsoleLinks links) : PageModel
{
    public IActionResult OnGet(int nodeId)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        var destination = links.GetNodeUrl(User, nodeId);
        if (destination is null || !db.SolarWindsNodes.Any(node => node.SolarWindsNodeId == nodeId)) return NotFound();
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Redirect(destination);
    }
}
