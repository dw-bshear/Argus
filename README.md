# Argus

Argus is a WAN location health dashboard inspired by the idea of a “many-eyed watcher.” It imports monitored node status from SolarWinds, allows administrators to group nodes into WAN locations, and presents each location as a simple green, yellow, or red status indicator for quick operational awareness.

## Versioning

The current testing/evaluation baseline is **1.0.0**. Argus uses **MAJOR.MINOR.PATCH**:

- **Major**: breaking changes to supported behavior, configuration, or upgrade compatibility.
- **Minor**: new features or substantial enhancements that preserve compatibility.
- **Patch**: compatible bug fixes, security fixes, and small UI or usability adjustments.

Version changes are selected by impact, not by date or commit count. Each delivered update gets the appropriate increment; minor increments reset patch to zero, and major increments reset minor and patch to zero. Establishing this baseline does not imply production acceptance.

`Argus.Web/Argus.Web.csproj` is the product version source for assembly metadata, package filenames, and package manifests. Packaging reads it automatically and rejects a conflicting `--version`. Record delivered changes in [CHANGELOG.md](CHANGELOG.md), with newest versions first. Product numbering is separate from SQL schema upgrade numbers and third-party dependency versions; previously distributed calendar-numbered artifacts remain unchanged.

## Current preview implementation

This repository contains a tested ASP.NET Core/Razor Pages preview implementation:

- Dashboard showing green/yellow/red WAN location rollups
- SolarWinds-style node inventory with local friendly display names
- User create/edit/disable, assignment and annotation workflows with a visible unassigned queue
- Offline map at initial zoom 3 and maximum zoom 8 (approved raster tiles imported separately)
- Leaflet-based map page with local tile URL support and clustered WAN location markers
- Light/dark mode toggle stored in the browser
- Tested domain logic for node health rollups, friendly names, map defaults, and role permissions
- EF Core persistence model for Argus-owned data: locations, assignments, node annotations, roles, users, settings, and sync runs
- Configurable read-only SWIS import with cached inventory, sanitized sync history, manual sync and opt-in polling
- Administrator-only node links to a separately configured SolarWinds web console; general-user pages and APIs omit link destinations
- Standalone username/password login in both environments, hashed local accounts, database-revalidated cookies and Settings User Management
- Configurable AD/LDAP paged import and stored-directory-identity login; imported users start disabled View pending activation
- Reproducible Windows/IIS package with generated SQL schema, installation helper, checklist and checksums

Only Development can use an in-memory/demo fallback. Production requires SQL Server and never offers demo sign-in or demo inventory. Configure `ConnectionStrings:DefaultConnection` or an ACL-protected `ConnectionStrings:DefaultConnectionFile`. Initialize an empty schema with `--initialize-database` using a separate setup identity before starting runtime. Existing databases require the privileged versioned [credential upgrade 002](docs/sql/002-credential-access.sql) and [runtime grants](docs/sql/002-runtime-grants.sql), not runtime schema patching. Production also requires a persistent `Authentication:KeyRingPath` outside app/source paths. First-time installation prompts in the setup terminal for an initial password and confirmation for username `admin`, with neither entry echoed; there is no installation/Production default password. For unattended setup, explicitly supply `Authentication:InitialAdminPasswordFile` (preferred for automation) or trusted `Authentication:InitialAdminPassword` configuration instead. Existing `admin` accounts are preserved without prompting and need no initial-password setting on restart. Only Development web startup defaults to the preview `admin` / `password1234` credential; explicit database setup never uses that default.

## Intended deployment target

Argus is being built for a Windows Server/IIS environment. Production persistence should use SQL Server, preferably a separate Argus database on the same SQL Server infrastructure used for SolarWinds rather than writing into the SolarWinds database.

## User roles

Argus is expected to serve mostly read-only users plus a smaller group of users who manage node grouping data.

- **View** — read-only access to dashboards, node summaries, and maps.
- **User** — can create WAN locations, assign imported SolarWinds nodes, add friendly names, and maintain map coordinates.
- **Administrator** — can manage system settings, SolarWinds integration and map imports. User/role management and AD/LDAP import are in Settings. Database connectivity remains host/DBA-controlled.

## Health rollup rules

For each Argus location:

- **Green** — all assigned monitored nodes are up.
- **Yellow** — at least one assigned node is down, but at least one node is still up.
- **Red** — all assigned monitored nodes are down.
- **Unknown** — no assigned nodes or insufficient status data.

## Development

```bash
dotnet test
dotnet run --project Argus.Web/Argus.Web.csproj --urls http://127.0.0.1:5088 --environment Development
```

To run against SQL Server, provide a connection string through configuration or environment variables. Run fresh initialization in an interactive terminal and enter/confirm the initial `admin` password when prompted (12–1024 characters). Use a separate privileged setup identity for initialization and a persistent external keyring. Example configuration shape:

```powershell
$env:ConnectionStrings__DefaultConnectionFile="C:\ProgramData\Argus\setup-sql.txt"
$env:Authentication__KeyRingPath="C:\ProgramData\Argus\keys"
dotnet run --project .\Argus.Web\Argus.Web.csproj -- --initialize-database
```

## Documentation

- [Credential login, user management and AD/LDAP](docs/credential-access.md)
- [Architecture notes](docs/architecture.md)
- [Windows Server/IIS deployment notes](docs/windows-server-iis.md)
- [Offline map tile import](docs/offline-map-tiles.md)
- [SolarWinds integration](docs/solarwinds-integration.md)

## Verification boundaries

Linux validates SQL persistence, application role guards, authenticated HTTP workflows and a controlled HTTPS SWIS-shaped endpoint. Native Windows Server/IIS deployment, actual enterprise AD TLS/UAC/GUID behavior and a real SolarWinds endpoint still require target validation. An isolated real OpenLDAP fixture validates application search/import/bind, not enterprise AD acceptance. Local map data must be audited for actual geographical coverage; folders at zooms 7/8 do not by themselves prove complete detailed coverage. See the deployment checklist before promotion.

```bash
python3 tools/package-windows.py --output ./artifacts/windows
```
