using System.Text.RegularExpressions;
namespace Argus.Web.Services;
public sealed class DirectoryRuntimeOptions
{
    public bool IsDevelopment { get; init; }
    public bool AllowPlaintext { get; init; }
    public string? TrustedCertificatesDirectory { get; init; }
}
public sealed class DirectoryConfiguration
{
    public string SourceId { get; set; } = Guid.NewGuid().ToString("N");
    public string Host { get; set; } = "";
    public int Port { get; set; } = 636;
    public string Security { get; set; } = "LDAPS";
    public string BaseDn { get; set; } = "";
    public string BindDn { get; set; } = "";
    public string Filter { get; set; } = "(&(objectClass=user)(objectCategory=person))";
    public string UsernameAttribute { get; set; } = "sAMAccountName";
    public string DisplayNameAttribute { get; set; } = "displayName";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string EmailAttribute { get; set; } = "mail";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string UpnAttribute { get; set; } = "userPrincipalName";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string ObjectIdAttribute { get; set; } = "objectGUID";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string DisabledAttribute { get; set; } = "userAccountControl";
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string DisabledValue { get; set; } = "TRUE";
    public void Validate(DirectoryRuntimeOptions runtime)
    {
        Host = (Host ?? "").Trim().ToLowerInvariant(); BindDn = (BindDn ?? "").Trim(); BaseDn = (BaseDn ?? "").Trim();
        EmailAttribute = EmailAttribute?.Trim() ?? ""; UpnAttribute = UpnAttribute?.Trim() ?? "";
        ObjectIdAttribute = ObjectIdAttribute?.Trim() ?? ""; DisabledAttribute = DisabledAttribute?.Trim() ?? "";
        DisabledValue = DisabledValue ?? "";
        if (Uri.CheckHostName(Host) == UriHostNameType.Unknown || Host.Length > 253 || Port is < 1 or > 65535 || Security is not ("LDAPS" or "StartTLS" or "Plaintext")) throw new ArgumentException("Choose a valid directory host, port and TLS mode.");
        if (Security == "Plaintext" && !(runtime.IsDevelopment && runtime.AllowPlaintext)) throw new ArgumentException("Directory credentials require LDAPS or StartTLS. Plaintext is a Development-only host opt-in.");
        if (string.IsNullOrWhiteSpace(BaseDn) || BaseDn.Length > 2048 || string.IsNullOrWhiteSpace(BindDn) || BindDn.Length > 2048 || string.IsNullOrWhiteSpace(Filter) || Filter.Length > 2048 || !Filter.StartsWith('(') || !Filter.EndsWith(')')) throw new ArgumentException("A search base, read-account bind DN and LDAP filter are required.");
        foreach (var name in new[] { UsernameAttribute, DisplayNameAttribute, EmailAttribute, UpnAttribute, ObjectIdAttribute, DisabledAttribute })
            if (name is null || (name.Length > 0 && !Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9-]{0,79}$"))) throw new ArgumentException("Attribute names must be simple LDAP attribute names.");
        if (string.IsNullOrEmpty(UsernameAttribute) || string.IsNullOrEmpty(DisplayNameAttribute)) throw new ArgumentException("Username and display-name mappings are required.");
        if (string.IsNullOrWhiteSpace(ObjectIdAttribute) || ObjectIdAttribute.Equals("distinguishedName", StringComparison.OrdinalIgnoreCase) || ObjectIdAttribute.Equals("entryDN", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("An immutable object ID attribute (AD objectGUID or LDAP entryUUID) is required; DN identity is not supported.");
        if (DisabledValue is null || DisabledValue.Length > 128) throw new ArgumentException("Disabled value maximum 128 characters.");
    }
    public string Destination => $"{Host.ToLowerInvariant()}|{Port}|{Security}|{BindDn}|{BaseDn}";
}
public sealed record DirectoryEntryRecord(string ObjectId, string Dn, string Username, string DisplayName, string? Email, string? Upn, bool Disabled);
public sealed record DirectorySnapshot(bool Complete, IReadOnlyList<DirectoryEntryRecord> Entries);
public sealed record DirectoryResult(bool Success, string Message, int Created = 0, int Updated = 0, int Disabled = 0, int Collisions = 0);
