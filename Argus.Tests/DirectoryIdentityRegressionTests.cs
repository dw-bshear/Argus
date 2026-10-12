using System.DirectoryServices.Protocols;
using System.Reflection;
using Argus.Web.Data;
using Argus.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Argus.Tests;

public class DirectoryIdentityRegressionTests
{
    private static DirectoryConfiguration Config() => new() { Host = "dc.example.com", BaseDn = "dc=example,dc=com", BindDn = "cn=read,dc=example,dc=com" };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("distinguishedName")]
    [InlineData("entryDN")]
    public void Configuration_requires_an_immutable_object_id_mapping(string? attribute)
    {
        var config = Config(); config.ObjectIdAttribute = attribute!;
        Assert.Throws<ArgumentException>(() => config.Validate(new()));
    }

    // S.DS.Protocols does not expose constructors for search-result entries.
    private static SearchResultEntry Entry(string dn, string? objectId)
    {
        var entry = (SearchResultEntry)Activator.CreateInstance(typeof(SearchResultEntry), BindingFlags.Instance | BindingFlags.NonPublic, null, [dn], null)!;
        var add = typeof(SearchResultAttributeCollection).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!;
        add.Invoke(entry.Attributes, ["sAMAccountName", new DirectoryAttribute("sAMAccountName", "alice")]);
        if (objectId is not null) add.Invoke(entry.Attributes, ["entryUUID", new DirectoryAttribute("entryUUID", objectId)]);
        return entry;
    }
    private static DirectoryEntryRecord Map(SearchResultEntry entry, DirectoryConfiguration config) => (DirectoryEntryRecord)typeof(LdapClient).GetMethod("Map", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [entry, config])!;

    [Fact]
    public void Mapping_never_substitutes_a_recyclable_dn_for_an_object_id()
    {
        var config = Config(); config.ObjectIdAttribute = "";
        var exception = Assert.Throws<TargetInvocationException>(() => Map(Entry("cn=alice,dc=example,dc=com", null), config));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Mapping_rejects_missing_immutable_identity_values(string? objectId)
    {
        var config = Config(); config.ObjectIdAttribute = "entryUUID";
        var exception = Assert.Throws<TargetInvocationException>(() => Map(Entry("cn=alice,dc=example,dc=com", objectId), config));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public void Recycled_dn_maps_to_a_distinct_identity()
    {
        var config = Config(); config.ObjectIdAttribute = "entryUUID";
        var old = Map(Entry("cn=alice,dc=example,dc=com", "old-immutable-id"), config);
        var replacement = Map(Entry(old.Dn, "replacement-immutable-id"), config);
        Assert.Equal(old.Dn, replacement.Dn);
        Assert.NotEqual(old.ObjectId, replacement.ObjectId);
    }

    private sealed class Client : ILdapClient
    {
        public DirectorySnapshot Snapshot = new(true, []);
        public Task<DirectorySnapshot> SearchAsync(DirectoryConfiguration config, string secret, CancellationToken ct = default) => Task.FromResult(Snapshot);
        public Task<bool> AuthenticateAsync(DirectoryConfiguration config, string secret, ArgusUserEntity user, string password, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Theory]
    [InlineData(true, "Local")]
    [InlineData(false, "Local")]
    [InlineData(true, "Directory")]
    public async Task Collision_revokes_matched_identity_without_changing_the_other_account(bool active, string otherSource)
    {
        using var db = new ArgusDbContext(new DbContextOptionsBuilder<ArgusDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await ArgusDbSeeder.SeedAsync(db);
        var admin = new ArgusUserEntity { UserKey = "admin", NormalizedUsername = "ADMIN", RoleId = 3, DisplayName = "Admin" };
        db.Users.Add(admin); await db.SaveChangesAsync();
        var client = new Client { Snapshot = new(true, [new("stable-id", "cn=alice,dc=example,dc=com", "alice", "Alice", null, null, false)]) };
        var service = new DirectoryService(db, client, new EphemeralDataProtectionProvider(), new());
        await service.SaveAsync(admin.Id, Config(), "bindpassword1234");
        Assert.True((await service.ImportAsync(admin.Id)).Success);
        var matched = await db.Users.SingleAsync(x => x.DirectoryObjectId == "stable-id");
        matched.IsActive = active; matched.RoleId = 2;
        var other = new ArgusUserEntity { UserKey = "taken", NormalizedUsername = "TAKEN", DisplayName = "Other", RoleId = 3, IsActive = true, Source = otherSource, DirectorySourceId = "unrelated-source", DirectoryObjectId = "unrelated-id", PasswordHash = "unchanged-hash" };
        db.Users.Add(other); await db.SaveChangesAsync();
        var matchedStamp = matched.SecurityStamp;
        var otherBefore = db.Entry(other).CurrentValues.Clone();
        client.Snapshot = new(true, [new("stable-id", "cn=renamed,dc=example,dc=com", "taken", "Changed", null, null, false)]);
        var result = await service.ImportAsync(admin.Id);
        Assert.True(result.Success); Assert.Equal(1, result.Collisions); Assert.Equal(active ? 1 : 0, result.Disabled);
        db.ChangeTracker.Clear();
        var persisted = await db.Users.SingleAsync(x => x.Id == matched.Id);
        Assert.False(persisted.IsActive); Assert.True(persisted.DirectoryDisabled);
        Assert.NotEqual(matchedStamp, persisted.SecurityStamp);
        Assert.Equal("alice", persisted.UserKey); Assert.Equal(2, persisted.RoleId);
        var otherAfter = db.Entry(await db.Users.SingleAsync(x => x.Id == other.Id)).CurrentValues;
        foreach (var property in otherBefore.Properties) Assert.Equal(otherBefore[property], otherAfter[property]);
    }

    [Fact]
    public void Directory_mapping_form_and_docs_require_immutable_identity()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var markup = File.ReadAllText(Path.Combine(root, "Argus.Web/Pages/Admin/_DirectorySettings.cshtml"));
        var input = System.Text.RegularExpressions.Regex.Match(markup, "<input[^>]*name=\"config.ObjectIdAttribute\"[^>]*>").Value;
        Assert.Contains("required", input);
        Assert.DoesNotContain("Blank uses DN identity", markup);
        Assert.Contains("immutable", markup, StringComparison.OrdinalIgnoreCase);
        var docs = File.ReadAllText(Path.Combine(root, "docs/credential-access.md"));
        Assert.DoesNotContain("Blank stable ID uses DN identity", docs);
        Assert.Contains("colliding imported account is disabled", docs, StringComparison.OrdinalIgnoreCase);
    }
}
