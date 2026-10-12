using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
namespace Argus.Web.Pages;
[AllowAnonymous]
[EnableRateLimiting("login")]
public class LoginModel(AccountService accounts) : PageModel
{
    [BindProperty] public string? Username { get; set; }
    [BindProperty] public string? Password { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public void OnGet() => Response.Headers.CacheControl = "no-store";
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        Argus.Web.Data.ArgusUserEntity? user = null;
        try { user = await accounts.LoginAsync(Username, Password, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* Fail closed without disclosing operational details. */ }
        finally { Password = null; ModelState.Remove(nameof(Password)); }
        if (user is null) { ModelState.AddModelError("", "Sign in failed. Check your credentials or try again later."); return Page(); }
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AccountService.Principal(user), new AuthenticationProperties { IsPersistent = false });
        return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Index");
    }
}
