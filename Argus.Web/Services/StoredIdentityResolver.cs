using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
namespace Argus.Web.Services;
public sealed class StoredIdentityResolver(ArgusDbContext db)
{
    public async Task<ClaimsPrincipal> ResolveAsync(ClaimsPrincipal principal)
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        if (principal.Identity?.IsAuthenticated != true || !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return anonymous;
        var stamp = principal.FindFirstValue("argus:stamp");
        if (string.IsNullOrEmpty(stamp)) return anonymous;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Source == "Local" && x.IsActive && !x.DirectoryDisabled);
        if (user is null || user.SecurityStamp != stamp || AccountService.RoleName(user.RoleId) is null) return anonymous;
        return AccountService.Principal(user);
    }
}
