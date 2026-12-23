using System.Security.Claims;
using Argus.Web.Pages;
using Argus.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Argus.Tests;

public class NodeInventoryAccessTests
{
    [Theory]
    [InlineData(typeof(InventoryModel))]
    [InlineData(typeof(LocationsModel))]
    [InlineData(typeof(NodesModel))]
    public void Canonical_and_legacy_inventory_endpoints_require_administrator_policy(Type page)
    {
        var policies = page.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>();
        Assert.Contains(policies, policy => policy.Policy == ArgusPolicies.AdministratorOnly);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("View")]
    [InlineData("User")]
    [InlineData("3")]
    public void Canonical_and_legacy_gets_deny_nonadministrators_before_loading_data(string? role)
    {
        var user = role is null ? new ClaimsPrincipal() : new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, "Test"));
        var context = new PageContext { HttpContext = new DefaultHttpContext { User = user } };
        Assert.IsType<ForbidResult>(new InventoryModel(null!, null!, null!) { PageContext = context }.OnGet());
        Assert.IsType<ForbidResult>(new LocationsModel(null!, null!, null!) { PageContext = context }.OnGet());
        Assert.IsType<ForbidResult>(new NodesModel { PageContext = context }.OnGet());
    }

    [Fact]
    public async Task Unauthenticated_administrator_claim_cannot_open_or_mutate_inventory()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Administrator") }));
        var context = new PageContext { HttpContext = new DefaultHttpContext { User = user } };
        var page = new InventoryModel(null!, null!, null!) { PageContext = context };
        Assert.IsType<ForbidResult>(page.OnGet());
        Assert.IsType<ForbidResult>(await page.OnPostSaveLocationAsync(null, "Forged", "", 0, 0, true));
    }
}
