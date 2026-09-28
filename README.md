# Argus

Argus is a WAN location health dashboard inspired by the idea of a “many-eyed watcher.” It imports monitored node status from SolarWinds, allows administrators to group nodes into WAN locations, and presents each location as a simple green, yellow, or red status indicator for quick operational awareness.

## Current scaffold

This repository currently contains the first ASP.NET Core/Razor Pages scaffold for Argus:

- Dashboard showing green/yellow/red WAN location rollups
- SolarWinds-style node inventory with local friendly display names
- Location grouping workspace concept for Location Managers
- Offline map page concept with initial zoom level 3 and maximum zoom level 8
- Leaflet-based map page with local tile URL support and clustered WAN location markers
- Light/dark mode toggle stored in the browser
- Tested domain logic for node health rollups, friendly names, map defaults, and role permissions
- EF Core persistence model for Argus-owned data: locations, assignments, node annotations, roles, users, settings, and sync runs

When no SQL Server connection string is configured, Argus uses an EF Core in-memory database and seeds demo data so the UI can be reviewed quickly. Production deployments should configure `ConnectionStrings:DefaultConnection` and use SQL Server.

## Intended deployment target

Argus is being built for a Windows Server/IIS environment. Production persistence should use SQL Server, preferably a separate Argus database on the same SQL Server infrastructure used for SolarWinds rather than writing into the SolarWinds database.

## User roles

Argus is expected to serve mostly read-only users plus a smaller group of users who manage node grouping data.

- **Viewer** — read-only access to dashboards, node summaries, and maps.
- **Location Manager** — can create WAN locations, assign imported SolarWinds nodes, add friendly names, and maintain map coordinates.
- **Administrator** — can manage system settings, SolarWinds integration, SQL Server configuration, and role assignments.

## Health rollup rules

For each Argus location:

- **Green** — all assigned monitored nodes are up.
- **Yellow** — at least one assigned node is down, but at least one node is still up.
- **Red** — all assigned monitored nodes are down.
- **Unknown** — no assigned nodes or insufficient status data.

## Development

```bash
export DOTNET_ROOT=${HOME}/.dotnet
export PATH=${HOME}/.dotnet:$PATH

dotnet test
dotnet run --project Argus.Web/Argus.Web.csproj --urls http://127.0.0.1:5088
```

To run against SQL Server, provide a connection string through configuration or environment variables. Example shape:

```powershell
$env:ConnectionStrings__DefaultConnection="Server=SQLSERVER;Database=Argus;Integrated Security=True;TrustServerCertificate=True"
dotnet run --project .\Argus.Web\Argus.Web.csproj
```

## Documentation

- [Architecture notes](docs/architecture.md)
- [Windows Server/IIS deployment notes](docs/windows-server-iis.md)
- [Offline map tile import](docs/offline-map-tiles.md)
- [SolarWinds integration plan](docs/solarwinds-integration.md)
