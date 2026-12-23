using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Argus.Tests;

public class WindowsAuthenticationTests
{
    private const string Group = "S-1-5-21-111-222-333-1001";
    private const string AdminGroup = "S-1-5-21-111-222-333-1002";
    private const string UserSid = "S-1-5-21-111-222-333-2001";
    private static ArgusDbContext Db()
    {
        var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new() { Id = 1, UserKey = "admin", NormalizedUsername = "ADMIN", DisplayName = "Admin", RoleId = 3, PasswordHash = "fixture-recovery-hash" });
        db.SaveChanges(); return db;
    }
    private sealed class Lookup : IWindowsGroupLookup
    {
        public ResolvedWindowsGroup Resolve(string name) => name == @"EXAMPLE\Readers" || name == Group
            ? new(Group, @"EXAMPLE\Readers") : name == AdminGroup ? new(AdminGroup, @"EXAMPLE\Admins") : throw new ArgumentException("Group could not be resolved.");
    }
    private static WindowsAccountToken Token(params string[] groups) => new(UserSid, @"EXAMPLE\alice", sid => groups.Contains(sid));

    [Fact] public async Task Unmapped_windows_identity_is_denied_without_creating_a_user()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup());
        Assert.Null(await new WindowsSignInService(db, mappings).ResolveAsync(Token(Group)));
        Assert.Single(db.Users);
    }
    [Fact] public async Task Mapped_membership_creates_one_sid_keyed_profile_and_never_a_password()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup());
        await mappings.AddAsync(1, @"EXAMPLE\Readers", 1);
        var service = new WindowsSignInService(db, mappings);
        var first = await service.ResolveAsync(Token(Group));
        Assert.NotNull(first); Assert.True(first.IsInRole("View")); Assert.False(first.IsInRole("Administrator"));
        var user = await db.Users.SingleAsync(x => x.Source == "Windows");
        Assert.Equal(UserSid, user.DirectoryObjectId); Assert.Null(user.PasswordHash);
        await service.ResolveAsync(Token(Group)); Assert.Equal(2, await db.Users.CountAsync());
        Assert.False((await new StoredIdentityResolver(db).ResolveAsync(AccountService.Principal(user))).Identity?.IsAuthenticated);
    }
    [Fact] public async Task Highest_explicit_mapping_wins_and_removal_takes_effect_next_request()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup());
        await mappings.AddAsync(1, Group, 1); await mappings.AddAsync(1, AdminGroup, 3);
        var service = new WindowsSignInService(db, mappings);
        Assert.True((await service.ResolveAsync(Token(Group, AdminGroup)))!.IsInRole("Administrator"));
        await mappings.RemoveAsync(1, AdminGroup);
        var reduced = await service.ResolveAsync(Token(Group, AdminGroup));
        Assert.True(reduced!.IsInRole("View")); Assert.False(reduced.IsInRole("Administrator"));
        await mappings.RemoveAsync(1, Group); Assert.Null(await service.ResolveAsync(Token(Group, AdminGroup)));
    }
    [Fact] public async Task Local_disable_is_not_undone_by_windows_signin()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup()); await mappings.AddAsync(1, Group, 1);
        var service = new WindowsSignInService(db, mappings); await service.ResolveAsync(Token(Group));
        (await db.Users.SingleAsync(x => x.Source == "Windows")).IsActive = false; await db.SaveChangesAsync();
        Assert.Null(await service.ResolveAsync(Token(Group)));
    }
    [Fact] public async Task Username_collision_never_merges_local_or_legacy_directory_identity()
    {
        using var db = Db(); db.Users.Add(new() { UserKey = @"EXAMPLE\alice", NormalizedUsername = @"EXAMPLE\ALICE", Source = "Directory", RoleId = 3 }); await db.SaveChangesAsync();
        var mappings = new WindowsGroupMappingService(db, new Lookup()); await mappings.AddAsync(1, Group, 1);
        Assert.Null(await new WindowsSignInService(db, mappings).ResolveAsync(Token(Group)));
        Assert.Equal(2, await db.Users.CountAsync()); Assert.Empty(db.Users.Where(x => x.Source == "Windows"));
    }
    [Theory] [InlineData("Directory")] [InlineData("Windows")]
    public async Task Nonlocal_sources_cannot_use_local_password_login_or_old_cookie(string source)
    {
        using var db = Db(); var hasher = new PasswordHasher<ArgusUserEntity>();
        var user = new ArgusUserEntity { UserKey = "old-user", NormalizedUsername = "OLD-USER", Source = source, RoleId = 3 };
        user.PasswordHash = hasher.HashPassword(user, "fixture-password-123"); db.Users.Add(user); await db.SaveChangesAsync();
        Assert.Null(await new AccountService(db, hasher).LoginAsync("old-user", "fixture-password-123"));
        Assert.False((await new StoredIdentityResolver(db).ResolveAsync(AccountService.Principal(user))).Identity?.IsAuthenticated);
    }
    [Theory] [InlineData(1)] [InlineData(2)]
    public async Task Nonadministrator_cannot_change_mappings(int role)
    {
        using var db = Db(); (await db.Users.SingleAsync()).RoleId = role; await db.SaveChangesAsync();
        var mappings = new WindowsGroupMappingService(db, new Lookup());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mappings.AddAsync(1, Group, 3));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mappings.RemoveAsync(1, Group)); Assert.Empty(db.Settings);
    }
    [Fact] public async Task Invalid_or_broad_sid_is_rejected_without_persisting_settings()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup());
        await Assert.ThrowsAsync<ArgumentException>(() => mappings.AddAsync(1, "S-1-5-11", 3));
        await Assert.ThrowsAsync<ArgumentException>(() => mappings.AddAsync(1, "not-a-group", 3));
        await Assert.ThrowsAsync<ArgumentException>(() => mappings.AddAsync(1, Group, 99)); Assert.Empty(db.Settings);
    }
    [Fact] public async Task Malformed_saved_mapping_fails_closed()
    {
        using var db = Db(); db.Settings.Add(new() { Key = "Windows:Group:" + Group, Value = "{broken}" }); await db.SaveChangesAsync();
        var service = new WindowsSignInService(db, new WindowsGroupMappingService(db, new Lookup()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync(Token(Group)));
        Assert.Single(db.Users);
    }
    [Fact] public async Task Removing_a_mapping_uses_update_permissions_and_retains_a_revoked_row()
    {
        using var db = Db(); var mappings = new WindowsGroupMappingService(db, new Lookup());
        await mappings.AddAsync(1, Group, 1); await mappings.RemoveAsync(1, Group);
        var row = await db.Settings.FindAsync(WindowsGroupMappingService.Prefix + Group);
        Assert.NotNull(row); Assert.Equal("", row.Value); Assert.Empty(await mappings.ReadAsync());
        await mappings.AddAsync(1, Group, 2);
        Assert.Equal(2, Assert.Single(await mappings.ReadAsync()).RoleId);
        Assert.Single(db.Settings);
    }
    [Fact] public void Recovery_login_is_separate_and_host_no_longer_registers_ldap()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Argus.Web"));
        var program = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.DoesNotContain("AddScoped<ILdapClient", program); Assert.DoesNotContain("AddScoped<IDirectoryAuthenticator", program);
        Assert.Contains("WindowsAuthenticationMiddleware", program);
        var login = File.ReadAllText(Path.Combine(root, "Pages/Login.cshtml"));
        Assert.DoesNotContain("name=\"Password\"", login);
        Assert.Contains("LocalLogin", login);
    }
}
