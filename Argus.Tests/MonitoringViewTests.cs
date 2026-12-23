using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Argus.Tests;
public class MonitoringViewTests
{
    private const string Sid = "S-1-5-21-111-222-333-1001";
    private static ArgusDbContext Db()
    {
        var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new() { Id=1, RoleId=3, UserKey="admin", NormalizedUsername="ADMIN" });
        db.Settings.Add(new() { Key=WindowsGroupMappingService.Prefix+Sid, Value=System.Text.Json.JsonSerializer.Serialize(new WindowsGroupMapping(Sid,@"EXAMPLE\Readers",1)) });
        db.Locations.Add(new() { Id=10, Name="Allowed" }); db.Locations.Add(new() { Id=20, Name="Hidden" }); db.SaveChanges(); return db;
    }
    private static ClaimsPrincipal User(bool admin=false) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier,"1"),new Claim(ClaimTypes.Role,admin?"Administrator":"View") },"fixture"));
    [Fact] public async Task Upgrade_defaults_preserve_access_and_content_but_new_views_default_deny()
    {
        using var db=Db(); var service=new MonitoringViewService(db);
        var config=service.Read(); Assert.Equal(new[]{"Default Dashboard","Default Map"},config.Views.Select(x=>x.Name));
        Assert.All(config.Views,x=> { Assert.True(x.Everyone); Assert.True(x.AllLocations); });
        config.Views.Add(new() { Id="restricted",Kind="Dashboard",Name="Restricted" }); await service.SaveAsync(1,config,0);
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(User(),"Dashboard","restricted"));
        Assert.Equal("restricted",service.Resolve(User(true),"Dashboard","restricted").Id);
    }
    [Theory]
    [InlineData("View")]
    [InlineData("User")]
    public async Task Map_visibility_requires_its_own_native_group_grant_not_dashboard_access_or_an_ordinary_role(string role)
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read();
        var map=c.Views.Single(x=>x.Kind=="Map");
        map.Everyone=false; map.GroupSids=[Sid]; map.AllLocations=false; map.LocationIds=[10];
        c.Views.Add(new(){Id="private-map",Kind="Map",Name="Private map"});
        await service.SaveAsync(1,c,0);
        var user=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Role,role),new Claim(ClaimTypes.GroupSid,Sid)},"cookie"));
        Assert.Single(service.Visible(user,"Dashboard"));
        Assert.Empty(service.Visible(user,"Map"));
        Assert.DoesNotContain("Map",service.VisibleKinds(user));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(user,"Map",null));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(user,"Map","default-map"));
        Func<string,bool> nativeMember=sid=>sid==Sid;
        Assert.Equal("default-map",Assert.Single(service.Visible(user,"Map",nativeMember)).Id);
        Assert.Contains("Map",service.VisibleKinds(user,nativeMember));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(user,"Map","private-map",nativeMember));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(user,"Map","default-dashboard",nativeMember));
        Assert.Equal("Allowed",Assert.Single(service.Scope(new EfArgusRepository(db),service.Resolve(user,"Map","default-map",nativeMember)).GetLocations()).Name);
        Assert.Contains(service.Visible(User(true),"Map"),view=>view.Id=="private-map");
    }

    [Fact] public async Task Ordered_group_defaults_are_independent_and_skip_inaccessible_targets_without_public_fallback()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var config=service.Read();
        config.Views.ForEach(x=>x.Everyone=false);
        config.Views.Add(new() { Id="east",Kind="Dashboard",Name="East",GroupSids=[Sid],LocationIds=[10] });
        config.Rules.Add(new(){Kind="Dashboard",GroupSid=Sid,ViewId="east"});
        await service.SaveAsync(1,config,0);
        Assert.Equal("east",service.Resolve(User(),"Dashboard",null,s=>s==Sid).Id);
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(User(),"Map",null,s=>s==Sid));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(User(),"Dashboard","default-dashboard",s=>s==Sid));
        var scoped=service.Scope(new EfArgusRepository(db),service.Resolve(User(),"Dashboard","east",s=>s==Sid));
        Assert.Equal("Allowed",Assert.Single(scoped.GetLocations()).Name);
        Assert.Equal(10,Assert.Single(scoped.GetLocations()).Id);
    }
    [Fact] public async Task Persistence_rejects_stale_revision_nonadmin_invalid_location_rule_and_palette_without_partial_write()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var config=service.Read(); await service.SaveAsync(1,config,0);
        Assert.Throws<ArgumentException>(()=> { var bad=service.Read(); bad.GlobalBanner.Background="url(evil)"; service.Validate(bad); });
        config=service.Read(); config.Views[0].LocationIds=[999];
        await Assert.ThrowsAsync<ArgumentException>(()=>service.SaveAsync(1,config,1));
        config=service.Read(); config.Rules.Add(new(){Kind="Map",GroupSid=Sid,ViewId="default-dashboard"});
        await Assert.ThrowsAsync<ArgumentException>(()=>service.SaveAsync(1,config,1));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.SaveAsync(1,service.Read(),0));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.SaveAsync(99,service.Read(),1));
        Assert.Equal(1,service.Read().Revision);
    }
    [Fact] public async Task Page_handlers_deny_direct_view_urls_and_filter_dashboard_counts_and_map_feed()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read();
        db.SolarWindsNodes.AddRange(new SolarWindsNodeEntity { SolarWindsNodeId=101,Caption="Allowed node",IpAddress="10.0.0.1" },new SolarWindsNodeEntity { SolarWindsNodeId=202,Caption="Hidden node",IpAddress="10.0.0.2" });
        db.NodeLocationAssignments.AddRange(new NodeLocationAssignmentEntity { SolarWindsNodeId=101,LocationId=10 },new NodeLocationAssignmentEntity { SolarWindsNodeId=202,LocationId=20 });
        db.SolarWindsNodes.Add(new() { SolarWindsNodeId=303,Caption="Unassigned hidden",IpAddress="10.0.0.3" });
        await db.SaveChangesAsync();
        c.Views[0].Everyone=false; c.Views[1].Everyone=false;
        c.Views.Add(new(){Id="east",Kind="Dashboard",Name="East",Everyone=true,LocationIds=[10]});
        c.Views.Add(new(){Id="east-map",Kind="Map",Name="East map",Everyone=true,LocationIds=[10]});
        await service.SaveAsync(1,c,0);
        var context=new Microsoft.AspNetCore.Mvc.RazorPages.PageContext { ViewData=new Microsoft.AspNetCore.Mvc.ViewFeatures.ViewDataDictionary(new Microsoft.AspNetCore.Mvc.ModelBinding.EmptyModelMetadataProvider(),new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary()), HttpContext=new DefaultHttpContext { User=User() } };
        var page=new Argus.Web.Pages.IndexModel(new EfArgusRepository(db),db){PageContext=context};
        Assert.IsType<Microsoft.AspNetCore.Mvc.ForbidResult>(page.OnGet("default-dashboard"));
        Assert.Empty(page.Dashboard.Locations);
        Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(page.OnGet("east"));
        Assert.Equal("Allowed",Assert.Single(page.Dashboard.Locations).Name);
        Assert.Equal(1,page.WorkQueue.TotalNodeCount);
        Assert.Equal(1,page.WorkQueue.AssignedNodeCount);
        Assert.Equal(0,page.WorkQueue.UnassignedNodeCount);
        var scoped=service.Scope(new EfArgusRepository(db),service.Resolve(User(),"Map","east-map"));
        Assert.Equal(101,Assert.Single(scoped.GetNodes()).Node.SolarWindsNodeId);
        var map=new Argus.Web.Pages.MapModel(new EfArgusRepository(db),service){PageContext=context};
        Assert.IsType<Microsoft.AspNetCore.Mvc.ForbidResult>(map.OnGet("default-map"));
        Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(map.OnGet("east-map"));
        Assert.Equal("Allowed",Assert.Single(map.Dashboard.Locations).Name);
    }
    [Fact] public void Ui_has_independent_selection_sticky_full_width_banner_and_settings_forms()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../Argus.Web"));
        string Read(string p)=>File.ReadAllText(Path.Combine(root,p));
        Assert.Contains("_MonitoringViews",Read("Pages/Admin/Settings.cshtml"));
        Assert.Contains("asp-page-handler=\"SaveMonitoring\"",Read("Pages/Admin/_MonitoringViews.cshtml"));
        Assert.Contains("data-banner-preview",Read("Pages/Admin/_BannerFields.cshtml"));
        Assert.Contains("_ViewSelector",Read("Pages/Index.cshtml"));
        Assert.Contains("_ViewSelector",Read("Pages/Map.cshtml"));
        Assert.Contains("SelectedView.Id",Read("Pages/Map.cshtml"));
        Assert.Contains("view-banner",Read("Pages/Shared/_Layout.cshtml"));
        Assert.Contains("position: sticky",Read("wwwroot/css/monitoring-views.css"));
        Assert.Contains("MonitoringViewService",Read("Program.cs"));
        Assert.DoesNotContain("Results.Ok(MapLocationFeed.Build(repository))",Read("Program.cs"));
    }
    [Fact] public async Task Multi_membership_rules_use_explicit_order_and_skip_denied_targets_without_cross_kind_inheritance()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read();
        c.Views.ForEach(x=>x.Everyone=false);
        c.Views.AddRange(new MonitoringView[] {
            new(){Id="alpha",Kind="Dashboard",Name="Alpha",GroupSids=[Sid]},
            new(){Id="beta",Kind="Dashboard",Name="Beta",Everyone=true},
            new(){Id="map-beta",Kind="Map",Name="Map beta",GroupSids=[Sid]} });
        c.Rules.AddRange(new ViewDefaultRule[]{
            new(){Kind="Dashboard",GroupSid=Sid,ViewId="default-dashboard"},
            new(){Kind="Dashboard",GroupSid=Sid,ViewId="beta"},
            new(){Kind="Dashboard",GroupSid=Sid,ViewId="alpha"},
            new(){Kind="Map",GroupSid=Sid,ViewId="map-beta"} });
        await service.SaveAsync(1,c,0);
        Assert.Equal("beta",service.Resolve(User(),"Dashboard",null,_=>true).Id);
        Assert.Equal("map-beta",service.Resolve(User(),"Map",null,_=>true).Id);
        Assert.Single(service.Visible(User(),"Dashboard")); // No native membership for a local reader.
        var forged=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.Role,"View"),new Claim(ClaimTypes.GroupSid,Sid)},"cookie"));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(forged,"Map",null));
        Assert.Throws<UnauthorizedAccessException>(()=>service.Resolve(new ClaimsPrincipal(),"Dashboard","beta"));
        c=service.Read(); (c.Rules[1],c.Rules[2])=(c.Rules[2],c.Rules[1]);
        await service.SaveAsync(1,c,1);
        Assert.Equal("alpha",service.Resolve(User(),"Dashboard",null,_=>true).Id);
    }
    [Fact] public async Task Version_storage_bounds_invalid_groups_and_empty_location_scope_fail_safely()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read();
        c.Version=2; Assert.Throws<ArgumentException>(()=>service.Validate(c)); c.Version=1;
        c.Views.Add(new(){Id="empty",Kind="Map",Name="Empty",Everyone=true});
        await service.SaveAsync(1,c,0);
        Assert.Empty(service.Scope(new EfArgusRepository(db),service.Resolve(User(),"Map","empty")).GetLocations());
        c=service.Read(); c.Views[0].GroupSids=["S-1-5-21-111-222-333-9999"];
        await Assert.ThrowsAsync<ArgumentException>(()=>service.SaveAsync(1,c,1));
        Assert.Equal(1,service.Read().Revision);
        c=service.Read(); c.GlobalBanner.Text=new string('a',241);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.SaveAsync(1,c,1));
    }
    [Fact] public async Task Removing_admission_mapping_does_not_lock_independent_banner_or_view_cleanup_forms()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read();
        c.Views[0].GroupSids=[Sid]; c.Views[1].GroupSids=[Sid];
        c.Rules.Add(new(){Kind="Map",GroupSid=Sid,ViewId="default-map"});
        await service.SaveAsync(1,c,0);
        db.Settings.Single(x=>x.Key==WindowsGroupMappingService.Prefix+Sid).Value=""; await db.SaveChangesAsync();
        c=service.Read(); c.GlobalBanner.Text="Independent banner edit";
        await service.SaveAsync(1,c,1);
        c=service.Read(); c.Views[0].GroupSids=[]; await service.SaveAsync(1,c,2);
        Assert.Equal(3,service.Read().Revision);
        c=service.Read(); c.Views[0].GroupSids=["S-1-5-21-111-222-333-9999"];
        await Assert.ThrowsAsync<ArgumentException>(()=>service.SaveAsync(1,c,3));
    }
    [Fact] public async Task Banner_inheritance_and_explicit_off_override_roundtrip_and_corruption_fails_closed()
    {
        using var db=Db(); var service=new MonitoringViewService(db); var c=service.Read(); c.GlobalBanner=new(){Enabled=true,Text="<script>marking</script>",Background="red",Foreground="white"};
        c.Views[1].Banner=new(){Enabled=false}; await service.SaveAsync(1,c,0);
        Assert.True(service.Banner(service.Read().Views[0]).Enabled); Assert.False(service.Banner(service.Read().Views[1]).Enabled);
        db.Settings.Single(x=>x.Key==MonitoringViewService.MetadataKey).Value="{broken}"; db.SaveChanges();
        Assert.Throws<InvalidOperationException>(()=>service.Read());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_metadata_with_retained_view_records_never_restores_unrestricted_defaults(bool tombstonesOnly)
    {
        using var db = Db();
        var service = new MonitoringViewService(db);
        var config = service.Read();
        config.Views.ForEach(view => view.Everyone = false);
        await service.SaveAsync(1, config, 0);

        // Model an incomplete database restore, not an application deletion path.
        db.Settings.Remove(db.Settings.Single(row => row.Key == MonitoringViewService.MetadataKey));
        if (tombstonesOnly)
            foreach (var row in db.Settings.Where(row => row.Key.StartsWith(MonitoringViewService.Prefix)))
                row.Value = "";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Throws<InvalidOperationException>(() => service.Read());
        Assert.Throws<InvalidOperationException>(() => service.Resolve(User(), "Dashboard", null));
        Assert.Throws<InvalidOperationException>(() => service.Resolve(User(), "Map", null));
    }
}
