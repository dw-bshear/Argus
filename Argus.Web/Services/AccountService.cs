using System.Security.Claims;
using Argus.Web.Data;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Argus.Web.Services;

// Single-worker mutation serialization; SQL also uses a serializable transaction.
public static class IdentityMutationGate { public static readonly SemaphoreSlim Shared = new(1, 1); }
public sealed class AccountService(ArgusDbContext db, IPasswordHasher<ArgusUserEntity> hasher)
{
    private static readonly ArgusUserEntity Dummy = new();
    private static readonly string DummyHash = new PasswordHasher<ArgusUserEntity>().HashPassword(Dummy, Guid.NewGuid().ToString());
    public static string Normalize(string? value) => (value ?? "").Trim().ToUpperInvariant();
    public static string? RoleName(int id) => id switch { 1 => "View", 2 => "User", 3 => "Administrator", _ => null };
    public static ClaimsPrincipal Principal(ArgusUserEntity user) => new(new ClaimsIdentity(new[] {
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new Claim(ClaimTypes.Name, user.UserKey), new Claim("argus:stamp", user.SecurityStamp),
        new Claim(ClaimTypes.Role, RoleName(user.RoleId)!), new Claim("argus:admitted", "true")
    }, CookieAuthenticationDefaults.AuthenticationScheme));
    public async Task BootstrapAsync(string? initialPassword, Func<string?>? initialPasswordProvider = null)
    {
        await MutateAsync(async () => {
            // Existing admin username is never reset, activated or converted on startup.
            if (await db.Users.AnyAsync(x => x.NormalizedUsername == "ADMIN" || x.UserKey.ToUpper() == "ADMIN")) return;
            initialPassword ??= initialPasswordProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(initialPassword))
                throw new InvalidOperationException("Provision Authentication:InitialAdminPasswordFile or Authentication:InitialAdminPassword before creating the initial administrator outside Development.");
            ValidatePassword(initialPassword);
            var user = new ArgusUserEntity { UserKey = "admin", NormalizedUsername = "ADMIN", DisplayName = "Administrator", RoleId = 3 };
            user.PasswordHash = hasher.HashPassword(user, initialPassword); db.Users.Add(user); await db.SaveChangesAsync();
        });
    }
    public async Task<ArgusUserEntity?> LoginAsync(string? username, string? password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length > 1024 || Normalize(username).Length > 256) return null;
        ArgusUserEntity? result = null;
        await MutateAsync(async () => {
            var key = Normalize(username);
            var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedUsername == key, ct);
            if (user is null || user.Source != "Local" || !user.IsActive || user.DirectoryDisabled || RoleName(user.RoleId) is null || user.LockoutUntilUtc > DateTimeOffset.UtcNow) {
                hasher.VerifyHashedPassword(Dummy, DummyHash, password); return;
            }
            var verified = false;
            if (user.Source == "Local" && user.PasswordHash is not null) {
                var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
                verified = verification != PasswordVerificationResult.Failed;
                if (verification == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = hasher.HashPassword(user, password);
            }
            if (verified) { user.FailedLoginCount = 0; user.LockoutUntilUtc = null; result = user; }
            else { user.FailedLoginCount++; if (user.FailedLoginCount >= 5) { user.LockoutUntilUtc = DateTimeOffset.UtcNow.AddMinutes(15); user.FailedLoginCount = 0; } }
            await db.SaveChangesAsync(ct);
        }, ct);
        return result;
    }
    public async Task<int> CreateLocalAsync(int actorId, string? username, string? displayName, string? email, int roleId, string password)
    {
        var id = 0;
        await MutateAsync(async () => {
            await DemandAdminAsync(actorId); ValidateProfile(displayName, email, roleId); ValidatePassword(password);
            var name = username?.Trim() ?? ""; var key = Normalize(name);
            if (key.Length is < 1 or > 256 || name.Any(char.IsControl) || await db.Users.AnyAsync(x => x.NormalizedUsername == key)) throw new ArgumentException("Choose a unique username (maximum 256 characters).");
            var user = new ArgusUserEntity { UserKey = name, NormalizedUsername = key, DisplayName = displayName!.Trim(), Email = email?.Trim(), RoleId = roleId };
            user.PasswordHash = hasher.HashPassword(user, password); db.Users.Add(user); await db.SaveChangesAsync(); id = user.Id;
        }); return id;
    }
    public async Task EditAsync(int actorId, int id, string? displayName, string? email, int roleId, bool active)
    {
        await MutateAsync(async () => {
            await DemandAdminAsync(actorId); ValidateProfile(displayName, email, roleId);
            var user = await db.Users.FindAsync(id) ?? throw new ArgumentException("User not found.");
            if (user.Source == "Directory") throw new ArgumentException("Legacy LDAP accounts are retired. Configure Windows group access instead.");
            if (user.Source == "Windows" && roleId != user.RoleId) throw new ArgumentException("Windows account roles are managed by AD group mappings.");
            if (actorId == id && (!active || roleId != 3)) throw new ArgumentException("You cannot disable or demote your own administrator account.");
            if (user.IsActive && user.RoleId == 3 && (!active || roleId != 3) && !await db.Users.AnyAsync(x => x.Id != id && x.IsActive && !x.DirectoryDisabled && x.RoleId == 3)) throw new ArgumentException("Keep at least one active administrator.");
            if (user.IsActive && user.RoleId == 3 && user.Source == "Local" && (!active || roleId != 3) && !await db.Users.AnyAsync(x => x.Id != id && x.IsActive && x.RoleId == 3 && x.Source == "Local" && x.PasswordHash != null)) throw new ArgumentException("Keep at least one active local recovery administrator with a password.");
            if (active && user.DirectoryDisabled) throw new ArgumentException("This account is unavailable. Review its Windows identity and access configuration.");
            user.DisplayName = displayName!.Trim(); user.Email = email?.Trim(); user.RoleId = roleId; user.IsActive = active; user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
        });
    }
    public async Task ResetPasswordAsync(int actorId, int id, string password)
    {
        await MutateAsync(async () => {
            await DemandAdminAsync(actorId); var user = await db.Users.FindAsync(id) ?? throw new ArgumentException("User not found.");
            SetPassword(user, password); await db.SaveChangesAsync();
        });
    }
    public async Task ChangePasswordAsync(int id, string currentPassword, string newPassword)
    {
        await MutateAsync(async () => {
            var user = await db.Users.FindAsync(id) ?? throw new ArgumentException("Password change failed.");
            if (!user.IsActive || user.Source != "Local" || user.PasswordHash is null || hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed) throw new ArgumentException("Password change failed.");
            SetPassword(user, newPassword); await db.SaveChangesAsync();
        });
    }
    private void SetPassword(ArgusUserEntity user, string password)
    {
        if (user.Source != "Local") throw new ArgumentException("Only local accounts have Argus-managed passwords. Change Windows passwords through your organization.");
        ValidatePassword(password); user.PasswordHash = hasher.HashPassword(user, password); user.SecurityStamp = Guid.NewGuid().ToString("N"); user.FailedLoginCount = 0; user.LockoutUntilUtc = null;
    }
    public static void ValidatePassword(string? password) { if (string.IsNullOrWhiteSpace(password) || password.Length is not (>= 12 and <= 1024)) throw new ArgumentException("Use a password between 12 and 1024 characters."); }
    private static void ValidateProfile(string? name, string? email, int role) { if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || email?.Length > 256 || RoleName(role) is null) throw new ArgumentException("Choose a valid name, email and access level."); }
    private async Task DemandAdminAsync(int id) { if (!await db.Users.AnyAsync(x => x.Id == id && x.IsActive && !x.DirectoryDisabled && x.RoleId == 3 && (x.Source == "Local" || x.Source == "Windows"))) throw new UnauthorizedAccessException(); }
    private async Task MutateAsync(Func<Task> work, CancellationToken ct = default)
    {
        if (!await IdentityMutationGate.Shared.WaitAsync(TimeSpan.FromSeconds(30), ct)) throw new InvalidOperationException("Account operations are busy. Try again.");
        try {
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
            await work(); if (transaction is not null) await transaction.CommitAsync(ct);
        } finally { IdentityMutationGate.Shared.Release(); }
    }
}
