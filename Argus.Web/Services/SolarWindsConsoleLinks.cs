using System.Globalization;
using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Argus.Web.Services;

// Scoped to the request: resolve configuration at most once, and never for general users.
public sealed class SolarWindsConsoleLinks(ArgusDbContext db)
{
    private bool loaded;
    private Uri? consoleUrl;

    public static Uri? ValidateConsoleUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length > 2048 || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !uri.IsWellFormedOriginalString() || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Use an HTTPS SolarWinds web-console origin (host and optional port only), without credentials, a path, query or fragment. Leave blank to disable links.");
        return uri;
    }

    public string? GetNodeUrl(ClaimsPrincipal user, int nodeId)
    {
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole("Administrator") || nodeId <= 0) return null;
        if (!loaded)
        {
            var value = db.Settings.AsNoTracking().SingleOrDefault(x => x.Key == ArgusSettingKeys.SolarWindsWebConsoleUrl)?.Value;
            try { consoleUrl = ValidateConsoleUrl(value); }
            catch (ArgumentException) { consoleUrl = null; }
            loaded = true;
        }
        // Only a fixed details path and numeric imported ID can affect the destination.
        // Never use API credentials, browser-supplied destinations or upstream absolute URLs.
        return consoleUrl is null ? null : new Uri(consoleUrl,
            "/Orion/NetPerfMon/NodeDetails.aspx?NetObject=N:" + nodeId.ToString(CultureInfo.InvariantCulture)).AbsoluteUri;
    }
}
