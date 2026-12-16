# Windows Server / IIS install and upgrade checklist

This is a review/preview package, not a claim of native Windows acceptance. Cross-publishing and Linux SQL/HTTP/OpenLDAP tests do not prove an IIS installation or enterprise AD acceptance. Record the target-server checks below before promotion.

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
- Firewall/DNS/CA-chain/CRL/time infrastructure for only approved SQL, SWIS and LDAP/LDAPS hosts. No public/untrusted Kestrel listener or identity-header proxy.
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

The helper forces **both** environment names to Production, disables demo inventory, supplies the keyring path, initializes schema/reference data/bootstrap admin and exits; it restores previous environment values afterward. It does not start a web server. `EnsureCreated` is only an initial empty-schema path, **not** an upgrade engine. Production has no default password. Normal web/IIS startup never prompts. Existing `admin` accounts require no initial-password setting on subsequent starts. Neither restarting nor re-running setup resets changed credentials or reactivates disabled users.

## Existing-database upgrade 002

1. Review schema SQL and the affected runtime grants. Take a full SQL backup, preserve the matching keyring/protected configuration and stage the previous application package for rollback. Record locations without secret values.
2. Stop all Argus workers during the maintenance window. Do not modify the SolarWinds database.
3. In SSMS or an approved SQL tool as the privileged DBA/setup identity, explicitly select the intended Argus database and apply `docs/sql/002-credential-access.sql`.
4. The script is transactional and versioned in `ArgusSchemaVersions`, adds credential/directory columns and unique indexes idempotently, and retains original role IDs/User.RoleId assignments, users, disabled states, locations, nodes and assignments. Roles 1/2 are renamed **View/User**. It does not seed plaintext passwords, delete users or reactivate accounts. A duplicate normalized username or unexpected role ID aborts for DBA review. Re-running the script is safe.
5. Apply `docs/sql/002-runtime-grants.sql`; add the existing dedicated runtime database user to `argus_runtime` with `ALTER ROLE argus_runtime ADD MEMBER [your_runtime_user]`. Account bootstrap/login lockout, user management and directory sync now require narrowly scoped **SELECT/INSERT/UPDATE on Users**, not only SELECT. Directory configuration/protected secret uses the existing Settings table; no new broad role or schema rights are needed.
6. Deploy the staged application, preserving protected files/keyring/map tiles. Test the actual runtime identity before accepting the change. Never replace runtime credentials with the setup credential to hide a grant failure.
7. On rollback, stop workers and restore the old app **and** reviewed database/keyring backup as a coordinated operation; do not assume an older binary can safely run indefinitely against a forward-upgraded schema. Validate rollback on a separate disposable database first.

Legacy users are preserved as local accounts without hashes; assign passwords through User Management when appropriate. An existing `admin` username is not overwritten by bootstrap even if disabled or unpassworded. Resolve legacy-only administrator recovery with an approved DBA/setup procedure, not ad hoc plaintext password SQL.

## Runtime host configuration

```text
ConnectionStrings__DefaultConnectionFile=C:\ProgramData\Argus\runtime-sql.txt
Authentication__KeyRingPath=C:\ProgramData\Argus\keys
ASPNETCORE_ENVIRONMENT=Production
DOTNET_ENVIRONMENT=Production
```

The protected SQL file contains the connection string, preferably Integrated Security under the runtime identity with `Encrypt=True;TrustServerCertificate=False`. A file overrides a direct `ConnectionStrings__DefaultConnection` value if both are set. Neither file content nor password values are printed. Do not put passwords in checked-in appsettings, web.config, scripts or tickets.

Runtime startup does not create/ALTER/patch Production schema. Give no SA/broad database-role/DDL rights; use the packaged application-specific grants. Roles require SELECT only; Users requires SELECT/INSERT/UPDATE but no DELETE; Settings, inventory and sync grants are table-scoped. The controlled setup helper is the only initialization lane. `Database__Initialize` is Development-only initial lab setup and does not upgrade an existing schema.

## IIS credential login

1. Extract outside the running site; copy the **contents of app/** to the site's physical path, typically `C:\inetpub\Argus`. Keep the SDK-generated ANCM in-process web.config. Disable stdout/request-body logging except approved sanitized diagnosis.
2. Enable **Anonymous Authentication** at the IIS transport layer and disable **Windows Authentication** for this credential-login deployment. Authentication/admission occurs in Argus cookie login. Do not add a Windows/header identity bypass. Check locked configuration sections if IIS returns 500.19.
3. Require HTTPS using the intended name/certificate; confirm no usable plain HTTP binding. Production cookies are Secure, HttpOnly and SameSite=Lax, expire after eight hours without sliding renewal and are validated against SQL on every request.
4. Grant app files read/execute only. Grant Modify to `wwwroot\map-tiles` only if in-app map imports are required, and to the persistent keyring. Never put keys/protected SQL/backup files inside a served directory.
5. Configure environment variables at the app-pool/site hosting layer, not just a developer shell. Set both environment names to Production. Preserve runtime configuration/keyring/tiles on upgrades and restart only in the approved maintenance window.
6. Sign in at standalone `/Login` with the initially provisioned local administrator, change its initial password, then manage local/imported users in **Settings → User Management**. Keep a password-backed local recovery administrator. Exactly three roles are seeded: **1 View, 2 User, 3 Administrator**. There is no demo role picker and no automatic Windows/LDAP user admission.
7. Configure Active Directory under **Settings → Directory / LDAP** using a read-only bind account, trusted LDAPS/StartTLS, constrained base/filter and field mappings. Test, import disabled View accounts, then explicitly activate permitted users. See [credential and directory access](credential-access.md).

## SolarWinds and offline map

- Verify actual read-only SWIS credentials, DNS/CA trust, metadata/timestamps and upstream schema before opt-in scheduled sync. See [SolarWinds integration](solarwinds-integration.md).
- Import the separately licensed PNG raster XYZ package using the PowerShell helper or Administrator **Map data**. Initial zoom 3, maximum 8. A folder existence check does not prove coverage. See [offline map tiles](offline-map-tiles.md).
- Exercise representative real tile requests at every zoom/site coordinate in an internet-blocked browser. Do not call upscaled placeholders detailed coverage.

## Native target acceptance gates

- [ ] Record target OS/runtime, archive/internal checksums, SQL schema version/grants and backup location without secrets.
- [ ] Standalone Login has no menus/statistics/identity in light/dark modes, including when already authenticated. Anonymous protected pages/API redirect there. Wrong/unknown/inactive and blank-password logins fail generically; no Role POST admits anyone.
- [ ] View/User/Administrator log in through actual IIS HTTPS and read dashboard/map/inventory. Only Administrator sees/can access Settings/Map data; View cannot POST inventory mutations; User can edit locations/assignments/annotations but not administrator handlers.
- [ ] User Management local create/edit/enable/disable/reset/readback works under the runtime SQL identity; no hash/ciphertext/plaintext password is rendered. Role/status/reset changes revoke old cookies on the next request. Self/last-administrator protection and password change/logout work.
- [ ] Restart IIS after changing the default password/disabled state; bootstrap neither resets nor reactivates it. SQL and keyring persist.
- [ ] Actual AD trusted LDAPS/StartTLS test/search/import succeeds using objectGUID/UAC mapping. Imported accounts remain disabled View until activated; known active users bind, unknown/inactive/disabled users do not. Complete successful sync disables missing/disabled users but failed/incomplete search does not mass-disable. Profile refresh preserves privilege decisions; directory resets/local fallback are impossible.
- [ ] Validate chain/hostname failures, referral refusal, expired/old cookies, directory outage and narrowed firewall rules on the Windows target. Check the S.DS.Protocols native Windows path rather than treating Linux OpenLDAP as AD acceptance.
- [ ] Perform a disposable User inventory lifecycle and verify SQL readback/upstream identity preservation. Test actual SWIS success/outage caching and representative map/static assets.
- [ ] Restore SQL plus protected config/keyring/map data to a separate host and verify recovery/rollback.

Native Windows Server/IIS installation, enterprise AD/CA/UAC/GUID acceptance, service-account remote authentication and actual SolarWinds remain target-host gates. Controlled Linux SQL/HTTP/OpenLDAP execution is evidence for application behavior, not a substitute for them.
