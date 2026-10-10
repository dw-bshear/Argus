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

Coverage is an asset acceptance gate, not a JavaScript setting. The local lab audit found complete XYZ grids at z3–z6 (64, 256, 1024, 4096 PNGs), but only 494 of 16384 possible z7 tiles and 1836 of 65536 possible z8 tiles. The separately available z3–z6 package contains 5440 files. The application's local set totals 7770 PNGs; **it is not a complete world z3–z8 tile package**. Validate imagery quality, license/attribution and each required region before accepting higher-zoom coverage. Do not synthesize/upscale lower-zoom tiles and describe them as detailed map data. The app shows a coverage warning when a tile is absent.

The current browser requests `.png` URLs. Use PNG raster XYZ packages for the deployed basemap. Importers may accept other raster extensions, but importing JPEG/WebP alone does not make those assets render at the fixed PNG URL. A zoom-folder/count check proves neither geographic completeness nor license suitability.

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

Administrators can update offline map data from within Argus after installation. Sign in with an Argus account in the `Administrator` role and open **Map data** from the navigation bar. The in-app importer accepts the same raster XYZ `.zip` package described below and copies the selected zoom folders into the local `/map-tiles/` directory.

The command-line import script remains available for scripted installs, recovery, or environments where administrators prefer to stage the map package before the first web sign-in.

Run the import script on the IIS server after the Argus application files are deployed:

```powershell
.\tools\Import-ArgusMapTiles.ps1 `
  -TilePackage D:\InstallMedia\ArgusMapTiles-z3-z8-2026Q4.zip `
  -Destination C:\inetpub\Argus\wwwroot\map-tiles
```

The script verifies that zoom folders 3 through 8 are present, prints the SHA-256 hash for zip packages, copies the tiles into the IIS-served folder, and reports the imported tile count.

If the tile package only contains a smaller range, pass the matching range explicitly. For example, a Protomaps extract created with `--maxzoom=6` should be imported with:

```powershell
.\tools\Import-ArgusMapTiles.ps1 `
  -TilePackage D:\InstallMedia\ArgusMapTiles-z3-z6-protomaps.zip `
  -Destination C:\inetpub\Argus\wwwroot\map-tiles `
  -RequiredZoomLevels @(3,4,5,6)
```

## Where to obtain map data

Argus keeps map data out of GitHub so each organization can choose an appropriate basemap, license, and coverage area. The current import script expects a raster XYZ tile package laid out as `{z}\{x}\{y}.png`. If a provider supplies vector tiles, MBTiles, or PMTiles, export or convert the selected map into raster XYZ tiles before running `Import-ArgusMapTiles.ps1`.

Recommended sources to evaluate:

| Source | Browse/select maps | Typical output | Notes |
| --- | --- | --- | --- |
| OpenMapTiles | <https://openmaptiles.org/> | Vector tiles, styles, and self-hosting/export workflows | Good open-source-oriented path for self-hosted maps. Use a style/export pipeline to produce the Argus raster XYZ package for the selected coverage and zoom range. |
| MapTiler | <https://www.maptiler.com/maps/> | Styled map packages, hosting/server products, and export tooling | Good choice for polished light/dark/topographic styles. Confirm offline/server licensing before production use, then export the selected area/zooms into the Argus import layout. |
| Protomaps | <https://protomaps.com/> | PMTiles/vector-oriented offline map packages | Good modern offline map source. Argus currently imports raster XYZ folders, so use Protomaps as source data or add PMTiles support before importing directly. |

Do not bulk-download public map tiles from OpenStreetMap, Google, Bing, or similar public tile servers unless their terms explicitly allow the exact offline use. For Argus installs, prefer provider-supported exports, self-hosted generation, or an internally approved tile package.

## Map behavior before tiles are installed

The `/Map` page still loads Leaflet and Argus location markers even when tiles have not been imported. If the tile requests fail, the page shows a warning that the post-install tile import task is still required.

## Storage planning

A full world raster tile set for zoom levels 3 through 8 contains about 87,360 tiles. Depending on image format and style, practical storage can range from roughly 1 GB to 18 GB. This should remain manageable on the current development host, but production sizing should be verified against the actual tile package before deployment.
