using Argus.Web.Data;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;

namespace Argus.Web.Services;

public sealed record ResolvedWindowsGroup(string Sid, string Name);
public sealed record WindowsGroupMapping(string Sid, string Name, int RoleId);
public interface IWindowsGroupLookup { ResolvedWindowsGroup Resolve(string nameOrSid); }

public static class WindowsSid
{
    // Domain/machine SID form only. Built-in/Everyone/Authenticated Users are not admission groups.
    public static string Normalize(string? value)
    {
        var parts = (value ?? "").Trim().Split('-');
        if (parts.Length != 8 || !parts[0].Equals("S", StringComparison.OrdinalIgnoreCase) || parts[1] != "1" || parts[2] != "5" || parts[3] != "21")
            throw new ArgumentException("Use a domain security-group name (DOMAIN\\group) or domain group SID.");
        var ids = new uint[4];
        for (var i = 0; i < ids.Length; i++)
            if (!uint.TryParse(parts[i + 4], NumberStyles.None, CultureInfo.InvariantCulture, out ids[i])) throw new ArgumentException("Invalid domain SID.");
        return "S-1-5-21-" + string.Join('-', ids);
    }
}

public sealed class WindowsGroupMappingService(ArgusDbContext db, IWindowsGroupLookup lookup)
{
    public const string Prefix = "Windows:Group:";
    public async Task<IReadOnlyList<WindowsGroupMapping>> ReadAsync(CancellationToken ct = default)
    {
        var rows = await db.Settings.AsNoTracking().Where(x => x.Key.StartsWith(Prefix) && x.Value != "").OrderBy(x => x.Key).Take(101).Select(x => new { x.Key, x.Value }).ToArrayAsync(ct);
        if (rows.Length > 100) throw new InvalidOperationException("Windows group configuration requires administrator review.");
        try
        {
            return rows.Select(row =>
            {
                var mapping = JsonSerializer.Deserialize<WindowsGroupMapping>(row.Value) ?? throw new ArgumentException();
                if (WindowsSid.Normalize(mapping.Sid) != mapping.Sid || row.Key != Prefix + mapping.Sid || AccountService.RoleName(mapping.RoleId) is null
                    || string.IsNullOrWhiteSpace(mapping.Name) || mapping.Name.Length > 256 || mapping.Name.Any(char.IsControl)) throw new ArgumentException();
                return mapping;
            }).ToArray();
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        { throw new InvalidOperationException("Windows group configuration requires administrator review."); }
    }
    private async Task DemandAsync(int actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == actor && x.IsActive && !x.DirectoryDisabled && x.RoleId == 3 && (x.Source == "Local" || x.Source == "Windows"), ct)) throw new UnauthorizedAccessException();
    }
    public async Task AddAsync(int actor, string? name, int roleId, CancellationToken ct = default)
    {
        await DemandAsync(actor, ct);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || name.Any(char.IsControl) || AccountService.RoleName(roleId) is null) throw new ArgumentException("Enter a domain group and a valid Argus role.");
        // Native resolution must classify the SID as a group, never a user or broad built-in principal.
        ResolvedWindowsGroup resolved;
        try { resolved = lookup.Resolve(name.Trim()); }
        catch (Exception error) when (error is not OperationCanceledException)
        { throw new ArgumentException("The domain security group could not be validated. Group lookup requires a domain-connected Windows host; check the group name or SID."); }
        var sid = WindowsSid.Normalize(resolved.Sid);
        if (string.IsNullOrWhiteSpace(resolved.Name) || resolved.Name.Length > 256 || resolved.Name.Any(char.IsControl)) throw new ArgumentException("Invalid group name.");
        await ChangeAsync(actor, async () =>
        {
            var rows = await ReadAsync(ct);
            if (rows.Count >= 100 && rows.All(x => x.Sid != sid)) throw new ArgumentException("At most 100 group mappings are supported.");
            var key = Prefix + sid;
            var row = await db.Settings.FindAsync([key], ct);
            if (row is null) { row = new() { Key = key, Description = "Windows security-group to Argus role mapping." }; db.Settings.Add(row); }
            row.Value = JsonSerializer.Serialize(new WindowsGroupMapping(sid, resolved.Name, roleId));
        }, ct);
    }
    public async Task RemoveAsync(int actor, string? sid, CancellationToken ct = default)
    {
        await DemandAsync(actor, ct);
        var key = Prefix + WindowsSid.Normalize(sid);
        // Runtime Settings permissions intentionally omit DELETE. Empty values are revoked grants,
        // excluded before the active-mapping bound and safely replaced when the SID is added again.
        await ChangeAsync(actor, async () => { var row = await db.Settings.FindAsync([key], ct); if (row is not null) row.Value = ""; }, ct);
    }
    private async Task ChangeAsync(int actor, Func<Task> change, CancellationToken ct)
    {
        if (!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(30), ct)) throw new InvalidOperationException("Account operations are busy.");
        try
        {
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
            await DemandAsync(actor, ct);
            if (!await db.Users.AnyAsync(x => x.Source == "Local" && x.RoleId == 3 && x.IsActive && !x.DirectoryDisabled && x.PasswordHash != null, ct))
                throw new ArgumentException("Keep an active password-backed local recovery administrator before configuring Windows access.");
            await change(); await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        finally { IdentityMutationGate.Shared.Release(); }
    }
}

// Created only by the native Windows boundary in production; test fixtures inject synthetic tokens explicitly.
public sealed record WindowsAccountToken(string Sid, string Name, Func<string, bool> IsInGroup);
public sealed class WindowsSignInService(ArgusDbContext db, WindowsGroupMappingService mappings)
{
    public async Task<ClaimsPrincipal?> ResolveAsync(WindowsAccountToken token, CancellationToken ct = default)
    {
        var sid = WindowsSid.Normalize(token.Sid);
        var name = token.Name.Trim();
        if (name.Length is < 1 or > 256 || name.Any(char.IsControl) || !name.Contains('\\')) return null;
        if (!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(30), ct)) return null;
        try
        {
            var roles = (await mappings.ReadAsync(ct)).Where(x => token.IsInGroup(x.Sid)).Select(x => x.RoleId).ToArray();
            if (roles.Length == 0) return null;
            var role = roles.Max();
            var user = await db.Users.SingleOrDefaultAsync(x => x.Source == "Windows" && x.DirectorySourceId == "Windows" && x.DirectoryObjectId == sid, ct);
            if (user is not null && (!user.IsActive || user.DirectoryDisabled)) return null;
            var normalized = AccountService.Normalize(name);
            var existingId = user?.Id ?? 0;
            if (await db.Users.AnyAsync(x => x.NormalizedUsername == normalized && x.Id != existingId, ct)) return null;
            if (user is null)
            {
                user = new() { Source = "Windows", DirectorySourceId = "Windows", DirectoryObjectId = sid, UserKey = name, NormalizedUsername = normalized, DisplayName = name, RoleId = role };
                db.Users.Add(user);
            }
            else
            {
                if (user.DisplayName == user.UserKey) user.DisplayName = name;
                user.UserKey = name; user.NormalizedUsername = normalized;
                if (user.RoleId != role) { user.RoleId = role; user.SecurityStamp = Guid.NewGuid().ToString("N"); }
            }
            await db.SaveChangesAsync(ct);
            var principal = AccountService.Principal(user);
            return new ClaimsPrincipal(new ClaimsIdentity(principal.Claims, "ArgusWindows"));
        }
        catch { db.ChangeTracker.Clear(); throw; }
        finally { IdentityMutationGate.Shared.Release(); }
    }
}
