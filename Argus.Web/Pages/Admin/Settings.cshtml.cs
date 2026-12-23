using Argus.Web.Services;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Web.Pages.Admin;

[Authorize(Policy = ArgusPolicies.AdministratorOnly)]
public class SettingsModel(ArgusDbContext db, SolarWindsSyncService sync, AccountService? accounts = null, WindowsGroupMappingService? windowsGroups = null, DatabaseConnectionSettingsService? databaseSettings = null, WindowsAuthenticationOptions? windowsOptions = null) : PageModel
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
    public IReadOnlyList<WindowsGroupMapping> WindowsGroups { get; private set; } = [];
    public bool WindowsAuthenticationAvailable => OperatingSystem.IsWindows() && (windowsOptions?.Enabled ?? true)
        && HttpContext.RequestServices?.GetService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>()
            ?.GetSchemeAsync(Microsoft.AspNetCore.Server.IISIntegration.IISDefaults.AuthenticationScheme).GetAwaiter().GetResult() is not null;
    public string ActiveSection { get; private set; } = "settings-general";
    public DatabaseConnectionView DatabaseConnection { get; private set; } = new();

    [TempData] public string? Notice { get; set; }
    private bool IsAdmin => User.Identity?.IsAuthenticated == true && User.IsInRole("Administrator");
    private int Actor => int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
    public sealed record UserRow(int Id, string Username, string DisplayName, string? Email, int RoleId, bool IsActive, string Source, bool DirectoryDisabled);
    public sealed record MonitoringPanel(SettingsModel Settings, string Kind);
    public MonitoringConfiguration Monitoring { get; private set; } = new();
    public IReadOnlyList<ArgusLocationEntity> ViewLocations { get; private set; } = [];
    private MonitoringViewService MonitoringService => new(db);
    public void OnGet()
    {
        Monitoring = MonitoringService.Read();
        ViewLocations = db.Locations.AsNoTracking().OrderBy(x=>x.Name).ToArray();
        Endpoint = db.Settings.Find(ArgusSettingKeys.SolarWindsEndpoint)?.Value ?? "";
        ConsoleUrl = db.Settings.Find(ArgusSettingKeys.SolarWindsWebConsoleUrl)?.Value ?? "";
        PollInterval = db.Settings.Find(ArgusSettingKeys.SolarWindsPollIntervalSeconds)?.Value ?? "60";
        Runs = db.SyncRuns.AsNoTracking().OrderByDescending(x => x.Id).Take(20).ToArray();
        var query = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q)) { var term = Q.Trim().ToUpperInvariant(); query = query.Where(x => x.NormalizedUsername.Contains(term) || x.DisplayName.ToUpper().Contains(term) || (x.Email != null && x.Email.ToUpper().Contains(term))); }
        if (UserRole is "1" or "2" or "3") { var role = int.Parse(UserRole); query = query.Where(x => x.RoleId == role); }
        if (UserSource is "Local" or "Windows" or "Directory") query = query.Where(x => x.Source == UserSource);
        if (UserStatus == "Active") query = query.Where(x => x.Source != "Directory" && x.IsActive && !x.DirectoryDisabled);
        if (UserStatus == "Disabled") query = query.Where(x => x.Source == "Directory" || !x.IsActive || x.DirectoryDisabled);
        Users = query.OrderBy(x => x.UserKey).Take(500).Select(x => new UserRow(x.Id, x.UserKey, x.DisplayName, x.Email, x.RoleId, x.IsActive, x.Source, x.DirectoryDisabled)).ToArray();
        if (windowsGroups is not null) WindowsGroups = windowsGroups.ReadAsync().GetAwaiter().GetResult();
        if (databaseSettings is not null) DatabaseConnection = databaseSettings.Read();
    }
    public Task<IActionResult> OnPostSaveBannerAsync(int revision, bool enabled, string? bannerText, string? background, string? foreground, CancellationToken ct) =>
        MonitoringAction(revision,c => c.GlobalBanner = new() { Enabled=enabled,Text=bannerText??"",Background=background??"blue",Foreground=foreground??"white" },ct);
    public Task<IActionResult> OnPostSaveMonitoringAsync(int revision, string? viewId, string? kind, string? viewName, bool everyone, bool allLocations,
        List<int>? locationIds, List<string>? groupSids, string? bannerMode, bool enabled, string? bannerText, string? background, string? foreground, CancellationToken ct) =>
        MonitoringAction(revision,c =>
        {
            var existing=string.IsNullOrEmpty(viewId)?null:c.Views.SingleOrDefault(x=>x.Id==viewId) ?? throw new ArgumentException("View no longer exists.");
            var view=existing??new MonitoringView { Id=Guid.NewGuid().ToString("N"),Kind=kind??"" };
            view.Name=viewName?.Trim()??""; view.Everyone=everyone; view.AllLocations=allLocations;
            view.LocationIds=locationIds??[]; view.GroupSids=groupSids??[];
            if(bannerMode is not ("inherit" or "override")) throw new ArgumentException("Choose inherited or custom banner settings.");
            view.Banner=bannerMode=="inherit"?null:new(){Enabled=enabled,Text=bannerText??"",Background=background??"blue",Foreground=foreground??"white"};
            if(existing is null) c.Views.Add(view);
        },ct,kind,viewId);
    public Task<IActionResult> OnPostDeleteMonitoringAsync(int revision,string? viewId,CancellationToken ct) => MonitoringAction(revision,c=>
    {
        if(viewId is "default-dashboard" or "default-map") throw new ArgumentException("Installed defaults cannot be deleted; change their visibility instead.");
        c.Views.RemoveAll(x=>x.Id==viewId); c.Rules.RemoveAll(x=>x.ViewId==viewId);
    },ct,viewId:viewId);
    public Task<IActionResult> OnPostSaveViewRulesAsync(int revision,string? kind,List<string>? ruleGroups,List<string>? ruleViews,List<int>? priorities,CancellationToken ct) => MonitoringAction(revision,c=>
    {
        if(kind is not ("Dashboard" or "Map") || ruleGroups is null || ruleViews is null || priorities is null || ruleGroups.Count!=ruleViews.Count || ruleGroups.Count!=priorities.Count) throw new ArgumentException("Check default rule fields.");
        var rules=new List<(int Order,int Index,ViewDefaultRule Rule)>();
        for(var i=0;i<ruleGroups.Count;i++)
        {
            if(string.IsNullOrEmpty(ruleGroups[i]) && string.IsNullOrEmpty(ruleViews[i])) continue;
            rules.Add((priorities[i],i,new(){Kind=kind,GroupSid=ruleGroups[i]??"",ViewId=ruleViews[i]??""}));
        }
        c.Rules.RemoveAll(x=>x.Kind==kind); c.Rules.AddRange(rules.OrderBy(x=>x.Order).ThenBy(x=>x.Index).Select(x=>x.Rule));
    },ct,kind);
    private async Task<IActionResult> MonitoringAction(int revision,Action<MonitoringConfiguration> mutate,CancellationToken ct,string? kind=null,string? viewId=null)
    {
        if(!IsAdmin) return Forbid();
        ActiveSection=MonitoringSection(kind);
        try
        {
            var config=MonitoringService.Read();
            if(!string.IsNullOrEmpty(viewId)) ActiveSection=MonitoringSection(config.Views.SingleOrDefault(x=>x.Id==viewId)?.Kind ?? kind);
            if(!ModelState.IsValid) throw new ArgumentException("Check the monitoring fields.");
            mutate(config); await MonitoringService.SaveAsync(Actor,config,revision,ct);
            Notice="Monitoring settings saved."; return RedirectToPage(null,null,null,ActiveSection);
        }
        catch(UnauthorizedAccessException) { return Forbid(); }
        catch(ArgumentException e) { ModelState.AddModelError("",e.Message); }
        catch(InvalidOperationException) { ModelState.AddModelError("","Monitoring settings changed or could not be saved. Reload and retry; check database permissions if the problem persists."); }
        OnGet(); return Page();
    }
    private static string MonitoringSection(string? kind) => kind switch
    {
        "Dashboard" => "settings-dashboards",
        "Map" => "settings-maps",
        _ => "settings-general"
    };
    public Task<IActionResult> OnPostTestDatabaseAsync(DatabaseConnectionInput database, string? databasePassword, CancellationToken ct) => DatabaseAction(database, databasePassword, false, ct);
    public Task<IActionResult> OnPostSaveDatabaseAsync(DatabaseConnectionInput database, string? databasePassword, CancellationToken ct) => DatabaseAction(database, databasePassword, true, ct);
    private async Task<IActionResult> DatabaseAction(DatabaseConnectionInput input, string? password, bool save, CancellationToken ct)
    {
        if (!IsAdmin) return Forbid();
        ActiveSection = "settings-general";
        ModelState.Remove("databasePassword");
        try
        {
            if (!ModelState.IsValid) throw new ArgumentException("Check the SQL connection fields and try again.");
            if (databaseSettings is null) throw new ArgumentException("SQL configuration is unavailable on this host.");
            var result = save ? await databaseSettings.SaveAsync(Actor, input, password, ct) : await databaseSettings.TestAsync(Actor, input, password, ct);
            if (!result.Success) ModelState.AddModelError("", result.Message);
            else
            {
                Notice = result.Message;
                if (save) return RedirectToPage(null, null, null, "settings-general");
            }
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ModelState.AddModelError("", "SQL settings could not be tested or saved. Check server configuration and connection-file permissions. The running connection is unchanged.");
        }
        OnGet();
        DatabaseConnection.Form = input;
        return Page();
    }
    public Task<IActionResult> OnPostCreateUserAsync(string? username, string? displayName, string? email, int roleId, string? password)
    {
        ShowCreateUser = true;
        return UserAction(async () => { await accounts!.CreateLocalAsync(Actor, username, displayName, email, roleId, password ?? ""); }, "Local user created.");
    }
    public Task<IActionResult> OnPostEditUserAsync(int id, string? displayName, string? email, int roleId, bool active) => UserAction(() => accounts!.EditAsync(Actor, id, displayName, email, roleId, active), "User updated; previous sessions revoked.");
    public Task<IActionResult> OnPostResetPasswordAsync(int id, string? password) => UserAction(() => accounts!.ResetPasswordAsync(Actor, id, password ?? ""), "Local password reset; previous sessions revoked.");
    public Task<IActionResult> OnPostAddWindowsGroupAsync(string? groupName, int roleId, CancellationToken ct) => UserAction(() => windowsGroups!.AddAsync(Actor, groupName, roleId, ct), "Windows group mapping saved.");
    public Task<IActionResult> OnPostRemoveWindowsGroupAsync(string? sid, CancellationToken ct) => UserAction(() => windowsGroups!.RemoveAsync(Actor, sid, ct), "Windows group mapping removed.");
    private async Task<IActionResult> UserAction(Func<Task> action, string? notice, string section = "settings-users")
    {
        if (!IsAdmin) return Forbid();
        ActiveSection = section;
        if (!ModelState.IsValid) { ModelState.Clear(); ModelState.AddModelError("", "Check the account/group fields and try again."); OnGet(); return Page(); }
        try { await action(); if (notice is not null) Notice = notice; return RedirectToPage(null, null, new { Q, UserRole, UserSource, UserStatus }, section); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex) { ModelState.Clear(); ModelState.AddModelError("", ex.Message); OnGet(); return Page(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { ModelState.Clear(); ModelState.AddModelError("", "Account/settings update failed. Check configuration and database permissions."); OnGet(); return Page(); }
    }
    public async Task<IActionResult> OnPostIntegrationAsync(string? endpoint, int interval)
    {
        if (User.Identity?.IsAuthenticated != true || !User.IsInRole("Administrator")) return Forbid();
        ActiveSection = "settings-integration";
        try
        {
            SwisClient.ValidateEndpoint(endpoint ?? "");
            if (interval is < 15 or > 86400) throw new ArgumentException("Poll interval must be between 15 and 86400 seconds.");
            if (!ModelState.IsValid) { OnGet(); return Page(); }
            db.Settings.Find(ArgusSettingKeys.SolarWindsEndpoint)!.Value = endpoint!.Trim();
            db.Settings.Find(ArgusSettingKeys.SolarWindsPollIntervalSeconds)!.Value = interval.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await db.SaveChangesAsync(); return RedirectToPage(null, null, null, "settings-integration");
        }
        catch (ArgumentException error) { ModelState.AddModelError("", error.Message); OnGet(); return Page(); }
    }
    public async Task<IActionResult> OnPostConsoleAsync(string? consoleUrl)
    {
        if (!IsAdmin) return Forbid();
        ActiveSection = "settings-integration";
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
        await sync.SyncAsync(cancellationToken); return RedirectToPage(null, null, null, "settings-integration");
    }
}
