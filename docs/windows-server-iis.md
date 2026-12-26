# Windows Server / IIS install and upgrade checklist

This is a review/preview package, not a claim of native Windows acceptance. Cross-publishing and Linux SQL/local-login tests do not prove native IIS authentication, Windows group lookup, Kerberos/NTLM policy or domain browser SSO. Record the target-server checks below before promotion. LDAP login/import is retired; use native Windows security-group mappings and separate local recovery access.

## Reproduce and verify

```powershell
dotnet test -c Release
python tools/package-windows.py --output C:\Deploy\ArgusPackages
```

The script restores the locked graph, publishes Release `win-x64` framework-dependent output, generates `docs/Argus-schema.sql` from the EF model without connecting to SQL, and bundles `app/`, tools, documentation, the versioned upgrade SQL, package manifest and internal/outer SHA-256 checksums. The manifest records the actual source commit and dirty-worktree status; review artifacts built before approval/commit are dirty previews, not promoted distributions. Verify both the archive checksum and every internal `SHA256SUMS.txt` entry. Supply the matching Hosting Bundle, exact locked NuGet cache/SDK for offline rebuilds, and approved licensed raster tiles separately. Never package runtime credentials, keyrings, logs or imported tiles.

## Prerequisites

- Windows Server 2022 or newer, IIS/ASP.NET Core Hosting Bundle matching .NET 9 x64, and a dedicated **Argus** SQL Server database. Reassess framework support/security patches before production promotion.
- Trusted HTTPS name/certificate and enforced HTTPS-only access on the intended internal network.
- Dedicated app pool, No Managed Code, one x64 worker; disable overlapping recycles or stop/start during approved maintenance. Process-local sync/mutation gates do not coordinate multiple workers.
- Approved gMSA/domain service identity where SQL/SWIS use Windows credentials; application calls use that service identity, not browser-user impersonation.
- Domain-connected server/client infrastructure, approved HTTP SPN, managed browser intranet sign-in policy, and firewall/DNS/CA-chain/CRL/time infrastructure for approved SQL, SWIS and domain services. No public/untrusted Kestrel listener or identity-header proxy. No LDAP bind account is required by Argus.
- Persistent service-owned keyring and protected SQL configuration outside the site/publish tree and repository, e.g. `C:\ProgramData\Argus\keys` and `C:\ProgramData\Argus\runtime-sql.txt`. ACL both to the app-pool identity and approved recovery administrators; backup the keyring with SQL.

## Empty-database setup

Have the DBA create an empty dedicated database, never the SolarWinds database. Use a temporary privileged setup identity, then revoke/escrow it. Apply the generated EF schema followed by privileged initialization, or let the packaged helper create the empty schema:

Run the helper in an interactive terminal. On first installation it identifies the initial username as `admin`, then prompts for **Initial administrator password** and **Confirm password**. Neither entry is echoed. Choose a unique nonblank 12–1024-character password; invalid or mismatched entries must be entered again. Press Escape or Ctrl+C to cancel. The account is created only after valid matching entries; only its password hash is stored. Rerunning setup with an existing `admin` does not prompt or change that account.

```powershell
.\tools\Initialize-ArgusDatabase.ps1 -AppPath C:\inetpub\Argus `
  -ConnectionStringFile C:\ProgramData\Argus\setup-sql.txt `
  -KeyRingPath C:\ProgramData\Argus\keys
```

For unattended setup, explicitly supply `Authentication__InitialAdminPasswordFile` referencing an ACL-protected password file outside the site/repository (preferred for automation), or use trusted `Authentication__InitialAdminPassword` host configuration. Explicit provisioning skips the interactive prompts. The file contains only the password; do not put it in a command or checked-in file. Remove the provisioning environment setting when retiring the file. Without a configured password, redirected/noninteractive first-time setup fails with instructions rather than reading a password from standard input or choosing a default.

The helper forces **both** environment names to Production, disables demo inventory, supplies the keyring path, initializes schema/reference data/bootstrap admin and exits; it restores previous environment values afterward. It does not start a web server. `EnsureCreated` is only an initial empty-schema path, **not** an upgrade engine. No environment has a shared default administrator password. Normal web/IIS startup never prompts. Existing `admin` accounts require no initial-password setting on subsequent starts. Neither restarting nor re-running setup resets changed credentials or reactivates disabled users.

## Existing-database upgrade 002

1. Review schema SQL and the affected runtime grants. Take a full SQL backup, preserve the matching keyring/protected configuration and stage the previous application package for rollback. Record locations without secret values.
2. Stop all Argus workers during the maintenance window. Do not modify the SolarWinds database.
3. In SSMS or an approved SQL tool as the privileged DBA/setup identity, explicitly select the intended Argus database and apply `docs/sql/002-credential-access.sql`.
4. The script is transactional and versioned in `ArgusSchemaVersions`, adds credential/directory columns and unique indexes idempotently, and retains original role IDs/User.RoleId assignments, users, disabled states, locations, nodes and assignments. Roles 1/2 are renamed **View/User**. It does not seed plaintext passwords, delete users or reactivate accounts. A duplicate normalized username or unexpected role ID aborts for DBA review. Re-running the script is safe.
5. Apply `docs/sql/002-runtime-grants.sql`; add the existing dedicated runtime database user to `argus_runtime` with `ALTER ROLE argus_runtime ADD MEMBER [your_runtime_user]`. Account bootstrap/login lockout, Windows provisioning and user management require narrowly scoped **SELECT/INSERT/UPDATE on Users**, not only SELECT. Windows mappings use one existing Settings row per group SID with key `Windows:Group:<SID>` and JSONValue payload. No new DDL/migration, broad role or schema rights are required for mappings. Retain historical directory columns, records and settings; they do not enable LDAP authentication.
6. Deploy the staged application, preserving protected files/keyring/map tiles. Test the actual runtime identity before accepting the change. Never replace runtime credentials with the setup credential to hide a grant failure.
7. On rollback, stop workers and restore the old app **and** reviewed database/keyring backup as a coordinated operation; do not assume an older binary can safely run indefinitely against a forward-upgraded schema. Validate rollback on a separate disposable database first.

Legacy users are preserved as local accounts without hashes; assign passwords through User Management when appropriate. An existing `admin` username is not overwritten by bootstrap even if disabled or unpassworded. Resolve legacy-only administrator recovery with an approved DBA/setup procedure, not ad hoc plaintext password SQL.

## Runtime host configuration

```text
ConnectionStrings__DefaultConnectionFile=C:\ProgramData\Argus\runtime-sql.txt
Authentication__KeyRingPath=C:\ProgramData\Argus\keys
Authentication__WindowsEnabled=true
ASPNETCORE_ENVIRONMENT=Production
DOTNET_ENVIRONMENT=Production
```

The protected SQL file contains the connection string, preferably Integrated Security under the runtime identity with `Encrypt=True;TrustServerCertificate=False`. A file overrides a direct `ConnectionStrings__DefaultConnection` value if both are set. Neither file content nor password values are printed. Do not put passwords in checked-in appsettings, web.config, scripts or tickets.

Administrators can test and save a runtime connection for restart in **Settings → General → SQL Server**. To delegate this explicitly, put the runtime file in a dedicated private directory outside the site/repository and give only the app-pool identity and approved recovery administrators the necessary read/modify/create/replace rights there. Do not grant that identity access to privileged setup/SA credential files. Keep the existing file's ACLs and protect generated `.previous` backups. The active server is automatically approved; add other exact server/instance values through host-owned `Database__ApprovedServers__0`, etc. Inline-only configuration remains installation-managed. Saving repeats read-only readiness checks but does not restart IIS, create/migrate a database or change the running connection. See [SQL settings and recovery](database-connection-settings.md).

Runtime startup does not create/ALTER/patch Production schema. Give no SA/broad database-role/DDL rights; use the packaged application-specific grants. Roles require SELECT only; Users requires SELECT/INSERT/UPDATE but no DELETE; Settings, inventory and sync grants are table-scoped. The controlled setup helper is the only initialization lane. `Database__Initialize` is Development-only initial lab setup and does not upgrade an existing schema.

## IIS Windows sign-in and local recovery

For SQL connections under a gMSA, use **Settings → General → SQL Server → Windows service identity (including gMSA)** after configuring the IIS application pool/Windows service and SQL permissions through host/DBA administration. No gMSA account or password is entered in Argus; selecting the option does not change the process identity. Follow the [gMSA SQL setup and native verification checklist](database-connection-settings.md#use-a-gmsa-for-sql-access). This is independent of the browser sign-in configuration below.

1. Extract outside the running site; copy the **contents of app/** to the site's physical path, typically `C:\inetpub\Argus`. Keep the SDK-generated ANCM in-process web.config. Disable stdout/request-body logging except approved sanitized diagnosis.
2. Install the Windows Authentication role service and enable **both Anonymous Authentication and Windows Authentication** at the IIS application. Anonymous access preserves `/LocalLogin` and `/SignedOut`; Argus explicitly requests the native Windows scheme and sets `IISServerOptions.AutomaticAuthentication=false`. Only a verified WindowsPrincipal is converted into Windows app access. Do not add a trusted-header bypass or force an IIS-wide challenge. Check locked configuration sections if IIS returns 500.19.
3. Require HTTPS using the intended direct intranet name/certificate; confirm no usable plain HTTP binding. Verify its unique SPN, domain connectivity and managed-browser intranet zone/sign-in policy. Reverse proxies such as Tailscale Serve do not carry domain Windows credentials. Windows sign-in issues no app cookie; local cookies are Secure, HttpOnly and SameSite=Lax, expire after eight hours without sliding renewal and are validated against SQL on every request.
4. Grant app files read/execute only. Grant Modify to `wwwroot\map-tiles` only if in-app map imports are required, and to the persistent keyring. Never put keys/protected SQL/backup files inside a served directory.
5. Configure environment variables at the app-pool/site hosting layer, not just a developer shell. Set both environment names to Production. Preserve runtime configuration/keyring/tiles on upgrades and restart only in the approved maintenance window.
6. Sign in at **`/LocalLogin`** with the initially provisioned local administrator and change its initial password. Keep a tested, enabled password-backed local recovery administrator. Exactly three roles are seeded: **1 View, 2 User, 3 Administrator**. There is no demo role picker. `/Login` automatically challenges Windows on a supported host; it redirects to local login on Linux/unsupported hosts. `/SignedOut` prevents an automatic-login loop.
7. In **Settings → User Management**, add explicit domain security-group mappings by `DOMAIN\group` or domain group SID. The Windows host resolves and validates a domain `S-1-5-21-...` group SID and rejects user SIDs and built-ins. Highest matching role wins, resolved against current mappings per native request. No group match means denied with no user creation. Windows user provisioning uses the user SID, never username/email linking to local or retired LDAP accounts. Windows profile/enable controls remain editable; roles are group-managed. Legacy Directory rows stay read-only/unavailable and their history is preserved. See [Windows setup and acceptance](windows-authentication.md) and [credential/recovery controls](credential-access.md).

`Authentication:WindowsEnabled` defaults to true on Windows and false on Linux. Disable explicitly using host configuration if required; enabling it on Linux does not add Negotiate or an LDAP fallback. General Settings host availability is not a verified Kerberos/SSO result. Domain membership changes may require Windows token renewal even though stored mapping changes are read on every request.

## SolarWinds and offline map

- Verify actual read-only SWIS credentials, DNS/CA trust, metadata/timestamps and upstream schema before opt-in scheduled sync. See [SolarWinds integration](solarwinds-integration.md).
- Import the separately licensed PNG raster XYZ package using the PowerShell helper or Administrator **Map data**. Initial zoom 3, maximum 8. A folder existence check does not prove coverage. See [offline map tiles](offline-map-tiles.md).
- Exercise representative real tile requests at every zoom/site coordinate in an internet-blocked browser. Do not call upscaled placeholders detailed coverage.

## Native target acceptance gates

- [ ] Record target OS/runtime, archive/internal checksums, SQL schema version/grants and backup location without secrets.
- [ ] `/Login` challenges the native Windows scheme automatically on IIS, while `/LocalLogin` remains reachable anonymously and accepts only Local accounts. Wrong/unknown/inactive and blank local passwords fail generically; no Role POST admits anyone. Linux/unsupported hosts redirect to local login.
- [ ] View/User/Administrator log in through actual IIS HTTPS and read dashboard/map. Only Administrator sees/can access Node Inventory, Settings and Map data. View and User are denied canonical/legacy inventory GETs and inventory mutation POSTs, including valid-antiforgery submissions.
- [ ] User Management local create/edit/enable/disable/reset/readback works under the runtime SQL identity; no hash/ciphertext/plaintext password is rendered. Local role/status/reset changes revoke old cookies on the next request. Self/last-administrator and last-local-recovery protections work. Windows roles reject manual mutation while profile/enable changes work. Sign-out reaches `/SignedOut` without automatic re-entry.
- [ ] Restart IIS after changing the initially provisioned password/disabled state; bootstrap neither resets nor reactivates it. SQL and keyring persist.
- [ ] Domain group lookup accepts approved groups by name/SID and rejects user SIDs, built-in/well-known and unresolved groups. Matched users receive the highest mapped role; unmatched users are denied without provisioning. Verify user-SID continuity and no local/LDAP username collision linking.
- [ ] Remove/reduce mappings and disable a Windows app user; the next request loses the former grant. Test domain membership changes separately with a refreshed Windows token. Retired Directory accounts cannot authenticate or be edited; history remains intact.
- [ ] Capture real Kerberos tickets for the intended host/SPN/browser policy and test the approved NTLM allow/deny behavior. Test domain trust/connectivity and direct intranet access rather than proxy preview. A successful Windows login alone is not proof of Kerberos.
- [ ] Perform a disposable Administrator inventory lifecycle and verify SQL readback/upstream identity preservation; View/User inventory access remains denied. Test actual SWIS success/outage caching and representative map/static assets.
- [ ] Restore SQL plus protected config/keyring/map data to a separate host and verify recovery/rollback.

Native Windows Server/IIS installation, Windows security-group lookup, Kerberos tickets/NTLM policy, domain browser SSO, service-account remote authentication and actual SolarWinds remain target-host gates. Portable Linux SQL/local-login tests and historical LDAP evidence are not substitutes for them.
