using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
namespace Argus.Tests;
public class DirectoryAccessTests
{
    private static ArgusDbContext Db() => new(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private sealed class Client : ILdapClient
    {
        public DirectorySnapshot Snapshot = new(true, []);
        public bool Fail; public int Binds;
        public Task<DirectorySnapshot> SearchAsync(DirectoryConfiguration config, string secret, CancellationToken ct = default) => Fail ? throw new InvalidOperationException("raw secret error") : Task.FromResult(Snapshot);
        public Task<bool> AuthenticateAsync(DirectoryConfiguration config, string secret, ArgusUserEntity user, string password, CancellationToken ct = default) { Binds++; return Task.FromResult(password == "directorypassword"); }
    }
    private static DirectoryConfiguration Config() => new() { Host = "dc.example.com", BaseDn = "ou=users,dc=example,dc=com", BindDn = "cn=read,dc=example,dc=com" };
    private static DirectoryService Service(ArgusDbContext db, Client client) => new(db, client, new EphemeralDataProtectionProvider(), new DirectoryRuntimeOptions());
    [Fact] public async Task Imports_disabled_view_preserves_role_activation_and_local_collision()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); db.Users.Add(new() { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }); await db.SaveChangesAsync();
        var client = new Client { Snapshot = new(true, [new("id1", "cn=a,ou=users,dc=example,dc=com", "alice", "Alice", "alice@example.com", null, false), new("id2", "cn=admin,dc=example,dc=com", "ADMIN", "Admin", null, null, false)]) };
        var service = Service(db, client); await service.SaveAsync(1, Config(), "bindpassword1234");
        var result = await service.ImportAsync(1); Assert.True(result.Success); Assert.Equal(1, result.Created); Assert.Equal(1, result.Collisions);
        var user = await db.Users.SingleAsync(x => x.NormalizedUsername == "ALICE"); Assert.False(user.IsActive); Assert.Equal(1, user.RoleId); Assert.Null(user.PasswordHash);
        user.RoleId = 2; user.IsActive = true; await db.SaveChangesAsync(); await service.ImportAsync(1); Assert.Equal(2, user.RoleId); Assert.True(user.IsActive);
        client.Snapshot = new(true, []); await service.ImportAsync(1); Assert.False(user.IsActive); Assert.True(user.DirectoryDisabled);
        client.Snapshot = new(true, [new("id1", "cn=renamed,ou=users,dc=example,dc=com", "alice-new", "Alice", null, null, false)]); await service.ImportAsync(1);
        Assert.False(user.IsActive); Assert.False(user.DirectoryDisabled); Assert.Equal("alice-new", user.UserKey); Assert.Equal(2, user.RoleId); Assert.Equal(2, await db.Users.CountAsync());
    }
    [Fact] public async Task Incomplete_search_and_errors_never_mass_disable_and_are_sanitized()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); db.Users.Add(new() { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }); await db.SaveChangesAsync();
        var client = new Client { Snapshot = new(true, [new("id1", "cn=a,dc=example,dc=com", "alice", "Alice", null, null, false)]) }; var service = Service(db, client); await service.SaveAsync(1, Config(), "bindpassword1234"); await service.ImportAsync(1);
        var user = await db.Users.SingleAsync(x => x.NormalizedUsername == "ALICE"); user.IsActive = true; await db.SaveChangesAsync();
        client.Snapshot = new(false, []); Assert.False((await service.ImportAsync(1)).Success); Assert.True(user.IsActive);
        client.Fail = true; var result = await service.ImportAsync(1); Assert.False(result.Success); Assert.DoesNotContain("raw", result.Message); Assert.True(user.IsActive);
    }
    [Fact] public async Task Protected_secret_never_roundtrips_and_endpoint_change_requires_new_secret()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); db.Users.Add(new() { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }); await db.SaveChangesAsync();
        var service = Service(db, new()); var config = Config(); await service.SaveAsync(1, config, "bindpassword1234");
        Assert.DoesNotContain("bindpassword1234", string.Join(" ", await db.Settings.Select(x => x.Value).ToArrayAsync()));
        config.Host = "other.example.com"; await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(1, config, null));
        await service.SaveAsync(1, config, "newbindpassword1234"); Assert.Equal("other.example.com", (await service.GetAsync()).Host);
    }
    [Fact] public async Task Directory_login_requires_preimport_active_identity_and_never_blank_bind_or_local_fallback()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); db.Users.Add(new() { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }); await db.SaveChangesAsync();
        var client = new Client(); var service = Service(db, client); await service.SaveAsync(1, Config(), "bindpassword1234"); var config = await service.GetAsync();
        var user = new ArgusUserEntity { Source = "Directory", DirectorySourceId = config.SourceId, DirectoryDn = "cn=a,dc=example,dc=com", DirectoryObjectId = "id1", IsActive = false };
        Assert.False(await service.AuthenticateAsync(user, "directorypassword")); user.IsActive = true;
        Assert.False(await service.AuthenticateAsync(user, "")); Assert.Equal(0, client.Binds);
        Assert.True(await service.AuthenticateAsync(user, "directorypassword")); user.DirectorySourceId = "old"; Assert.False(await service.AuthenticateAsync(user, "directorypassword"));
    }
    [Fact] public async Task Queued_directory_write_rechecks_actor_after_waiting_for_mutation_gate()
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var admin = new ArgusUserEntity { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }; db.Users.Add(admin); await db.SaveChangesAsync();
        var service = Service(db, new()); await IdentityMutationGate.Shared.WaitAsync(); Task pending;
        try { pending = service.SaveAsync(admin.Id, Config(), "bindpassword1234"); Assert.False(pending.IsCompleted); admin.IsActive = false; await db.SaveChangesAsync(); }
        finally { IdentityMutationGate.Shared.Release(); }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => pending);
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Queued_directory_test_or_import_rechecks_revoked_actor(bool import)
    {
        using var db = Db(); await ArgusDbSeeder.SeedAsync(db); var admin = new ArgusUserEntity { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" }; db.Users.Add(admin); await db.SaveChangesAsync();
        var service = Service(db, new()); await service.SaveAsync(admin.Id, Config(), "bindpassword1234");
        await IdentityMutationGate.Shared.WaitAsync(); Task<DirectoryResult> pending;
        try { pending = import ? service.ImportAsync(admin.Id) : service.TestAsync(admin.Id); admin.IsActive = false; await db.SaveChangesAsync(); }
        finally { IdentityMutationGate.Shared.Release(); }
        Assert.False((await pending).Success);
    }
    [Fact] public void Optional_attribute_mappings_accept_sparse_form_nulls()
    {
        var config = Config(); config.UpnAttribute = null!; config.EmailAttribute = null!; config.DisabledAttribute = null!;
        config.Validate(new());
        Assert.Equal("", config.UpnAttribute); Assert.Equal("", config.EmailAttribute); Assert.Equal("", config.DisabledAttribute); Assert.Equal("objectGUID", config.ObjectIdAttribute);
    }
    [Fact] public void Transport_validation_requires_tls_and_filter_escape_is_complete()
    {
        var config = Config(); config.Security = "Plaintext";
        Assert.Throws<ArgumentException>(() => config.Validate(new()));
        Assert.Throws<ArgumentException>(() => config.Validate(new() { AllowPlaintext = true }));
        config.Validate(new() { IsDevelopment = true, AllowPlaintext = true });
        Assert.Equal("a\\2a\\28\\29\\5c\\00", LdapClient.EscapeFilter("a*()\\\0"));
    }
}
