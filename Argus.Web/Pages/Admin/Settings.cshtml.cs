using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class SettingsModel(ArgusDbContext db, SolarWindsSyncService sync, AccountService? accounts = null, DirectoryService? directory = null) : PageModel
{
    public string Endpoint { get; private set; } = "";
    public string ConsoleUrl { get; private set; } = "";
    public string PollInterval { get; private set; } = "60";
    public IReadOnlyList<SyncRunEntity> Runs { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? UserRole { get; set; }
    [BindProperty(SupportsGet = true)] public string? UserSource { get; set; }
    [BindProperty(SupportsGet = true)] public string? UserStatus { get; set; }
    public bool ShowCreateUser { get; private set; }
    public IReadOnlyList<UserRow> Users { get; private set; } = [];
    public DirectoryConfiguration Directory { get; private set; } = new();
    public string ActiveSection { get; private set; } = "settings-integration";
    public bool HasBindPassword { get; private set; }
    [TempData] public string? Notice { get; set; }
    private bool IsAdmin => User.Identity?.IsAuthenticated == true && User.IsInRole("Administrator");
    private int Actor => int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
    public sealed record UserRow(int Id, string Username, string DisplayName, string? Email, int RoleId, bool IsActive, string Source, bool DirectoryDisabled);
    public void OnGet()
    {
        Endpoint = db.Settings.Find(ArgusSettingKeys.SolarWindsEndpoint)?.Value ?? "";
        ConsoleUrl = db.Settings.Find(ArgusSettingKeys.SolarWindsWebConsoleUrl)?.Value ?? "";
        PollInterval = db.Settings.Find(ArgusSettingKeys.SolarWindsPollIntervalSeconds)?.Value ?? "60";
        Runs = db.SyncRuns.AsNoTracking().OrderByDescending(x => x.Id).Take(20).ToArray();
        var query = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q)) { var term = Q.Trim().ToUpperInvariant(); query = query.Where(x => x.NormalizedUsername.Contains(term) || x.DisplayName.ToUpper().Contains(term) || (x.Email != null && x.Email.ToUpper().Contains(term))); }
        if (UserRole is "1" or "2" or "3") { var role = int.Parse(UserRole); query = query.Where(x => x.RoleId == role); }
        if (UserSource is "Local" or "Directory") query = query.Where(x => x.Source == UserSource);
        if (UserStatus == "Active") query = query.Where(x => x.IsActive && !x.DirectoryDisabled);
        if (UserStatus == "Disabled") query = query.Where(x => !x.IsActive || x.DirectoryDisabled);
        Users = query.OrderBy(x => x.UserKey).Take(500).Select(x => new UserRow(x.Id, x.UserKey, x.DisplayName, x.Email, x.RoleId, x.IsActive, x.Source, x.DirectoryDisabled)).ToArray();
        if (directory is not null) { Directory = directory.GetAsync().GetAwaiter().GetResult(); HasBindPassword = directory.HasSecretAsync().GetAwaiter().GetResult(); }
    }
    public Task<IActionResult> OnPostCreateUserAsync(string? username, string? displayName, string? email, int roleId, string? password)
    {
        ShowCreateUser = true;
        return UserAction(async () => { await accounts!.CreateLocalAsync(Actor, username, displayName, email, roleId, password ?? ""); }, "Local user created.");
    }
    public Task<IActionResult> OnPostEditUserAsync(int id, string? displayName, string? email, int roleId, bool active) => UserAction(() => accounts!.EditAsync(Actor, id, displayName, email, roleId, active), "User updated; previous sessions revoked.");
    public Task<IActionResult> OnPostResetPasswordAsync(int id, string? password) => UserAction(() => accounts!.ResetPasswordAsync(Actor, id, password ?? ""), "Local password reset; previous sessions revoked.");
    public Task<IActionResult> OnPostDirectoryAsync(DirectoryConfiguration config, string? bindPassword) => UserAction(() => directory!.SaveAsync(Actor, config, bindPassword), "Directory settings saved.", "settings-general");
    public Task<IActionResult> OnPostTestDirectoryAsync(CancellationToken ct) => UserAction(async () => { Notice = (await directory!.TestAsync(Actor, ct)).Message; }, null, "settings-general");
    public async Task<IActionResult> OnPostImportDirectoryAsync(CancellationToken ct)
    {
        if (!IsAdmin) return Forbid(); Notice = (await directory!.ImportAsync(Actor, ct)).Message; return RedirectToPage(null, null, null, "settings-users");
    }
    private async Task<IActionResult> UserAction(Func<Task> action, string? notice, string section = "settings-users")
    {
        if (!IsAdmin) return Forbid();
        ActiveSection = section;
        if (!ModelState.IsValid) { ModelState.Clear(); ModelState.AddModelError("", "Check the account/directory fields and try again."); OnGet(); return Page(); }
        try { await action(); if (notice is not null) Notice = notice; return RedirectToPage(null, null, new { Q, UserRole, UserSource, UserStatus }, section); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { ModelState.Clear(); ModelState.AddModelError("", ex.Message); OnGet(); return Page(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { ModelState.Clear(); ModelState.AddModelError("", "Account/settings update failed. Check configuration and database permissions."); OnGet(); return Page(); }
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
    public async Task<IActionResult> OnPostConsoleAsync(string? consoleUrl)
    {
        if (!IsAdmin) return Forbid();
        try
        {
            var origin = SolarWindsConsoleLinks.ValidateConsoleUrl(consoleUrl);
            if (!ModelState.IsValid) { OnGet(); return Page(); }
            var setting = await db.Settings.FindAsync(ArgusSettingKeys.SolarWindsWebConsoleUrl);
            if (setting is null)
            {
                setting = new ArgusSettingEntity { Key = ArgusSettingKeys.SolarWindsWebConsoleUrl, Description = "HTTPS SolarWinds web-console origin for administrator-only node links." };
                db.Settings.Add(setting);
            }
            setting.Value = origin?.AbsoluteUri ?? "";
            await db.SaveChangesAsync();
            return RedirectToPage(null, null, null, "settings-integration");
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); OnGet(); return Page(); }
    }
    public async Task<IActionResult> OnPostSyncAsync(CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        await sync.SyncAsync(cancellationToken); return RedirectToPage();
    }
}
