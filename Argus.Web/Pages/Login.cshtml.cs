using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages;

public class LoginModel(IWebHostEnvironment environment) : PageModel
{
    private readonly IWebHostEnvironment _environment = environment;

    public bool DemoLoginEnabled => _environment.IsDevelopment();

    [BindProperty]
    public string Role { get; set; } = "Viewer";

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!DemoLoginEnabled)
        {
            ModelState.AddModelError(string.Empty, "Interactive login is configured by the hosting environment.");
            return Page();
        }

        var normalizedRole = Role switch { "Administrator" => "Administrator", "LocationManager" => "LocationManager", _ => "Viewer" };
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, $"Demo {normalizedRole}"),
            new Claim(ClaimTypes.Role, normalizedRole)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

        return RedirectToPage("/Index");
    }
}
