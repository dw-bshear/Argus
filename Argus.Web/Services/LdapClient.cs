using System.DirectoryServices.Protocols;
using System.Net;
using System.Text;
using Argus.Web.Data;
namespace Argus.Web.Services;
public interface ILdapClient
{
    Task<DirectorySnapshot> SearchAsync(DirectoryConfiguration config, string secret, CancellationToken ct = default);
    Task<bool> AuthenticateAsync(DirectoryConfiguration config, string secret, ArgusUserEntity user, string password, CancellationToken ct = default);
}
public sealed class LdapClient(DirectoryRuntimeOptions runtime) : ILdapClient
{
    public static string EscapeFilter(string value) => value.Replace("\\", "\\5c").Replace("*", "\\2a").Replace("(", "\\28").Replace(")", "\\29").Replace("\0", "\\00");
    private LdapConnection Connect(DirectoryConfiguration config, string dn, string password)
    {
        config.Validate(runtime);
        if (string.IsNullOrWhiteSpace(dn) || string.IsNullOrWhiteSpace(password)) throw new ArgumentException("Directory credentials are required.");
        var connection = new LdapConnection(new LdapDirectoryIdentifier(config.Host, config.Port, true, false)) { AuthType = AuthType.Basic, Timeout = TimeSpan.FromSeconds(10) };
        try {
            connection.SessionOptions.ProtocolVersion = 3;
            connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            // Use platform certificate/hostname validation; never install a permissive callback.
            if (!OperatingSystem.IsWindows() && config.Security != "Plaintext") {
                if (!string.IsNullOrWhiteSpace(runtime.TrustedCertificatesDirectory))
                    connection.SessionOptions.TrustedCertificatesDirectory = runtime.TrustedCertificatesDirectory;
                connection.SessionOptions.StartNewTlsSessionContext();
            }
            connection.SessionOptions.SecureSocketLayer = config.Security == "LDAPS";
            if (config.Security == "StartTLS") {
                // Linux S.DS.Protocols sets its URI lazily at Bind, after StartTLS.
                // A credential-free rootDSE request initializes only the approved URI; TLS precedes every bind.
                if (!OperatingSystem.IsWindows()) {
                    connection.AutoBind = false;
                    connection.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base, "supportedExtension"));
                }
                connection.SessionOptions.StartTransportLayerSecurity(null);
            }
            connection.Bind(new NetworkCredential(dn, password)); return connection;
        } catch { connection.Dispose(); throw; }
    }
    public Task<DirectorySnapshot> SearchAsync(DirectoryConfiguration config, string secret, CancellationToken ct = default) => Task.Run(() => {
        using var connection = Connect(config, config.BindDn, secret);
        var entries = new List<DirectoryEntryRecord>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var request = new SearchRequest(config.BaseDn, config.Filter, SearchScope.Subtree, Attributes(config)) { TimeLimit = TimeSpan.FromSeconds(10) };
        var paging = new PageResultRequestControl(200) { IsCritical = true }; request.Controls.Add(paging);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        for (var page = 0; page < 100; page++) {
            ct.ThrowIfCancellationRequested(); if (DateTimeOffset.UtcNow > deadline) throw new TimeoutException();
            var response = (SearchResponse)connection.SendRequest(request);
            if (response.ResultCode != ResultCode.Success || response.References.Count != 0) throw new InvalidOperationException("Incomplete directory search.");
            foreach (SearchResultEntry entry in response.Entries) {
                var mapped = Map(entry, config);
                if (!seen.Add(mapped.ObjectId)) throw new InvalidOperationException("Duplicate directory identity.");
                entries.Add(mapped); if (entries.Count > 10000) throw new InvalidOperationException("Directory import limit exceeded.");
            }
            var control = response.Controls.OfType<PageResultResponseControl>().SingleOrDefault() ?? throw new InvalidOperationException("Paging response missing.");
            if (control.Cookie.Length == 0) return new DirectorySnapshot(true, entries);
            paging.Cookie = control.Cookie;
        }
        throw new InvalidOperationException("Directory page limit exceeded.");
    }, ct);
    public Task<bool> AuthenticateAsync(DirectoryConfiguration config, string secret, ArgusUserEntity user, string password, CancellationToken ct = default) => Task.Run(() => {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(user.DirectoryDn) || string.IsNullOrWhiteSpace(user.DirectoryObjectId)) return false;
        ct.ThrowIfCancellationRequested();
        // Resolve only the stored imported DN under the configured admission filter. A recycled DN cannot inherit an imported account.
        using var read = Connect(config, config.BindDn, secret);
        var response = (SearchResponse)read.SendRequest(new SearchRequest(user.DirectoryDn, config.Filter, SearchScope.Base, Attributes(config)));
        if (response.ResultCode != ResultCode.Success || response.References.Count != 0 || response.Entries.Count != 1) return false;
        var actual = Map(response.Entries[0], config);
        if (actual.Disabled || !string.Equals(actual.ObjectId, user.DirectoryObjectId, StringComparison.OrdinalIgnoreCase)) return false;
        ct.ThrowIfCancellationRequested(); using var login = Connect(config, actual.Dn, password); return true;
    }, ct);
    private static string[] Attributes(DirectoryConfiguration config) => new[] { config.UsernameAttribute, config.DisplayNameAttribute, config.EmailAttribute, config.UpnAttribute, config.ObjectIdAttribute, config.DisabledAttribute }.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static string? Text(SearchResultEntry entry, string name)
    {
        if (string.IsNullOrEmpty(name) || !entry.Attributes.Contains(name) || entry.Attributes[name].Count == 0) return null;
        var value = entry.Attributes[name][0]; return value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : value.ToString();
    }
    private static DirectoryEntryRecord Map(SearchResultEntry entry, DirectoryConfiguration config)
    {
        var username = Text(entry, config.UsernameAttribute)?.Trim();
        if (string.IsNullOrWhiteSpace(username) || username.Length > 256) throw new InvalidOperationException("Username mapping missing.");
        // A DN is a mutable locator, never an identity: a replacement at that DN must not inherit access.
        if (string.IsNullOrWhiteSpace(config.ObjectIdAttribute)) throw new InvalidOperationException("Immutable identity mapping required.");
        var id = Text(entry, config.ObjectIdAttribute);
        if (config.ObjectIdAttribute.Equals("objectGUID", StringComparison.OrdinalIgnoreCase) && entry.Attributes.Contains(config.ObjectIdAttribute) && entry.Attributes[config.ObjectIdAttribute][0] is byte[] guid) id = Convert.ToHexString(guid);
        if (string.IsNullOrWhiteSpace(id) || id.Length > 256) throw new InvalidOperationException("Stable identity mapping missing.");
        var disabledText = Text(entry, config.DisabledAttribute);
        var disabled = config.DisabledAttribute.Equals("userAccountControl", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(disabledText, out var flags) && (flags & 2) != 0
            : !string.IsNullOrEmpty(config.DisabledAttribute) && string.Equals(disabledText, config.DisabledValue, StringComparison.OrdinalIgnoreCase);
        return new(id, entry.DistinguishedName, username, Text(entry, config.DisplayNameAttribute) ?? username, Text(entry, config.EmailAttribute), Text(entry, config.UpnAttribute), disabled);
    }
}
