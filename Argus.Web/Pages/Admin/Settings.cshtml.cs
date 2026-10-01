using Argus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class SettingsModel : PageModel
{
    public void OnGet()
    {
    }
}
