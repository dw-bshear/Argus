using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Argus.Web.Services;

public sealed class ViewBanner
{
    public bool Enabled { get; set; }
    public string Text { get; set; } = "";
    public string Background { get; set; } = "blue";
    public string Foreground { get; set; } = "white";
}
public sealed class MonitoringView
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "Dashboard";
    public string Name { get; set; } = "";
    public bool Everyone { get; set; }
    public List<string> GroupSids { get; set; } = [];
    public bool AllLocations { get; set; }
    public List<int> LocationIds { get; set; } = [];
    public ViewBanner? Banner { get; set; }
}
public sealed class ViewDefaultRule
{
    public string Kind { get; set; } = "Dashboard";
    public string GroupSid { get; set; } = "";
    public string ViewId { get; set; } = "";
}
public sealed class MonitoringConfiguration
{
    public int Version { get; set; } = 1;
    public int Revision { get; set; }
    public ViewBanner GlobalBanner { get; set; } = new();
    public List<MonitoringView> Views { get; set; } = [];
    public List<ViewDefaultRule> Rules { get; set; } = [];
}

// All persisted changes are bounded, versioned and atomic. Never DELETE Settings rows.
public sealed class MonitoringViewService(ArgusDbContext db)
{
    public const string MetadataKey = "Monitoring:Configuration";
    public const string Prefix = "Monitoring:View:";
    public const string NativeTokenKey = "Argus.NativeWindowsToken";
    public static readonly string[] Colors = ["blue", "green", "yellow", "red", "purple", "black", "white", "gray"];
    public MonitoringConfiguration Read()
    {
        var metadata = db.Settings.AsNoTracking().SingleOrDefault(x=>x.Key==MetadataKey);
        if (metadata is null)
        {
            // Orphaned records (including tombstones) indicate incomplete persisted
            // state, not a pristine upgrade. Never replace restrictions with public defaults.
            if (db.Settings.AsNoTracking().Any(x => x.Key.StartsWith(Prefix)))
                throw new InvalidOperationException("Monitoring view configuration requires administrator review.");
            return new() { Views=[new(){Id="default-dashboard",Kind="Dashboard",Name="Default Dashboard",Everyone=true,AllLocations=true},new(){Id="default-map",Kind="Map",Name="Default Map",Everyone=true,AllLocations=true}] };
        }
        try
        {
            var config=JsonSerializer.Deserialize<MonitoringConfiguration>(metadata.Value) ?? throw new ArgumentException();
            var rows=db.Settings.AsNoTracking().Where(x=>x.Key.StartsWith(Prefix) && x.Value!="").Take(33).ToArray();
            config.Views=rows.Select(x=> { var view=JsonSerializer.Deserialize<MonitoringView>(x.Value) ?? throw new ArgumentException(); if(x.Key!=Prefix+view.Id) throw new ArgumentException(); return view; }).OrderBy(x=>x.Kind).ThenBy(x=>x.Id).ToList();
            Validate(config); return config;
        }
        catch(Exception e) when(e is JsonException or ArgumentException or NullReferenceException)
        { throw new InvalidOperationException("Monitoring view configuration requires administrator review."); }
    }
    public void Validate(MonitoringConfiguration c)
    {
        static bool Kind(string? s)=>s is "Dashboard" or "Map";
        static void Text(string? s,int max,bool required=false) { if(s is null || s.Length>max || s.Any(char.IsControl) || (required && string.IsNullOrWhiteSpace(s))) throw new ArgumentException("Check view names and banner text."); }
        static void Banner(ViewBanner b) { Text(b.Text,240,b.Enabled); if(!Colors.Contains(b.Background) || !Colors.Contains(b.Foreground)) throw new ArgumentException("Choose a banner palette color."); }
        if(c.Version!=1 || c.Revision<0 || c.Views is null || c.Rules is null || c.GlobalBanner is null || c.Views.Count is <2 or >32 || c.Rules.Count>32) throw new ArgumentException("Unsupported or oversized monitoring configuration.");
        Banner(c.GlobalBanner);
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var v in c.Views)
        {
            if(v is null || !Kind(v.Kind) || v.Id is null || !Regex.IsMatch(v.Id,"^[a-z0-9][a-z0-9-]{0,63}$") || !ids.Add(v.Id) || v.GroupSids is null || v.LocationIds is null || v.GroupSids.Count>100 || v.LocationIds.Count>400 || v.LocationIds.Any(x=>x<=0)) throw new ArgumentException("Invalid view or location selection.");
            Text(v.Name,80,true);
            if(v.GroupSids.Distinct().Count()!=v.GroupSids.Count || v.GroupSids.Any(s=>WindowsSid.Normalize(s)!=s)) throw new ArgumentException("Use validated AD security groups.");
            if(v.Banner is not null) Banner(v.Banner);
            if(JsonSerializer.Serialize(v).Length>4000) throw new ArgumentException("This view exceeds the settings storage limit; reduce its selections.");
        }
        if(!c.Views.Any(x=>x.Id=="default-dashboard" && x.Kind=="Dashboard") || !c.Views.Any(x=>x.Id=="default-map" && x.Kind=="Map")) throw new ArgumentException("Keep the installed Default Dashboard and Default Map.");
        if(c.Views.GroupBy(x=>(x.Kind,x.Name.Trim().ToUpperInvariant())).Any(x=>x.Count()>1)) throw new ArgumentException("Use unique names within dashboards/maps.");
        foreach(var r in c.Rules) if(r is null || !Kind(r.Kind) || WindowsSid.Normalize(r.GroupSid)!=r.GroupSid || !c.Views.Any(x=>x.Id==r.ViewId && x.Kind==r.Kind)) throw new ArgumentException("Default rules must target a view of the same type.");
        var meta=new MonitoringConfiguration{Version=c.Version,Revision=c.Revision,GlobalBanner=c.GlobalBanner,Rules=c.Rules};
        if(JsonSerializer.Serialize(meta).Length>4000) throw new ArgumentException("Too many default rules for settings storage.");
    }
    public async Task SaveAsync(int actor,MonitoringConfiguration config,int expectedRevision,CancellationToken ct=default)
    {
        if(!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(30),ct)) throw new InvalidOperationException("Settings operations are busy.");
        try
        {
            await using var tx=db.Database.IsRelational()?await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct):null;
            if(!await db.Users.AnyAsync(x=>x.Id==actor && x.IsActive && !x.DirectoryDisabled && x.RoleId==3 && (x.Source=="Local" || x.Source=="Windows"),ct)) throw new UnauthorizedAccessException();
            Validate(config);
            var current=Read();
            if(current.Revision!=expectedRevision) throw new InvalidOperationException("Monitoring settings changed. Reload before saving.");
            var locations=await db.Locations.Select(x=>x.Id).ToArrayAsync(ct);
            if(config.Views.SelectMany(x=>x.LocationIds).Except(locations).Any()) throw new ArgumentException("A selected location no longer exists.");
            var approved=await db.Settings.Where(x=>x.Key.StartsWith(WindowsGroupMappingService.Prefix) && x.Value!="").Select(x=>x.Key).ToArrayAsync(ct);
            // Existing view grants remain independently removable after an admission mapping is removed.
            // Only previously persisted or currently native-validated AD SIDs may enter the configuration.
            var retained=current.Views.SelectMany(x=>x.GroupSids).Concat(current.Rules.Select(x=>x.GroupSid)).ToHashSet(StringComparer.Ordinal);
            if(config.Views.SelectMany(x=>x.GroupSids).Concat(config.Rules.Select(x=>x.GroupSid)).Any(s=>!retained.Contains(s) && !approved.Contains(WindowsGroupMappingService.Prefix+s))) throw new ArgumentException("Choose an AD security group validated under User Management first.");
            var rows=await db.Settings.Where(x=>x.Key==MetadataKey || x.Key.StartsWith(Prefix)).ToListAsync(ct);
            void Set(string key,string value) { var row=rows.SingleOrDefault(x=>x.Key==key); if(row is null) {row=new(){Key=key,Description="Versioned monitoring views and banner configuration."};db.Settings.Add(row);} row.Value=value; }
            foreach(var old in rows.Where(x=>x.Key.StartsWith(Prefix))) old.Value="";
            foreach(var view in config.Views) Set(Prefix+view.Id,JsonSerializer.Serialize(view));
            Set(MetadataKey,JsonSerializer.Serialize(new MonitoringConfiguration{Revision=checked(expectedRevision+1),GlobalBanner=config.GlobalBanner,Rules=config.Rules}));
            await db.SaveChangesAsync(ct); if(tx is not null) await tx.CommitAsync(ct);
        }
        catch { db.ChangeTracker.Clear(); throw; }
        finally { IdentityMutationGate.Shared.Release(); }
    }
    public static Func<string,bool> Membership(HttpContext context) => context.Items[NativeTokenKey] is WindowsAccountToken token ? token.IsInGroup : _=>false;
    private static bool Allowed(ClaimsPrincipal user,MonitoringView view,Func<string,bool> member)=>user.Identity?.IsAuthenticated==true && (user.IsInRole("Administrator") || view.Everyone || view.GroupSids.Any(member));
    public IReadOnlySet<string> VisibleKinds(ClaimsPrincipal user,Func<string,bool>? member=null)=>Read().Views.Where(x=>Allowed(user,x,member??(_=>false))).Select(x=>x.Kind).ToHashSet(StringComparer.Ordinal);
    public IReadOnlyList<MonitoringView> Visible(ClaimsPrincipal user,string kind,Func<string,bool>? member=null)=>Read().Views.Where(x=>x.Kind==kind && Allowed(user,x,member??(_=>false))).OrderBy(x=>x.Name).ToArray();
    public MonitoringView Resolve(ClaimsPrincipal user,string kind,string? id,Func<string,bool>? member=null)
    {
        member??=_=>false; var config=Read();
        var visible=config.Views.Where(x=>x.Kind==kind && Allowed(user,x,member)).ToArray();
        if(id is not null) return visible.SingleOrDefault(x=>x.Id==id) ?? throw new UnauthorizedAccessException();
        foreach(var rule in config.Rules.Where(x=>x.Kind==kind && member(x.GroupSid))) { var match=visible.SingleOrDefault(x=>x.Id==rule.ViewId); if(match is not null) return match; }
        return visible.FirstOrDefault(x=>x.Id==(kind=="Map"?"default-map":"default-dashboard")) ?? visible.OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.Id,StringComparer.Ordinal).FirstOrDefault() ?? throw new UnauthorizedAccessException();
    }
    public ViewBanner Banner(MonitoringView view)=>view.Banner??Read().GlobalBanner;
    public IArgusRepository Scope(IArgusRepository repository,MonitoringView view)=>new ScopedRepository(repository,view);
    private sealed class ScopedRepository(IArgusRepository inner,MonitoringView view):IArgusRepository
    {
        public IReadOnlyList<WanLocationRecord> GetLocations()=>inner.GetLocations().Where(x=>view.AllLocations || view.LocationIds.Contains(x.Id)).ToArray();
        public IReadOnlyList<ManagedNodeRecord> GetNodes() { var ids=GetLocations().SelectMany(x=>x.Nodes).Select(x=>x.SolarWindsNodeId).ToHashSet(); return inner.GetNodes().Where(x=>ids.Contains(x.Node.SolarWindsNodeId)).ToArray(); }
        public Task UpsertSolarWindsNodeAsync(Argus.Web.Domain.SolarWindsNode n,CancellationToken ct=default)=>throw new UnauthorizedAccessException();
        public Task<int> CreateLocationAsync(string n,string d,decimal lat,decimal lon,CancellationToken ct=default)=>throw new UnauthorizedAccessException();
        public Task AssignNodeToLocationAsync(int n,int l,CancellationToken ct=default)=>throw new UnauthorizedAccessException();
        public Task UpdateNodeAnnotationAsync(int n,string? f,string? notes,CancellationToken ct=default)=>throw new UnauthorizedAccessException();
    }
}
