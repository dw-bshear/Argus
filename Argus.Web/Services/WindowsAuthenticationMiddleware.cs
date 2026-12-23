using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Server.IISIntegration;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;

namespace Argus.Web.Services;

public sealed class WindowsAuthenticationOptions
{
    public bool Enabled { get; init; }
}

public sealed class NativeWindowsGroupLookup : IWindowsGroupLookup
{
    public ResolvedWindowsGroup Resolve(string nameOrSid)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return ResolveWindows(nameOrSid);
    }
    [SupportedOSPlatform("windows")]
    private static ResolvedWindowsGroup ResolveWindows(string value)
    {
        SecurityIdentifier sid;
        if (value.StartsWith("S-", StringComparison.OrdinalIgnoreCase)) sid = new SecurityIdentifier(WindowsSid.Normalize(value));
        else
        {
            if (value.Split('\\').Length != 2) throw new ArgumentException("Use DOMAIN\\group.");
            sid = (SecurityIdentifier)new NTAccount(value).Translate(typeof(SecurityIdentifier));
        }
        var canonical = WindowsSid.Normalize(sid.Value);
        var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0);
        uint nameLength = 0, domainLength = 0;
        LookupAccountSid(null, bytes, null, ref nameLength, null, ref domainLength, out _);
        if (nameLength is < 1 or > 257 || domainLength is < 1 or > 257) throw new ArgumentException("Group resolution failed.");
        var name = new StringBuilder((int)nameLength); var domain = new StringBuilder((int)domainLength);
        if (!LookupAccountSid(null, bytes, name, ref nameLength, domain, ref domainLength, out var use)
            || use is not (2 or 4) || domain.ToString().Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use an AD group, not a user, computer, local machine group or built-in principal.");
        return new(canonical, domain + "\\" + name);
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupAccountSid(string? system, byte[] sid, StringBuilder? name, ref uint nameLength, StringBuilder? domain, ref uint domainLength, out int use);
}

public interface IWindowsTokenReader
{
    Task<WindowsAccountToken?> ReadAsync(HttpContext context);
}
public sealed class NativeWindowsTokenReader : IWindowsTokenReader
{
    public async Task<WindowsAccountToken?> ReadAsync(HttpContext context)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var schemes = context.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
        if (await schemes.GetSchemeAsync(IISDefaults.AuthenticationScheme) is null) return null;
        var result = await context.AuthenticateAsync(IISDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Principal?.Identity is not WindowsIdentity { IsAuthenticated: true, User: not null } identity
            || identity.Name.Split('\\')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return null;
        return ReadWindows(identity);
    }
    [SupportedOSPlatform("windows")]
    private static WindowsAccountToken ReadWindows(WindowsIdentity identity)
    {
        var principal = new WindowsPrincipal(identity);
        // CheckTokenMembership ignores deny-only/disabled group SIDs. Never trust posted roles/group claims.
        return new(identity.User!.Value, identity.Name, sid => principal.IsInRole(new SecurityIdentifier(sid)));
    }
}

public sealed class WindowsAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, WindowsAuthenticationOptions options, IWindowsTokenReader reader, WindowsSignInService signin)
    {
        context.Response.Headers.CacheControl = "no-store";
        // Only the local cookie scheme has already undergone StoredIdentityResolver validation.
        if (context.User.Identity?.IsAuthenticated == true && context.User.Identity.AuthenticationType == CookieAuthenticationDefaults.AuthenticationScheme
            && context.User.HasClaim("argus:admitted", "true")) { await next(context); return; }
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        var path = context.Request.Path;
        var recoveryPath = HtmlEncoder.Default.Encode(context.Request.PathBase.Add("/LocalLogin").ToUriComponent());
        if (!options.Enabled || path.StartsWithSegments("/LocalLogin") || path.StartsWithSegments("/SignedOut")
            || path.StartsWithSegments("/AccessDenied") || path.StartsWithSegments("/Error")
            || path.StartsWithSegments("/css") || path.StartsWithSegments("/js") || path.StartsWithSegments("/images") || path.StartsWithSegments("/lib"))
        { await next(context); return; }
        try
        {
            var token = await reader.ReadAsync(context);
            if (token is not null)
            {
                var admitted = await signin.ResolveAsync(token, context.RequestAborted);
                if (admitted is null)
                {
                    // Authenticated but unmapped/disabled is a denial, never another automatic challenge.
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync($"<!doctype html><html><title>Access denied · Argus</title><h1>Access denied</h1><p>Contact your Argus administrator for access.</p><a href=\"{recoveryPath}\">Local recovery sign in</a></html>");
                    return;
                }
                context.User = admitted;
                context.Items[MonitoringViewService.NativeTokenKey] = token;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync($"Windows sign-in is unavailable. Use {recoveryPath} for local recovery access.");
            return;
        }
        await next(context);
    }
}
