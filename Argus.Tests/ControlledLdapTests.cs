using Argus.Web.Services;
using Argus.Web.Data;
namespace Argus.Tests;
public sealed class ControlledLdapFactAttribute : FactAttribute
{
    public ControlledLdapFactAttribute() { if (Environment.GetEnvironmentVariable("ARGUS_LDAP_TEST_PASSWORD_FILE") is null) Skip = "Requires the loopback-only disposable OpenLDAP fixture."; }
}
public sealed class ControlledTlsLdapTheoryAttribute : TheoryAttribute
{
    public ControlledTlsLdapTheoryAttribute() { if (Environment.GetEnvironmentVariable("ARGUS_LDAP_TLS_TEST") != "true") Skip = "Requires isolated loopback TLS LDAP and per-process test CA."; }
}
public class ControlledLdapTests
{
    [ControlledTlsLdapTheory]
    [InlineData("LDAPS", 13893)]
    [InlineData("StartTLS", 13894)]
    public async Task Actual_trusted_tls_search_and_bind_work_without_certificate_bypass(string security, int port)
    {
        var password = (await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("ARGUS_LDAP_TEST_PASSWORD_FILE")!)).Trim();
        var config = new DirectoryConfiguration { Host = "127.0.0.1", Port = port, Security = security, BaseDn = "dc=argus,dc=test", BindDn = "cn=admin,dc=argus,dc=test", Filter = "(&(objectClass=inetOrgPerson)(departmentNumber=Argus))", UsernameAttribute = "uid", DisplayNameAttribute = "cn", EmailAttribute = "mail", UpnAttribute = "", ObjectIdAttribute = "entryUUID", DisabledAttribute = "employeeType", DisabledValue = "disabled" };
        var client = new LdapClient(new() { TrustedCertificatesDirectory = Environment.GetEnvironmentVariable("ARGUS_LDAP_TEST_CA_DIRECTORY") });
        var snapshot = await client.SearchAsync(config, password);
        Assert.True(snapshot.Complete); var alice = Assert.Single(snapshot.Entries);
        Assert.Equal("tls-alice", alice.Username);
        var imported = new ArgusUserEntity { Source = "Directory", IsActive = true, DirectoryDn = alice.Dn, DirectoryObjectId = alice.ObjectId };
        Assert.True(await client.AuthenticateAsync(config, password, imported, "directorypassword1234"));
        config.Host = "localhost";
        await Assert.ThrowsAnyAsync<Exception>(() => client.SearchAsync(config, password));
    }
    [ControlledLdapFact] public async Task Actual_paged_search_and_stored_identity_bind_use_the_controlled_ldap_fixture()
    {
        var password = await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("ARGUS_LDAP_TEST_PASSWORD_FILE")!);
        var config = new DirectoryConfiguration { Host = "127.0.0.1", Port = 13892, Security = "Plaintext", BaseDn = "dc=argus,dc=test", BindDn = "cn=admin,dc=argus,dc=test", Filter = "(&(objectClass=inetOrgPerson)(departmentNumber=Argus))", UsernameAttribute = "uid", DisplayNameAttribute = "cn", EmailAttribute = "mail", UpnAttribute = "", ObjectIdAttribute = "entryUUID", DisabledAttribute = "employeeType", DisabledValue = "disabled" };
        var client = new LdapClient(new() { IsDevelopment = true, AllowPlaintext = true });
        DirectorySnapshot? snapshot = null;
        try { snapshot = await client.SearchAsync(config, password.Trim()); }
        catch (Exception ex) { var chain = new List<string>(); for (var current = ex; current is not null; current = current.InnerException) chain.Add(current.GetType().Name); Assert.Fail("Controlled LDAP search failed (sanitized): " + string.Join(" -> ", chain) + (ex is System.DirectoryServices.Protocols.LdapException ldap ? " code=" + ldap.ErrorCode : "")); }
        Assert.True(snapshot!.Complete); Assert.Equal(206, snapshot.Entries.Count);
        Assert.Single(snapshot.Entries, x => x.Disabled);
        var alice = snapshot.Entries.Single(x => x.Username == "ldap-alice");
        var imported = new ArgusUserEntity { Source = "Directory", IsActive = true, DirectoryDn = alice.Dn, DirectoryObjectId = alice.ObjectId };
        Assert.True(await client.AuthenticateAsync(config, password.Trim(), imported, "directorypassword1234"));
        Assert.False(await client.AuthenticateAsync(config, password.Trim(), imported, ""));
        imported.DirectoryObjectId = "incorrect-object-id";
        Assert.False(await client.AuthenticateAsync(config, password.Trim(), imported, "directorypassword1234"));
    }
}
