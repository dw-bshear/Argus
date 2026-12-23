using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Server.IISIntegration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
namespace Argus.Web.Pages;
[AllowAnonymous]
[EnableRateLimiting("login")]
public class LoginModel(WindowsAuthenticationOptions options, IAuthenticationSchemeProvider schemes) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public async Task<IActionResult> OnGetAsync()
    {
        Response.Headers.CacheControl = "no-store";
        ViewSelection.Reset(HttpContext);
        if (User.HasClaim("argus:admitted", "true")) return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Index");
        if (!options.Enabled || !OperatingSystem.IsWindows() || await schemes.GetSchemeAsync(IISDefaults.AuthenticationScheme) is null)
            return RedirectToPage("/LocalLogin", new { ReturnUrl = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null });
        return Challenge(new AuthenticationProperties(), IISDefaults.AuthenticationScheme);
    }
}
