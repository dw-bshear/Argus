# Credential access and Active Directory / LDAP

## Login and permission boundary

`/Login` is a standalone username/password page in both Development and Production, including for visitors who already have a session. It has only the login form, theme control and help text: no application navigation, identity, dashboard metrics or settings links. Anonymous protected pages/API routes redirect to Login. IIS should allow anonymous transport access so that the application can perform cookie login; IIS Windows authentication is **not** an admission path in this release.

Exactly three access levels retain their original database IDs:

| ID | Access level | Capabilities |
| --- | --- | --- |
| 1 | View | Read dashboard, map and Network Inventory; no inventory writes |
| 2 | User | View plus location create/edit/disable, node assignments and local annotations |
| 3 | Administrator | User plus Settings, Map data, user administration and integrations |

There is no role-selector login, including in Development. Application role claims are reconstructed from the current active stored user on every cookie request. A cookie must contain the correct user ID and security stamp; disabled accounts, old demo cookies and stale stamps are rejected. Role/status edits, password resets/changes and directory refreshes rotate security stamps. Direct API/POST authorization is enforced in addition to hiding links/forms. Logout is a POST with antiforgery and clears the cookie.

## Initial administrator and passwords

On startup/setup, Argus creates local `admin` **only when that normalized username does not exist**. First-time installation using `Initialize-ArgusDatabase.ps1` or `--initialize-database` prompts in the terminal for **Initial administrator password** and **Confirm password**, with no password echo. Invalid/mismatched entries retry; Escape or Ctrl+C cancels without creating an account. Setup never chooses a default password, including when explicitly run in Development. Existing administrators are preserved without prompting. Normal web startup never prompts: only **Development web startup** defaults to the explicitly requested preview password `password1234`; Production and other environments fail rather than creating an administrator with a public default. Change preview credentials through **Account → Account password** before operational use. There is no forced first-login password-change block in the lab.

For unattended installation, provision `Authentication__InitialAdminPasswordFile`, referencing an ACL-protected file outside the app/repository (preferred for automation), or `Authentication__InitialAdminPassword` through trusted host configuration. Explicit provisioning skips the interactive prompts; redirected first-time setup without provisioning fails with instructions. The file contains only the initial password; trailing CR/LF is removed. Neither setting is a password-reset mechanism. Startup checks for an existing `admin` before validating the initial password and never resets a changed password, converts an existing source or reactivates a disabled administrator. Subsequent Production starts with an existing `admin` need no initial-password configuration. Remove the provisioning environment setting when retiring its file; a still-configured file path must remain readable.

Local passwords use ASP.NET Core Identity `PasswordHasher<ArgusUserEntity>` from the installed ASP.NET shared framework, not a custom hash format. Only hashes are persisted. Local passwords must contain 12–1024 characters. Five failed account logins cause a 15-minute lockout; success/reset clears failure state. The login endpoint has an additional 20-request/minute per-source-IP bound (GETs and POSTs), returns 429 when exhausted and displays the same generic login error for wrong/unknown/disabled/directory failures. This is an initial single-worker internal-network policy; tune the host/proxy limit for expected traffic and retain perimeter abuse controls. Passwords must never be captured in request/body logging.

**Account → Account password** requires the current password and matching new/confirmation passwords; success signs out all sessions. **Settings → User Management** has a compact searchable username/role/status/source table, local creation, profile/role edit, enable/disable and local-only password reset. Directory password changes/resets stay in the directory. Administrators cannot disable/demote themselves, remove the last active administrator or remove the last active password-backed local recovery administrator. Do not delete/disable recovery accounts through ad hoc SQL.

Legacy users and role assignments survive upgrade. Legacy rows become local accounts without password hashes; an administrator must assign a local password through User Management before those accounts can use credential login. They are not silently activated, renamed or converted into directory accounts. An existing `admin` row without a usable password also blocks bootstrap, intentionally: resolve legacy admission/recovery through an approved DBA/setup procedure rather than bypassing the preservation rule.

## Persistent keyring and secrets

Production requires `Authentication__KeyRingPath`, an absolute persistent location outside the publish directory and source repository. Development defaults to the current service user's local application-data `Argus/keys` directory. The application rejects keyrings inside app/source paths. Use a dedicated service-owned directory; on Linux newly created key directories use mode 0700. On Windows give only the app-pool identity and recovery administrators the needed ACLs. Check existing-directory ACLs explicitly.

The bind password is encrypted with ASP.NET Data Protection under a separate purpose and stored in `Settings` as protected ciphertext; it is never rendered back into inputs or written as plaintext in the database. The UI shows only whether a password is saved. The persistent keyring itself is sensitive key material: filesystem persistence does not by itself encrypt Linux XML keys. Protect/escrow it with host ACLs/encrypted storage and back it up with the database. A database backup without the matching keyring cannot recover the bind secret or cookie/antiforgery continuity. Losing/deleting the keyring requires entering a new bind password and signs users out.

Passwords, hashes, protected ciphertext and cookies must not be put in URLs, diagnostics, exports, tickets or logs. SQL sensitive-data logging is not enabled. Connection/search/import error summaries are sanitized rather than exposing raw directory exceptions.

## Directory setup

Open **Settings → Directory / LDAP** as an Administrator:

1. Enter a single approved host, port and transport (**LDAPS** or **StartTLS**), search base DN/OU and read-account bind DN/password. Supply a read-only account with sufficient search permission; Argus does not modify remote directory users.
2. Configure the admission filter and field mappings. Limit the base/filter to intended application users; do not import every domain/service account unless intentionally permitted.
3. Save, **Test connection**, then **Import now**. Test performs a real bounded paged search and does not alter app users. Import applies only a complete successful snapshot.
4. Review imported users under **User Management**. New rows are **disabled View pending activation**. Explicitly enable them and assign User/Administrator only as needed.

Defaults for AD: port 636/LDAPS; `(&(objectClass=user)(objectCategory=person))`; `sAMAccountName`, `displayName`, `mail`, `userPrincipalName`, stable `objectGUID`; disabled attribute `userAccountControl` uses bit 2.

For OpenLDAP/LLDAP-style servers, use suitable objectClass/membership filters and mappings such as `uid`, `cn`, `mail`, immutable `entryUUID`; blank UPN is allowed. Set a supported disabled attribute/value or leave the disabled mapping blank if upstream has no such field. An immutable unique object ID mapping is required (AD `objectGUID`, LDAP `entryUUID`, or an equivalent server-provided immutable ID). Blank mappings, DN attributes and missing ID values are rejected; there is no DN fallback. A recycled DN must not inherit the old object's role or activation. Existing DN-based configurations must be changed and reviewed before directory login or import can resume. UPN is mapped/stored as directory metadata; sign-in uses the configured Username attribute (set that mapping to UPN if UPN sign-in is desired).

**TLS is mandatory in Production.** Certificates must chain to a platform-trusted CA and match the configured host. No certificate-validation bypass is implemented. On Linux, an optional **host-only** `Directory__TrustedCertificatesDirectory` supplies an ACL-protected directory of approved PEM CAs, prepared with `openssl rehash`; the browser cannot change the trust anchor. Windows uses the platform certificate store. Linux StartTLS performs a credential-free rootDSE request with AutoBind disabled to initialize the approved URI before TLS; only after successful validated TLS does it bind. LDAP referrals are not followed, so credentials cannot be chased to another server. Only Development with host-owned `Directory__AllowPlaintext=true` permits Plaintext, for an isolated loopback lab; the default is false. Never enable this against an operational directory. Linux requires a supported native OpenLDAP client library; the pinned Microsoft System.DirectoryServices.Protocols 10.0.9 package explicitly targets net9.0 and supports the host's `libldap.so.2`. Do not add compatibility symlinks or install blocked dependencies silently.

Leaving the bind password blank retains it only when host/port/transport/base/bind DN are unchanged. Changing that destination tuple requires a newly entered password, rotates the source ID and disables the old source's application users. The browser cannot redirect a retained secret to a new endpoint.

## Sync and login semantics

- Directory identity is `(SourceId, stable ObjectId)`; normalized usernames are globally unique. Renames update the same stable app user when a stable ID exists.
- Username collisions—including local `admin` and accounts from other directory sources—never overwrite or convert the account already owning the username. If the immutable ID matches an existing imported user, that colliding imported account is disabled and its security stamp is rotated to revoke sessions, even if already inactive. Its role and old username are preserved; the other account is untouched. New colliding identities are skipped. Sync otherwise preserves existing role and activation decisions and never automatically re-enables a reappearing account.
- Missing or upstream-disabled users are disabled, not deleted, **only after the entire search succeeds**. A bind, TLS, search, paging, mapping, size limit or incomplete-response failure does not apply a partial snapshot or mass-disable users. SQL commit-acknowledgement failures are treated as uncertain and require operator verification.
- Search is bounded to 200-entry pages, at most 100 pages/10,000 accounts with per-operation and overall search time bounds. Unsupported/missing paging controls, references and malformed/duplicate identities reject the snapshot.
- Authentication first requires an already-imported active Argus directory account. Blank passwords are rejected before any bind. Argus verifies the stored DN still matches the stored stable ID and configured admission filter, then performs a separate bind as that exact identity with the supplied password. It does not admit arbitrary successfully bound LDAP identities, cache passwords or fall back to local hashes for directory users.
- Synchronization and account mutations are serialized by a shared process gate; SQL account/import writes use controlled transactions. Operate one worker and avoid overlapping IIS recycles. Multi-instance distributed scheduling/coordination is outside this preview.

## Upgrade and verification

See [Windows/IIS deployment](windows-server-iis.md) and [SQL upgrade 002](sql/002-credential-access.sql). Back up first, stop workers during privileged schema upgrade and apply [runtime grants](sql/002-runtime-grants.sql) to the dedicated runtime role. Runtime startup is not a migration engine.

Controlled Linux evidence covers actual SQL upgrade twice with preserved users/roles/assignments, least-privilege runtime credential login/edits, real OpenLDAP paged search/import/stored-DN bind, generic failure paths and cookie revocation. Real enterprise AD objectGUID/userAccountControl behavior, trusted enterprise TLS/CA policy and native Windows/IIS acceptance must still be validated on the intended target. A loopback OpenLDAP fixture is not acceptance against an operational AD domain.

Design inspiration (not copied security behavior): Snipe-IT official LDAP sync/login, permissions and groups documentation: https://snipe-it.readme.io/docs/ldap-sync-login , https://snipe-it.readme.io/docs/permissions , https://snipe-it.readme.io/docs/groups . Argus keeps exactly its own three access levels and does not copy password synchronization or permissive TLS behavior. Microsoft API references: https://learn.microsoft.com/en-us/dotnet/api/system.directoryservices.protocols.ldapconnection and https://learn.microsoft.com/en-us/dotnet/api/system.directoryservices.protocols.pageresultrequestcontrol .
