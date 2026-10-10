using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class SettingsModel(ArgusDbContext db, SolarWindsSyncService sync) : PageModel
{
    public string Endpoint { get; private set; } = "";
    public string PollInterval { get; private set; } = "60";
    public IReadOnlyList<SyncRunEntity> Runs { get; private set; } = [];
    public void OnGet()
    {
        Endpoint = db.Settings.Find(ArgusSettingKeys.SolarWindsEndpoint)?.Value ?? "";
        PollInterval = db.Settings.Find(ArgusSettingKeys.SolarWindsPollIntervalSeconds)?.Value ?? "60";
        Runs = db.SyncRuns.AsNoTracking().OrderByDescending(x => x.Id).Take(20).ToArray();
    }
    public async Task<IActionResult> OnPostIntegrationAsync(string? endpoint, int interval)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        try
        {
            SwisClient.ValidateEndpoint(endpoint ?? "");
            if (interval is < 15 or > 86400) throw new ArgumentException("Poll interval must be between 15 and 86400 seconds.");
            if (!ModelState.IsValid) { OnGet(); return Page(); }
            db.Settings.Find(ArgusSettingKeys.SolarWindsEndpoint)!.Value = endpoint!.Trim();
            db.Settings.Find(ArgusSettingKeys.SolarWindsPollIntervalSeconds)!.Value = interval.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await db.SaveChangesAsync(); return RedirectToPage();
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); OnGet(); return Page(); }
    }
    public async Task<IActionResult> OnPostSyncAsync(CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        await sync.SyncAsync(cancellationToken); return RedirectToPage();
    }
}
