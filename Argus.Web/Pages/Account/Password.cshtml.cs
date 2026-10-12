using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Security.Claims;
namespace Argus.Web.Pages.Account;
public class PasswordModel(AccountService accounts, ArgusDbContext db) : PageModel
{
    public bool IsLocal { get; private set; }
    [BindProperty] public string? CurrentPassword { get; set; }
    [BindProperty] public string? NewPassword { get; set; }
    [BindProperty] public string? ConfirmPassword { get; set; }
    private int Id => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    public async Task OnGetAsync() => IsLocal = (await db.Users.FindAsync(Id))?.Source == "Local";
    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated != true) return Challenge();
        try {
            if (NewPassword != ConfirmPassword) throw new ArgumentException("New passwords must match.");
            await accounts.ChangePasswordAsync(Id, CurrentPassword ?? "", NewPassword ?? "");
            await HttpContext.SignOutAsync(); return RedirectToPage("/Login");
        } catch (ArgumentException ex) { ModelState.Clear(); ModelState.AddModelError("", ex.Message); }
        CurrentPassword = NewPassword = ConfirmPassword = null; await OnGetAsync(); return Page();
    }
}
