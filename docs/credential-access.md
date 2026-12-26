# Windows sign-in, local recovery and permissions

## Login and permission boundary

The normal `/Login` entry automatically requests native Windows authentication on a supported Windows Server/IIS in-process host. It redirects to `/LocalLogin` when host support is unavailable, including Linux. The separate `/LocalLogin` form accepts password-backed **Local** accounts only. LDAP password authentication/import is retired. `/SignedOut` prevents an automatic Windows sign-in loop after logout. See [Windows authentication setup and target acceptance](windows-authentication.md).

IIS must enable **both Anonymous Authentication and Windows Authentication**: Argus explicitly challenges the native scheme, rather than imposing an IIS-wide challenge that would block recovery access. The app sets `AutomaticAuthentication=false`; Windows admission uses only a verified native WindowsPrincipal, not headers or a process username. Reverse proxies do not supply domain credentials. Native Windows sign-in has no application cookie.

Exactly three access levels retain their original database IDs:

| ID | Access level | Capabilities |
| --- | --- | --- |
| 1 | View | Read dashboard and map; no Node Inventory access |
| 2 | User | Read dashboard and map; Node Inventory management requires Administrator access |
| 3 | Administrator | Node Inventory, location create/edit/disable, assignments/annotations, Settings, Map data, user administration and integrations |

Node Inventory navigation, canonical `/Inventory`, legacy `/Locations` and `/Nodes` routes, and inventory mutation handlers are Administrator-only. Hiding links is not the authorization boundary. Location creation remains first in a single-column stack, followed by the combined status/coordinates/edit list including disabled locations.

There is no role-selector login, including in Development. For Windows access, native membership and the latest stored group mappings are checked each request: highest mapped role wins; no match denies access without user creation. Permitted Windows accounts are keyed by Windows user SID, never linked automatically to local/LDAP users by username or email. For local access, cookies contain the user ID/security stamp and are revalidated against the current active stored local account on every request. Disabled accounts, old demo cookies and stale stamps are rejected. Local role/status changes and password resets/changes rotate stamps. Sign-out is an antiforgery-protected POST that clears the local cookie and lands on `/SignedOut`; it does not end the workstation's Windows session.

## Initial administrator and passwords

On startup/setup, Argus creates local `admin` **only when that normalized username does not exist**. First-time installation using `Initialize-ArgusDatabase.ps1` or `--initialize-database` prompts in the terminal for **Initial administrator password** and **Confirm password**, with no password echo. Initial administrator provisioning is explicit in **every environment**, including Development; no shared default password is supplied. Existing administrators are preserved without prompting. Normal web startup never prompts: an empty installation must have an explicitly provisioned initial password or startup fails, including an in-memory Development preview. Removing a historical default from source does not rotate an existing administrator password. Review installations originally provisioned with a shared preview credential and change it through **Account → Account password** where applicable; this source update does not inspect or reset deployed accounts.

For unattended installation, provision `Authentication__InitialAdminPasswordFile`, referencing an ACL-protected file outside the app/repository (preferred for automation), or `Authentication__InitialAdminPassword` through trusted host configuration. Explicit provisioning skips the interactive prompts; redirected first-time setup without provisioning fails with instructions. The file contains only the initial password; trailing CR/LF is removed. Neither setting is a password-reset mechanism. Startup checks for an existing `admin` before validating the initial password and never resets a changed password, converts an existing source or reactivates a disabled administrator. Subsequent Production starts with an existing `admin` need no initial-password configuration. Remove the provisioning environment setting when retiring its file; a still-configured file path must remain readable.

Local passwords use ASP.NET Core Identity `PasswordHasher<ArgusUserEntity>` from the installed ASP.NET shared framework, not a custom hash format. Only hashes are persisted. Local passwords must contain 12–1024 characters. Five failed local account logins cause a 15-minute lockout; success/reset clears failure state. Login endpoints also have application rate limits; retain perimeter abuse controls and do not capture passwords in request/body logging. Unknown/wrong/disabled local accounts fail generically. Windows credentials and domain password/lockout policy remain with Windows, not an LDAP bind inside Argus.

**Account → Account password** requires the current local password and matching new/confirmation passwords; success signs out local sessions. Domain passwords are changed through the organization's Windows procedures, never Argus.

## User Management and recovery

**Settings → User Management** includes access-level guidance, explicit Windows security-group mappings, local creation, and combinable search/role/source/status filters. Sources remain **Local**, **Windows** and **Directory**:

- Local accounts: profile/role edits, enable/disable and local password reset.
- Windows accounts: profile edits and local enable/disable; role is read-only/group-managed and recalculated per request. A hidden posted role value is not authority to mutate it.
- Directory accounts: retired LDAP entries, read-only and unavailable for sign-in, retained with their history. No background LDAP import or password fallback is used.

Administrators cannot disable/demote themselves, remove the last active administrator or remove the last active password-backed local recovery administrator. Always keep an enabled local recovery administrator with tested credentials at `/LocalLogin`; Windows Administrator mappings alone are insufficient. Do not delete/disable recovery accounts through ad hoc SQL.

Pre-credential legacy users remain preserved local accounts without password hashes; an administrator must assign a local password before credential login. Existing Directory-source accounts are not converted into those local accounts or Windows accounts. An existing `admin` row without a usable password blocks bootstrap intentionally: resolve it through an approved DBA/setup recovery procedure rather than bypassing preservation rules.

## Persistent keyring and secrets

Production requires `Authentication__KeyRingPath`, an absolute persistent location outside the publish directory and source repository. Development defaults to the current service user's local application-data `Argus/keys` directory. The app rejects keyrings inside app/source paths. Use a dedicated service-owned directory; on Linux newly created key directories use mode 0700. On Windows give only the app-pool identity and approved recovery administrators the needed ACLs. Check existing-directory ACLs explicitly.

Data Protection protects local cookies and antiforgery data. The persistent keyring is sensitive material: filesystem persistence alone is not encrypted storage. Protect and back it up with SQL/protected host configuration; losing it invalidates existing cookies and antiforgery data. Old LDAP settings/ciphertext can remain for historical preservation but are inert and not read for authentication. Do not require recovering an obsolete LDAP bind secret to enable Windows sign-in or to test a SQL destination. SQL readiness checks verify the application schema/grants, not directory-secret/keyring compatibility. Preserve the existing keyring for the app's active Data Protection uses.

Passwords, hashes, protected ciphertext and cookies must not appear in URLs, diagnostics, exports, tickets or logs. SQL sensitive-data logging remains off. Use sanitized failure summaries rather than raw authentication/provider exceptions.

## Upgrade and verification

See [Windows/IIS deployment](windows-server-iis.md), [SQL upgrade 002](sql/002-credential-access.sql), and [runtime grants](sql/002-runtime-grants.sql). Stop workers and back up first for privileged schema upgrades. Runtime startup is not a migration engine. Windows group mappings use one existing Settings row per SID and require no additional schema change; do not delete users, roles or history while retiring LDAP.

Linux tests can establish portable role, local-cookie and mapping-service behavior, not native Windows/IIS SSO. Domain group lookup, actual Kerberos tickets and NTLM policy, direct-host SPN, browser intranet-zone policy and enterprise-domain admission must be verified on the intended Windows target. Historical LDAP test results are not evidence for the replacement Windows authentication path.
