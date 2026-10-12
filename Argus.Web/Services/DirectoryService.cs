using System.Text.Json;
using Argus.Web.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
namespace Argus.Web.Services;
public sealed class DirectoryService(ArgusDbContext db, ILdapClient client, IDataProtectionProvider protection, DirectoryRuntimeOptions runtime) : IDirectoryAuthenticator
{
    public const string ConfigKey = "Directory:Configuration";
    public const string SecretKey = "Directory:ProtectedBindPassword";
    private readonly IDataProtector protector = protection.CreateProtector("Argus.Directory.BindPassword.v1");
    public async Task<DirectoryConfiguration> GetAsync() => JsonSerializer.Deserialize<DirectoryConfiguration>((await db.Settings.FindAsync(ConfigKey))?.Value ?? "null") ?? new();
    public async Task<bool> HasSecretAsync() => await db.Settings.AnyAsync(x => x.Key == SecretKey);
    private async Task<string> SecretAsync() => protector.Unprotect((await db.Settings.FindAsync(SecretKey))?.Value ?? throw new InvalidOperationException("Directory credentials not configured."));
    private async Task DemandAdminAsync(int id) { if (!await db.Users.AnyAsync(x => x.Id == id && x.IsActive && !x.DirectoryDisabled && x.RoleId == 3)) throw new UnauthorizedAccessException(); }
    private async Task SetAsync(string key, string value)
    {
        var setting = await db.Settings.FindAsync(key); if (setting is null) db.Settings.Add(new() { Key = key, Value = value }); else setting.Value = value;
    }
    public async Task SaveAsync(int actor, DirectoryConfiguration config, string? password)
    {
        await DemandAdminAsync(actor); config.Validate(runtime);
        if (password?.Length > 1024) throw new ArgumentException("Bind password maximum 1024 characters.");
        await IdentityMutationGate.Shared.WaitAsync();
        try {
            await DemandAdminAsync(actor);
            var previous = await GetAsync();
            var changed = previous.Destination != config.Destination;
            if (string.IsNullOrWhiteSpace(password) && (changed || !await HasSecretAsync())) throw new ArgumentException("Enter a new bind password when changing the directory destination or read account.");
            config.SourceId = changed ? Guid.NewGuid().ToString("N") : previous.SourceId;
            // This revokes users of the replaced source; new source requires a new import and explicit activation.
            if (changed) foreach (var user in await db.Users.Where(x => x.Source == "Directory" && x.DirectorySourceId == previous.SourceId).ToArrayAsync()) {
                user.IsActive = false; user.DirectoryDisabled = true; user.SecurityStamp = Guid.NewGuid().ToString("N");
            }
            await SetAsync(ConfigKey, JsonSerializer.Serialize(config));
            if (!string.IsNullOrWhiteSpace(password)) await SetAsync(SecretKey, protector.Protect(password));
            await db.SaveChangesAsync();
        } finally { IdentityMutationGate.Shared.Release(); }
    }
    public async Task<DirectoryResult> TestAsync(int actor, CancellationToken ct = default)
    {
        await DemandAdminAsync(actor);
        if (!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(90), ct)) return new(false, "Directory operations are busy. Try again.");
        try {
            await DemandAdminAsync(actor);
            var config = await GetAsync(); config.Validate(runtime); var snapshot = await client.SearchAsync(config, await SecretAsync(), ct);
            return snapshot.Complete ? new(true, $"Connection and complete search succeeded: {snapshot.Entries.Count} accounts found. No users changed.") : new(false, "Directory search was incomplete. No users changed.");
        } catch (Exception ex) when (ex is not OperationCanceledException) { return new(false, "Directory connection/search failed. Check host, TLS trust, bind credentials and attribute mappings. No users changed."); }
        finally { IdentityMutationGate.Shared.Release(); }
    }
    public async Task<DirectoryResult> ImportAsync(int actor, CancellationToken ct = default)
    {
        await DemandAdminAsync(actor);
        if (!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(90), ct)) return new(false, "Directory operations are busy. Try again.");
        try {
            await DemandAdminAsync(actor);
            var config = await GetAsync(); config.Validate(runtime);
            var snapshot = await client.SearchAsync(config, await SecretAsync(), ct);
            if (!snapshot.Complete) return new(false, "Directory search was incomplete. No users changed.");
            // Validate the entire snapshot before writing anything, including profile lengths and duplicate keys.
            var keys = new HashSet<string>(StringComparer.Ordinal); var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in snapshot.Entries) {
                if (string.IsNullOrWhiteSpace(entry.Username) || entry.Username.Length > 256 || entry.DisplayName.Length > 256 || entry.Email?.Length > 256 || entry.Upn?.Length > 256 || entry.Dn.Length > 2048 || entry.ObjectId.Length is < 1 or > 256 || !keys.Add(AccountService.Normalize(entry.Username)) || !ids.Add(entry.ObjectId)) throw new InvalidOperationException("Invalid directory snapshot.");
            }
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
            var users = await db.Users.ToListAsync(ct); var created = 0; var updated = 0; var disabled = 0; var collisions = 0;
            foreach (var entry in snapshot.Entries) {
                var key = AccountService.Normalize(entry.Username);
                var user = users.SingleOrDefault(x => x.Source == "Directory" && x.DirectorySourceId == config.SourceId && string.Equals(x.DirectoryObjectId, entry.ObjectId, StringComparison.OrdinalIgnoreCase));
                if (users.Any(x => x != user && x.NormalizedUsername == key)) {
                    collisions++;
                    // The immutable identity matched, but its username is no longer admissible.
                    // Revoke it without modifying the account that already owns the username.
                    if (user is not null) {
                        if (user.IsActive) disabled++;
                        user.IsActive = false; user.DirectoryDisabled = true; user.SecurityStamp = Guid.NewGuid().ToString("N");
                    }
                    continue;
                }
                if (user is null) {
                    user = new() { Source = "Directory", DirectorySourceId = config.SourceId, DirectoryObjectId = entry.ObjectId, RoleId = 1, IsActive = false }; db.Users.Add(user); users.Add(user); created++;
                } else updated++;
                user.UserKey = entry.Username.Trim(); user.NormalizedUsername = key; user.DisplayName = entry.DisplayName; user.Email = entry.Email; user.DirectoryUpn = entry.Upn; user.DirectoryDn = entry.Dn;
                user.DirectoryDisabled = entry.Disabled; user.PasswordHash = null;
                if (entry.Disabled && user.IsActive) { user.IsActive = false; disabled++; }
                user.SecurityStamp = Guid.NewGuid().ToString("N");
            }
            foreach (var user in users.Where(x => x.Source == "Directory" && x.DirectorySourceId == config.SourceId && !ids.Contains(x.DirectoryObjectId ?? ""))) {
                if (user.IsActive) disabled++; user.IsActive = false; user.DirectoryDisabled = true; user.SecurityStamp = Guid.NewGuid().ToString("N");
            }
            await db.SaveChangesAsync(ct); if (transaction is not null) await transaction.CommitAsync(ct);
            return new(true, $"Import complete: {created} added, {updated} updated, {disabled} disabled, {collisions} username collisions skipped. New accounts are disabled View pending administrator activation.", created, updated, disabled, collisions);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            db.ChangeTracker.Clear(); return new(false, "Directory import failed. Verify connection, mapping and database permissions. No incomplete search is applied; a database commit failure requires operator verification.");
        } finally { IdentityMutationGate.Shared.Release(); }
    }
    public async Task<bool> AuthenticateAsync(ArgusUserEntity user, string password, CancellationToken ct = default)
    {
        if (user.Source != "Directory" || !user.IsActive || user.DirectoryDisabled || string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(user.DirectoryDn) || string.IsNullOrWhiteSpace(user.DirectoryObjectId)) return false;
        try {
            var config = await GetAsync(); config.Validate(runtime);
            if (user.DirectorySourceId != config.SourceId) return false;
            return await client.AuthenticateAsync(config, await SecretAsync(), user, password, ct);
        } catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }
}
