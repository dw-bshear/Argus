using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class LogoutModel(IAuthenticationSchemeProvider schemes) : PageModel
{
    public async Task<IActionResult> OnPostAsync()
    {
        Argus.Web.Services.ViewSelection.Reset(HttpContext);
        if (await schemes.GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme) is not null)
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/SignedOut");
    }
}
