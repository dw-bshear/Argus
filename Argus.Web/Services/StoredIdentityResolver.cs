using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
namespace Argus.Web.Services;
public sealed class StoredIdentityResolver(ArgusDbContext db)
{
    public async Task<ClaimsPrincipal> ResolveAsync(ClaimsPrincipal principal)
    {
        var identity = principal.Identity;
        if (identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(identity.Name)) return new ClaimsPrincipal(new ClaimsIdentity());
        var key = identity.Name.Trim().ToUpperInvariant();
        var user = await db.Users.AsNoTracking().Include(x => x.Role).SingleOrDefaultAsync(x => x.UserKey.ToUpper() == key && x.IsActive);
        // Never inherit Windows group role claims; the Argus database is the role authority.
        var claims = new List<Claim> { new(ClaimTypes.Name, identity.Name) };
        var role = user?.Role.Name switch { "Viewer" => "Viewer", "Location Manager" => "LocationManager", "Administrator" => "Administrator", _ => null };
        if (role is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
            claims.Add(new Claim("argus:admitted", "true"));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, identity.AuthenticationType));
    }
}
