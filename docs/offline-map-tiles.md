# Offline map tiles

Argus uses **Leaflet** for the WAN location map, but the application package does not include the full offline world tile set. Map tiles are imported as a **post-install** task so the GitHub repository and application release stay small and so disconnected environments can move map data separately.

## Runtime tile path

The map page loads raster tiles from the local Argus web root:

```text
/map-tiles/{z}/{x}/{y}.png
```

On a default IIS install this maps to:

```text
C:\inetpub\Argus\wwwroot\map-tiles\{z}\{x}\{y}.png
```

## Required zoom levels

The MVP map contract is:

```text
3..8
```

That gives users a world/regional view at startup and lets them zoom to city/metro-level detail without requiring street-level storage.

## Package separation

A normal Argus release package should look like:

```text
Argus-2026.x.x.zip
  app/
  tools/
    Import-ArgusMapTiles.ps1
  docs/
```

The offline tile package should be moved separately, for example:

```text
ArgusMapTiles-z3-z8-2026Q4.zip
```

Do not commit imported tile folders to Git. The repository tracks only `Argus.Web/wwwroot/map-tiles/README.txt`; actual tile files are ignored.

## Post-install import

Run the import script on the IIS server after the Argus application files are deployed:

```powershell
.\tools\Import-ArgusMapTiles.ps1 `
  -TilePackage D:\InstallMedia\ArgusMapTiles-z3-z8-2026Q4.zip `
  -Destination C:\inetpub\Argus\wwwroot\map-tiles
```

The script verifies that zoom folders 3 through 8 are present, prints the SHA-256 hash for zip packages, copies the tiles into the IIS-served folder, and reports the imported tile count.

## Map behavior before tiles are installed

The `/Map` page still loads Leaflet and Argus location markers even when tiles have not been imported. If the tile requests fail, the page shows a warning that the post-install tile import task is still required.

## Storage planning

A full world raster tile set for zoom levels 3 through 8 contains about 87,360 tiles. Depending on image format and style, practical storage can range from roughly 1 GB to 18 GB. This should remain manageable on the current development host, but production sizing should be verified against the actual tile package before deployment.
