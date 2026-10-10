# Windows Server / IIS install checklist

This is a review/preview deployment package, not a claim of native Windows acceptance. Linux tests and cross-publishing do not prove an IIS installation. Record the target-server checks below before production use.

## Reproduce and verify the package

Build with the repository SDK and locked NuGet graph on a connected build workstation (Python 3 and .NET SDK required):

```powershell
dotnet test -c Release
python tools/package-windows.py --version 2026.0.1 --output C:\Deploy\ArgusPackages
```

The script restores in locked mode, publishes Release `win-x64` framework-dependent output, emits the SQL schema from the EF model without a SQL connection, and bundles `app/`, `tools/`, `docs/`, README, `package-manifest.json` and `SHA256SUMS.txt`. The outer `.zip.sha256` uses a relative filename. ZIP ordering/timestamps are stable; reproduce using the same source/SDK/dependency graph. The manifest records source commit and dirty-worktree status. Packages built before the parent review/commit are explicitly dirty previews and must be rebuilt from the final commit for distribution.

Verify the outer SHA-256 with `Get-FileHash`; verify every internal SHA256SUMS entry after extraction. Transfer the approved Hosting Bundle, application zip and licensed raster tile package separately into disconnected environments. NuGet restore is a build-workstation prerequisite, not a requirement on the target IIS server. For an offline rebuild, pre-stage the locked NuGet packages and the exact SDK, then build with an approved local package source.

## Server prerequisites

- [ ] Windows Server 2022 or newer; supported SQL Server dedicated **Argus** database.
- [ ] IIS Web Server with Windows Authentication, management tools and static content role services.
- [ ] Matching x64 ASP.NET Core Hosting Bundle for the application's .NET 9 runtime. The package is not self-contained. Install/repair the bundle after IIS installation and restart IIS during an approved window. Reassess framework support/security updates before production promotion.
- [ ] Domain membership, DNS name and trusted HTTPS certificate; use HTTPS only for user access.
- [ ] Dedicated application pool, **No Managed Code**, x64 enabled, one worker process for the initial polling implementation.
- [ ] Approved gMSA/domain service identity when accessing remote SQL/SWIS through Windows credentials. SQL/SWIS calls run as the application identity, not an impersonated browser user.
- [ ] Inbound HTTPS to IIS; outbound SQL port and SWIS configured HTTPS port only to approved hosts; DNS, CA-chain/CRL and time/domain infrastructure available.
- [ ] No direct public Kestrel listener or untrusted authentication proxy. Argus does not accept identity headers.

## SQL schema and configuration

Create an empty dedicated database through the DBA. Never point Argus at the SolarWinds database. Create schema with a temporary setup identity, either review/apply `docs/Argus-schema.sql` then initialize reference data, or use the packaged helper:

```powershell
.\tools\Initialize-ArgusDatabase.ps1 -AppPath C:\inetpub\Argus `
  -ConnectionStringFile C:\ProgramData\Argus\setup-sql.txt
```

The protected setup file contains a SQL connection string. Prefer Windows integrated security with the setup identity. The helper runs `dotnet Argus.Web.dll --initialize-database`, uses EF EnsureCreated on an empty database, seeds three roles/five settings and exits without starting a web server or seeding demo inventory. Remove/escrow the setup file and revoke setup privileges afterward. EnsureCreated is an initial-schema path, **not an incremental migration engine**. Existing installations require DBA-reviewed schema changes and backup/rollback; don't assume this command upgrades an older schema. `LastPolledUtc` is nullable in the current schema.

Configure the runtime using one of:

```text
ConnectionStrings__DefaultConnection=Server=sql.example.com;Database=Argus;Integrated Security=True;Encrypt=True;TrustServerCertificate=False
ConnectionStrings__DefaultConnectionFile=C:\ProgramData\Argus\runtime-sql.txt
ASPNETCORE_ENVIRONMENT=Production
DOTNET_ENVIRONMENT=Production
```

Use only one connection source; a file takes precedence when both are set. File contents are never printed by the application. Restrict file ACLs to Administrators and the app-pool identity; keep it outside the web root and package. SQL passwords must not be committed to appsettings, web.config or scripts. Runtime Production startup refuses a missing SQL connection, does not create schema, and never activates demo sign-in/demo data even if Demo settings are supplied. `Database__Initialize` applies only to explicit Development lab setup; use the CLI for production setup.

Use a separately provisioned runtime database user, not SA/db_owner. Starting from a blank runtime permission set, grant the application's current data operations on its eight tables (review further row/operation separation for your deployment):

```sql
GRANT SELECT ON dbo.Roles TO [ArgusRuntime];
GRANT SELECT, INSERT ON dbo.Settings TO [ArgusRuntime];
GRANT UPDATE ON dbo.Settings TO [ArgusRuntime];
GRANT SELECT ON dbo.Users TO [ArgusRuntime];
GRANT SELECT, INSERT, UPDATE ON dbo.Locations TO [ArgusRuntime];
GRANT SELECT, INSERT, UPDATE ON dbo.SolarWindsNodes TO [ArgusRuntime];
GRANT SELECT, INSERT, UPDATE ON dbo.NodeAnnotations TO [ArgusRuntime];
GRANT SELECT, INSERT, UPDATE ON dbo.NodeLocationAssignments TO [ArgusRuntime];
GRANT SELECT, INSERT, UPDATE ON dbo.SyncRuns TO [ArgusRuntime];
```

Reference roles/settings must already exist before runtime startup; DBA owns user/role provisioning. Runtime must not have CREATE/ALTER/DROP rights. Test grants under the actual service identity. Back up SQL plus protected host configuration and map-license/attribution data; test restoring to a separate instance before rollout.

## IIS and role admission

1. Extract the approved package outside the running site. Copy **app contents**, not the whole package root, to `C:\inetpub\Argus`. Preserve protected config and previously imported map data during upgrades. Point the IIS site's physical path there.
2. The SDK-generated `web.config` includes the ASP.NET Core Module handler and in-process hosting; keep stdout logging disabled except for a controlled diagnosis. Do not store credentials in logs.
3. In IIS Manager, enable **Windows Authentication** and disable **Anonymous Authentication** on this site. These are server/site settings, not launchSettings.json. Ensure the authentication configuration sections are enabled/unlocked appropriately; a locked section may cause 500.19. Reapply/verify settings when deploying a new web.config.
4. Bind only the intended HTTPS name/certificate. Restrict access to the intended internal network. Enable the site's SSL requirement; verify there is no usable plain HTTP binding.
5. Grant app files read/execute to the app-pool identity. Grant Modify only to the runtime `wwwroot\map-tiles` destination if in-app import is required, and a protected persistent Data Protection key directory configured by host policy for antiforgery continuity. Restrict install/config/key directories and deny public backup-file exposure.
6. Configure environment variables at the IIS app-pool/site hosting layer, not a developer shell. Set **both `ASPNETCORE_ENVIRONMENT=Production` and `DOTNET_ENVIRONMENT=Production`**; inherited DOTNET_ENVIRONMENT can otherwise take precedence. The setup helper saves/sets/restores both names and disables inherited demo seeding; package schema generation also forces both names to Production and Demo__SeedData=false. Recycle only during the approved install window. Use one worker and disable overlapping recycling (or stop/start during maintenance); the process-local sync gate cannot coordinate multiple workers.
7. Provision active `Users` rows through a DBA-controlled process with the **exact Windows DOMAIN\account identity** and the seeded RoleId. Admission is not automatic. Example using an approved neutral test domain:

```sql
INSERT INTO dbo.Users (UserKey, DisplayName, Email, IsActive, RoleId, CreatedUtc)
VALUES (N'EXAMPLE\reviewer', N'Reviewer', NULL, 1, 1, SYSDATETIMEOFFSET());
```

Seeded roles: 1 Viewer (read-only), 2 Location Manager (local grouping/annotations), 3 Administrator (grouping plus integrations/settings/map import). Production resolves active stored roles on each request, discards Windows-group role claims, denies unknown/inactive identities and never self-provisions users. Role name parsing is an allowlist, not numeric enum parsing. No user-role management UI is included in this batch. Windows authentication comes from IIS/ANCM, not request headers. Native Windows logout cannot end the user's OS session; use browser/session policy rather than promising cookie logout for IIS.

## SolarWinds and offline map

- [ ] Configure and verify the read-only SWIS credential strategy, DNS/port/CA trust, inventory schema and timestamps before enabling scheduled sync. See [SolarWinds integration](solarwinds-integration.md).
- [ ] Import the approved licensed **PNG raster XYZ** map package after installation using `tools/Import-ArgusMapTiles.ps1` or Administrator **Map data**. Zoom 3 is initial; maximum zoom is 8. Package tiles separately; a zoom-folder existence check does not prove geographical completeness. See [offline map](offline-map-tiles.md).
- [ ] Verify representative real map requests at each zoom and relevant site coordinates, in an internet-blocked browser. Never create upscaled placeholder z7/z8 tiles and call them detailed coverage.

## Native target acceptance / rollback gate

- [ ] Record server/runtime versions, package/internal checksum results, SQL schema/grants and backup location without secrets.
- [ ] IIS worker starts successfully; mapped Viewer, Location Manager and Administrator each open dashboard/inventory/map.
- [ ] Anonymous request is challenged; unknown/disabled Windows identity denied; spoofed identity headers confer no access. Viewer cannot POST location/annotation; Manager cannot POST integration/import; Administrator can sync.
- [ ] Manager creates, edits, disables and assigns a disposable site/node; SQL readback confirms local annotations and preserved upstream IDs/caption/IP.
- [ ] Live SWIS import succeeds with actual status/last-polled metadata; an outage records Failed while dashboard remains available.
- [ ] All JS/CSS and authorized tiles return nonempty expected content types, without external tile/CDN calls.
- [ ] Restart IIS and confirm persistence. Restore SQL/config/map data on a separate host and verify recovery. Upgrade must preserve runtime config, data and tiles; stage rollback app files and database backup before any schema change.

Native Windows Server/IIS installation, Windows-token handling, service-account remote authentication and live SolarWinds validation are pending until an actual target is available. Do not substitute Linux HTTP smoke results for these checks.

Primary Windows-auth reference: <https://learn.microsoft.com/en-us/aspnet/core/security/authentication/windowsauth?view=aspnetcore-9.0>.
