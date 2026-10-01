# Windows Server / IIS deployment notes

Argus is intended to run as an ASP.NET Core application behind IIS on Windows Server.

## Target components

- Windows Server 2022 or newer
- IIS with ASP.NET Core Hosting Bundle for the selected .NET runtime
- SQL Server database for Argus persistence
- Network access from the Argus server to the SolarWinds API/SWIS endpoint

## Publish shape

Development publish command:

```powershell
dotnet publish .\Argus.Web\Argus.Web.csproj -c Release -o C:\Deploy\Argus
```

The IIS site/application should point to the published folder. Production configuration should be provided through IIS environment variables, appsettings production transforms, or a protected configuration provider. Do not commit production connection strings, SolarWinds credentials, or SQL credentials to the repository.

## SQL Server guidance

Use a dedicated Argus database even if the database is hosted on the same SQL Server instance used by SolarWinds. Argus should not write into SolarWinds database tables.

Expected configuration key:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=SQLSERVER;Database=Argus;Integrated Security=True;TrustServerCertificate=True"
  }
}
```

For IIS, set the equivalent environment variable on the application pool or IIS site:

```text
ConnectionStrings__DefaultConnection=Server=SQLSERVER;Database=Argus;Integrated Security=True;TrustServerCertificate=True
```

Sprint 1 uses EF Core `EnsureCreated` to bootstrap the MVP schema. Before production release, replace this with EF Core migrations and a controlled deployment step.

The application seeds the Viewer, Location Manager, and Administrator roles plus default map/SolarWinds settings on startup. Demo node/location data is only seeded when no SQL Server connection string is configured.

## IIS/authentication direction

Most users will view dashboards only. Argus should support a separate Location Manager role for users who can maintain groups and node metadata. The likely deployment direction is Windows Integrated Authentication with Argus-managed application roles.

## Offline map assets

The map page must not depend on public internet tile servers. Argus includes Leaflet and marker clustering assets in the application package, but imported map tiles are intentionally excluded from GitHub and release source.

After deploying the application package, run the post-install tile import task:

```powershell
.\tools\Import-ArgusMapTiles.ps1 `
  -TilePackage D:\InstallMedia\ArgusMapTiles-z3-z8-2026Q4.zip `
  -Destination C:\inetpub\Argus\wwwroot\map-tiles
```

Current product requirements are initial zoom level 3 and maximum zoom level 8, which keeps the offline map asset set more manageable than street-level maps. See [offline map tile import](offline-map-tiles.md) for the tile package contract and recommended map-data sources: OpenMapTiles, MapTiler, and Protomaps.

After installation, users in the Argus `Administrator` role can also open **Map data** inside the application and upload the prepared raster XYZ `.zip` package there. The in-app path supports ongoing map updates without adding tile packages to GitHub.
