using Argus.Web.Data;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;

namespace Argus.Tests;

public class MonitoringWindowsHttpTests
{
    private const string Admission="S-1-5-21-1-2-3-1000", Restricted="S-1-5-21-1-2-3-1001";
    private const string DashboardOnly="S-1-5-21-1-2-3-1002", MapOnly="S-1-5-21-1-2-3-1003";
    private sealed class Lookup:IWindowsGroupLookup { public ResolvedWindowsGroup Resolve(string s)=>new(s,@"EXAMPLE\"+s); }
    private sealed class Reader:IWindowsTokenReader
    {
        public bool RestrictedMember {get;set;}
        public bool DashboardMember {get;set;}
        public bool MapMember {get;set;}
        public bool Available {get;set;}=true;
        public Task<WindowsAccountToken?> ReadAsync(HttpContext context)=>Task.FromResult<WindowsAccountToken?>(Available ? new("S-1-5-21-1-2-3-2000",@"EXAMPLE\view-fixture",s=>s==Admission || (RestrictedMember && s==Restricted) || (DashboardMember && s==DashboardOnly) || (MapMember && s==MapOnly)) : null);
    }
    [Fact] public async Task Actual_razor_routes_use_native_membership_each_request_not_a_stale_cookie_or_claim()
    {
        // Kestrel/Razor/auth are real. The native Windows token reader is synthetic on Linux.
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {ApplicationName=typeof(IndexModel).Assembly.FullName,EnvironmentName="Development"});
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o=>o.Listen(IPAddress.Loopback,0));
        builder.Services.AddRazorPages(o=>o.Conventions.AllowAnonymousToPage("/SignedOut")).AddApplicationPart(typeof(IndexModel).Assembly);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o=>o.AccessDeniedPath="/AccessDenied");
        builder.Services.AddAuthorization(o=> {o.FallbackPolicy=new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("argus:admitted","true").Build();o.AddPolicy(ArgusPolicies.AdministratorOnly,p=>p.RequireRole("Administrator"));});
        var database=Guid.NewGuid().ToString();
        builder.Services.AddDbContext<ArgusDbContext>(o=>o.UseInMemoryDatabase(database));
        builder.Services.AddScoped<IArgusRepository,EfArgusRepository>();
        builder.Services.AddScoped<MonitoringViewService>();
        builder.Services.AddScoped<AccountService>();
        builder.Services.AddScoped<Microsoft.AspNetCore.Identity.IPasswordHasher<ArgusUserEntity>,Microsoft.AspNetCore.Identity.PasswordHasher<ArgusUserEntity>>();
        builder.Services.AddSingleton(new SwisOptions());
        builder.Services.AddHttpClient<SwisClient>();
        builder.Services.AddScoped<SolarWindsSyncService>();
        builder.Services.AddScoped<WindowsGroupMappingService>();
        builder.Services.AddScoped<WindowsSignInService>();
        builder.Services.AddSingleton<IWindowsGroupLookup,Lookup>();
        builder.Services.AddSingleton(new WindowsAuthenticationOptions{Enabled=true});
        var reader=new Reader(); builder.Services.AddSingleton<IWindowsTokenReader>(reader);
        await using var app=builder.Build();
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
            db.Users.Add(new(){Id=1,UserKey="admin",NormalizedUsername="ADMIN",RoleId=3});
            db.Locations.Add(new(){Id=10,Name="Allowed marker",Latitude=10,Longitude=10});
            db.Locations.Add(new(){Id=20,Name="HIDDEN marker",Latitude=20,Longitude=20});
            foreach(var sid in new[]{Admission,Restricted,DashboardOnly,MapOnly}) db.Settings.Add(new(){Key=WindowsGroupMappingService.Prefix+sid,Value=JsonSerializer.Serialize(new WindowsGroupMapping(sid,@"EXAMPLE\"+sid,1))});
            await db.SaveChangesAsync();
            var views=scope.ServiceProvider.GetRequiredService<MonitoringViewService>();var c=views.Read();c.Views.ForEach(x=>x.Everyone=false);
            c.Views.Add(new(){Id="native-dashboard",Kind="Dashboard",Name="Native dashboard",GroupSids=[Restricted,DashboardOnly],LocationIds=[10]});
            c.Views.Add(new(){Id="native-map",Kind="Map",Name="Native map",GroupSids=[Restricted,MapOnly],LocationIds=[10]});
            c.Rules.Add(new(){Kind="Dashboard",GroupSid=Restricted,ViewId="native-dashboard"});
            c.Rules.Add(new(){Kind="Map",GroupSid=Restricted,ViewId="native-map"});
            await views.SaveAsync(1,c,0);
        }
        app.UseRouting();app.UseAuthentication();app.UseMiddleware<WindowsAuthenticationMiddleware>();app.UseAuthorization();app.MapRazorPages();
        await app.StartAsync();
        try
        {
            var url=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()}){BaseAddress=new Uri(url)};
            async Task AssertMenu(bool dashboard, bool map, bool administrator=false)
            {
                var body=await client.GetStringAsync("/Account/Password");
                var brand=System.Text.RegularExpressions.Regex.Match(body,"<a[^>]*class=\"navbar-brand brand\"[^>]*>").Value;
                Assert.Contains($"href=\"{(dashboard ? "/" : map ? "/Map" : "/Account/Password")}\"",brand);
                var start=body.IndexOf("id=\"argusNav\"",StringComparison.Ordinal);
                Assert.True(start>=0);
                var menu=body[start..body.IndexOf("</nav>",start,StringComparison.Ordinal)];
                foreach(var (path,visible) in new[]{("/",dashboard),("/Map",map),("/Inventory",administrator),("/Admin/Settings",administrator),("/Admin/MapTiles",administrator),("/Account/Password",true)})
                    Assert.Equal(visible,menu.Contains($"href=\"{path}\"",StringComparison.Ordinal));
                Assert.Contains("Sign out",menu);
                Assert.DoesNotContain("Sign in",menu);
            }
            await AssertMenu(false,false);
            reader.DashboardMember=true;
            await AssertMenu(true,false);
            reader.DashboardMember=false;reader.MapMember=true;
            await AssertMenu(false,true);
            reader.MapMember=false;
            foreach(var route in new[]{"/","/Map","/?view=native-dashboard","/Map?view=native-map"})
            {
                using var denied=await client.GetAsync(route);Assert.Equal(HttpStatusCode.Redirect,denied.StatusCode);Assert.Contains("/AccessDenied",denied.Headers.Location!.OriginalString);
            }
            reader.RestrictedMember=true;
            await AssertMenu(true,true);
            foreach(var route in new[]{"/","/Map"})
            {
                using var allowed=await client.GetAsync(route);Assert.Equal(HttpStatusCode.OK,allowed.StatusCode);
                var body=await allowed.Content.ReadAsStringAsync();Assert.Contains("native-",body);Assert.DoesNotContain("HIDDEN marker",body);
                if(route=="/") Assert.Contains("Allowed marker",body);
            }
            // Same HttpClient/cookies, fresh native-token membership: access disappears immediately.
            reader.RestrictedMember=false;
            await AssertMenu(false,false);
            using var revoked=await client.GetAsync("/?view=native-dashboard");
            Assert.Equal(HttpStatusCode.Redirect,revoked.StatusCode);Assert.Contains("/AccessDenied",revoked.Headers.Location!.OriginalString);
            Assert.DoesNotContain("Allowed marker",await revoked.Content.ReadAsStringAsync());
            // Exercise repeated ordered-rule fields through the actual Razor binder and antiforgery.
            using(var scope=app.Services.CreateScope())
            {
                var db=scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
                db.Settings.Single(x=>x.Key==WindowsGroupMappingService.Prefix+Admission).Value=JsonSerializer.Serialize(new WindowsGroupMapping(Admission,@"EXAMPLE\Admins",3));
                await db.SaveChangesAsync();
            }
            var settings=await client.GetStringAsync("/Admin/Settings");
            await AssertMenu(true,true,administrator:true);
            var token=WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(settings,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(token);
            var fields=new List<KeyValuePair<string,string>> {
                new("__RequestVerificationToken",token),new("revision","1"),new("kind","Dashboard"),
                new("ruleGroups",Restricted),new("ruleViews","native-dashboard"),new("priorities","10"),
                new("ruleGroups",Admission),new("ruleViews","default-dashboard"),new("priorities","1"),
                new("ruleGroups",""),new("ruleViews",""),new("priorities","2") };
            using var saved=await client.PostAsync("/Admin/Settings?handler=SaveViewRules",new FormUrlEncodedContent(fields));
            Assert.Equal(HttpStatusCode.Redirect,saved.StatusCode);
            Assert.EndsWith("#settings-dashboards",saved.Headers.Location!.OriginalString);
            using(var scope=app.Services.CreateScope())
            {
                var config=scope.ServiceProvider.GetRequiredService<MonitoringViewService>().Read();
                Assert.Equal(new[]{"default-dashboard","native-dashboard"},config.Rules.Where(x=>x.Kind=="Dashboard").Select(x=>x.ViewId));
                Assert.Equal("native-map",Assert.Single(config.Rules,x=>x.Kind=="Map").ViewId);
                Assert.Equal(2,config.Revision);
            }
            settings=await client.GetStringAsync("/Admin/Settings");
            token=WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(settings,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            fields=new() {new("__RequestVerificationToken",token),new("revision","2"),new("viewId","native-dashboard"),new("viewName","Native dashboard"),new("bannerMode","override"),
                new("locationIds","10"),new("locationIds","20"),new("groupSids",Admission),new("groupSids",Restricted)};
            using var selections=await client.PostAsync("/Admin/Settings?handler=SaveMonitoring",new FormUrlEncodedContent(fields));
            Assert.Equal(HttpStatusCode.Redirect,selections.StatusCode);
            using(var scope=app.Services.CreateScope())
            {
                var config=scope.ServiceProvider.GetRequiredService<MonitoringViewService>().Read();
                var view=Assert.Single(config.Views,x=>x.Id=="native-dashboard");
                Assert.Equal(new[]{10,20},view.LocationIds);Assert.Equal(new[]{Admission,Restricted},view.GroupSids);
                Assert.False(view.AllLocations);Assert.False(view.Everyone);Assert.NotNull(view.Banner);Assert.False(view.Banner.Enabled);
                Assert.Equal(3,config.Revision);
            }
            using(var scope=app.Services.CreateScope())
            {
                var db=scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
                db.Settings.Single(x=>x.Key==MonitoringViewService.MetadataKey).Value="null";
                await db.SaveChangesAsync();
            }
            await AssertMenu(true,true,administrator:true);
            using(var scope=app.Services.CreateScope())
            {
                var db=scope.ServiceProvider.GetRequiredService<ArgusDbContext>();
                db.Settings.Single(x=>x.Key==WindowsGroupMappingService.Prefix+Admission).Value=JsonSerializer.Serialize(new WindowsGroupMapping(Admission,@"EXAMPLE\Readers",1));
                await db.SaveChangesAsync();
            }
            await AssertMenu(false,false);
            reader.Available=false;
            var signedOut=await client.GetStringAsync("/SignedOut");
            Assert.DoesNotContain("id=\"argusNav\"",signedOut);
        }
        finally {await app.StopAsync();}
    }
}
