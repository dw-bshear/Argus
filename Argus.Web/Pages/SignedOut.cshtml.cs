using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
namespace Argus.Web.Pages;
[AllowAnonymous]
public sealed class SignedOutModel : PageModel
{
    public void OnGet() => Response.Headers.CacheControl = "no-store";
}
