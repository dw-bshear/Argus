using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class NodesModel : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Inventory", new { tab = "nodes" });
}
