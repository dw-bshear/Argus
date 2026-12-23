using System.Security.Claims;
using Argus.Web.Pages;
using Argus.Web.Pages.Admin;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
namespace Argus.Tests;
public class HandlerBoundaryTests
{
    private static PageContext Context(string? role) => new() { HttpContext = new DefaultHttpContext { User = role is null ? new ClaimsPrincipal() : new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role,role) },"Test")) } };
    [Theory] [InlineData(null)] [InlineData("View")] [InlineData("User")] public async Task Location_handlers_deny_before_dependencies_or_writes(string? role)
    {
        var model=new LocationsModel(null!,null!,null!) { PageContext=Context(role) };
        Assert.IsType<ForbidResult>(await model.OnPostSaveLocationAsync(null,"Forged","",0,0,true));
        Assert.IsType<ForbidResult>(await model.OnPostAssignAsync(1,1));
        Assert.IsType<ForbidResult>(await model.OnPostAnnotateAsync(1,"Forged",""));
    }
    [Theory] [InlineData(null)] [InlineData("View")] [InlineData("User")] public async Task Integration_handlers_deny_before_dependencies_or_writes(string? role)
    {
        var model=new SettingsModel(null!,null!) { PageContext=Context(role) };
        Assert.IsType<ForbidResult>(await model.OnPostIntegrationAsync("https://example.com/Json/Query",60));
        Assert.IsType<ForbidResult>(await model.OnPostSyncAsync(CancellationToken.None));
    }
    [Theory] [InlineData(null)] [InlineData("View")] [InlineData("User")] public async Task Tile_handler_deny_before_import(string? role)
    {
        var model=new MapTilesModel(null!,null!) { PageContext=Context(role) };
        Assert.IsType<ForbidResult>(await model.OnPostAsync(CancellationToken.None));
    }
    [Fact] public void Windows_logout_does_not_require_absent_cookie_handler()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../Argus.Web/Pages"));
        Assert.Contains("GetSchemeAsync",File.ReadAllText(Path.Combine(root,"Logout.cshtml.cs")));
    }
    [Theory] [InlineData(null)] [InlineData("View")] [InlineData("User")]
    public async Task Database_handlers_deny_before_probe_or_file_access(string? role)
    {
        var model = new SettingsModel(null!, null!) { PageContext = Context(role) };
        Assert.IsType<ForbidResult>(await model.OnPostTestDatabaseAsync(new(), "fixture-secret", default));
        Assert.IsType<ForbidResult>(await model.OnPostSaveDatabaseAsync(new(), "fixture-secret", default));
    }
}
