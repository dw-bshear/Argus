using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Argus.Web.Services;

namespace Argus.Web.Pages;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class NodesModel : PageModel
{
    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true && User.IsInRole("Administrator")
        ? RedirectToPage("/Inventory", new { tab = "nodes" }) : Forbid();
}
