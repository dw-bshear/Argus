# Argus

Argus is a WAN location health dashboard inspired by the idea of a “many-eyed watcher.” It imports monitored node status from SolarWinds, allows administrators to group nodes into WAN locations, and presents each location as a simple green, yellow, or red status indicator for quick operational awareness.

## Current preview implementation

This repository contains a tested ASP.NET Core/Razor Pages preview implementation:

- Dashboard showing green/yellow/red WAN location rollups
- SolarWinds-style node inventory with local friendly display names
- Location Manager create/edit/disable, assignment and annotation workflows with a visible unassigned queue
- Offline map at initial zoom 3 and maximum zoom 8 (approved raster tiles imported separately)
- Leaflet-based map page with local tile URL support and clustered WAN location markers
- Light/dark mode toggle stored in the browser
- Tested domain logic for node health rollups, friendly names, map defaults, and role permissions
- EF Core persistence model for Argus-owned data: locations, assignments, node annotations, roles, users, settings, and sync runs
- Configurable read-only SWIS import with cached inventory, sanitized sync history, manual sync and opt-in polling
- Production IIS Windows identity mapped to active database users/roles; Development-only demo role sign-in
- Reproducible Windows/IIS package with generated SQL schema, installation helper, checklist and checksums

Only Development can use an in-memory/demo fallback. Production requires SQL Server and never offers demo sign-in or demo inventory. Configure `ConnectionStrings:DefaultConnection` or an ACL-protected `ConnectionStrings:DefaultConnectionFile`. Initialize an empty schema with `--initialize-database` using a separate setup identity before starting runtime. This initial-schema path does not migrate older databases.

## Intended deployment target

Argus is being built for a Windows Server/IIS environment. Production persistence should use SQL Server, preferably a separate Argus database on the same SQL Server infrastructure used for SolarWinds rather than writing into the SolarWinds database.

## User roles

Argus is expected to serve mostly read-only users plus a smaller group of users who manage node grouping data.

- **Viewer** — read-only access to dashboards, node summaries, and maps.
- **Location Manager** — can create WAN locations, assign imported SolarWinds nodes, add friendly names, and maintain map coordinates.
- **Administrator** — can manage system settings, SolarWinds integration and map imports. Database connections and stored user/role provisioning are host/DBA-controlled, not browser-editable.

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

To run against SQL Server, provide a connection string through configuration or environment variables. Example shape:

```powershell
$env:ConnectionStrings__DefaultConnectionFile="C:\ProgramData\Argus\runtime-sql.txt"
dotnet run --project .\Argus.Web\Argus.Web.csproj -- --initialize-database
```

## Documentation

- [Architecture notes](docs/architecture.md)
- [Windows Server/IIS deployment notes](docs/windows-server-iis.md)
- [Offline map tile import](docs/offline-map-tiles.md)
- [SolarWinds integration](docs/solarwinds-integration.md)

## Verification boundaries

Linux validates SQL persistence, application role guards, authenticated HTTP workflows and a controlled HTTPS SWIS-shaped endpoint. Native Windows Server/IIS token handling and a real SolarWinds endpoint still require target validation. Local map data must be audited for actual geographical coverage; folders at zooms 7/8 do not by themselves prove complete detailed coverage. See the deployment checklist before promotion.

```bash
python3 tools/package-windows.py --output ./artifacts/windows --version 2026.0.1
```
