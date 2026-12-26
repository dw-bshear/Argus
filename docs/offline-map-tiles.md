# Offline map tiles

Argus uses **Leaflet** for the WAN location map, but the application package does not include the full offline world tile set. Map tiles are imported as a **post-install** task so the GitHub repository and application release stay small and so disconnected environments can move map data separately.

## Direct PMTiles upload

Administrators can upload a `.pmtiles` file under **Map data → PMTiles archive**. Argus stages and validates it, then atomically switches the active manifest. No separate map server or browser CDN is required. The locally bundled official `pmtiles` 4.5.0 library uses authenticated HTTP byte-range requests to `/map-data/{sha256}.pmtiles`: its Leaflet raster adapter for raster, or its MapLibre Protocol for Protomaps vector tiles. Existing ZIP tiles remain available; **Use existing ZIP tiles** switches back without deleting archives. A rejected/cancelled upload does not replace the previous active archive. Already-open maps keep reading their immutable version; reload the map to select a newly activated version.

**Support boundary:** PMTiles v3 containing Protomaps Basemap v4 MVT, or PNG/JPEG/WebP raster tiles; internal and tile compression must be none or gzip. Vector metadata must identify `Protomaps Basemap`, declare a 4.x schema version, and contain exactly the nine standard layers (`boundaries`, `buildings`, `earth`, `landcover`, `landuse`, `places`, `pois`, `roads`, `water`) with string `kind` fields. OpenMapTiles/arbitrary MVT, MLT, AVIF, unknown tile types, Brotli and Zstandard are rejected. This is a schema contract check, not a cryptographic source attestation. The filename alone does not identify the tile type. Upload validation checks header/version, section ranges/overlap, root-directory references, zoom/bounds and bounded JSON metadata. It is not an exhaustive decode of all leaf directories/tile payloads, a coverage audit or a license check. Missing tiles show the coverage warning; archive/network failures return to ZIP tiles while retaining Argus location markers. Attribution is displayed as escaped literal text, never executable uploaded HTML.

### External persistent storage and upload limits

Configure application settings (environment variable names shown):

- `MapData__StoragePath`: service-owned absolute directory **outside both the source repository and publish tree**. Defaults to the service user's local application-data directory, `Argus/maps`; set an explicit durable path for IIS/systemd deployments. Ancestor symlinks are resolved before enforcing the external-storage boundary. Do not share one directory between multiple Argus processes; activation uses a single-process writer lock.
- `MapData__MaximumUploadBytes`: defaults to **536870912** (512 MiB), with an enforced maximum of **8589934592** (8 GiB). Limits apply to the declared upload length and actual copied stream. Metadata/root decompression is capped at 1 MiB, attribution at 4096 characters, and zoom at 26.
- `ASPNETCORE_TEMP`: a writable service-owned temporary directory outside source/publish paths for ASP.NET multipart buffering. For large archives, plan free space for multipart buffering, staging and the retained immutable archive. IIS/reverse-proxy request limits and request timeouts must also allow the chosen upload size plus multipart overhead. Argus's multipart limit includes 1 MiB overhead; its request cap is 8 GiB plus that overhead.

Only admitted users can read PMTiles and map-source metadata. Upload/fallback handlers are Administrator-only and require antiforgery tokens. The serving endpoint supports GET/HEAD, `206` ranges, `416`, ETags and conditional requests. It does not expose uploaded filenames, arbitrary filesystem paths, staging files or the manifest through static hosting. Archives are intentionally retained rather than deleted during active reads. Back up the map directory separately from application binaries; plan retention/disk cleanup during a maintenance window. ZIP import behavior and its existing storage location are unchanged.

### Protomaps vector assets and bounded extraction

MapLibre GL JS 5.0.1 is used as a Leaflet basemap layer; the existing Leaflet location health markers, clusters and popups remain independent. The bundled light style is generated from `@protomaps/basemaps` 5.7.2, for the Protomaps v4 tile schema, with English label preference. Fonts (including Devanagari shaping font) and v4 sprites are local. Style and resource URLs are fixed by Argus, never taken from archive metadata; cross-origin map resources are refused. MapLibre's bundled worker uses a local blob URL; deployments adding CSP must allow `worker-src 'self' blob:` and WebGL. No browser-time upstream downloads are needed. JavaScript/CSS/styles/glyphs/sprites must all be carried in the offline application package. See `wwwroot/lib/protomaps/PROVENANCE.md` for licenses and pinned sources.

On an internet-connected preparation machine, use the official `pmtiles` CLI to bound the region and zoom range before transferring into the controlled network:

```sh
pmtiles extract https://build.protomaps.com/20261009.pmtiles Regional_map_Z7.pmtiles --bbox=-78,37,-76,39 --maxzoom=7 --overfetch=0
pmtiles show Regional_map_Z7.pmtiles --metadata
```

`--bbox` uses west,south,east,north degrees; the coordinates above are a public example, not a customer footprint. Omitting it extracts world coverage; `--maxzoom=7` alone is not a size guarantee. Select the approved WAN footprint and check the resulting file size, metadata and license before upload. Use a real bounded extract stored outside Git for vector acceptance, not synthesized tile data. A narrow fixture is not a world map or coverage proof for other regions.

The browser blocks a selected file exceeding the configured limit before POST (including a 1.5 GiB file against the default 512 MiB cap). Server declared-length, actual-stream and multipart enforcement remain authoritative. For IIS, set `system.webServer/security/requestFiltering/requestLimits` `maxAllowedContentLength` to the intended request bytes including overhead; the IIS setting is a 32-bit byte limit, so requests above roughly 4 GiB require another hosting/transfer path rather than merely raising the Argus 8 GiB hard cap. Align reverse-proxy limits, upload timeout, free space and ASP.NET buffering with the chosen cap.

Primary references: [official MapLibre integration](https://docs.protomaps.com/pmtiles/maplibre), [offline basemap assets/style guidance](https://docs.protomaps.com/basemaps/maplibre), [PMTiles v3 specification](https://github.com/protomaps/PMTiles/blob/main/spec/v3/spec.md).

### Verification on an isolated staging host

Publish the app to an external directory and start a **disposable Development** host on `http://127.0.0.1:5094`, without a SQL connection string. Use separate external keyring/map/temp directories and set `MapData__MaximumUploadBytes=4096` for the over-limit probe. Explicitly provision a unique administrator password through `Authentication__InitialAdminPasswordFile`, referring to an owner-only file outside the repository, and pass the same file to the probe. There is no Development default credential. Never run this mutating probe against an operational installation or a real persistent datastore. It creates disposable View/User fixtures.

```sh
python3 tools/test-pmtiles.py --disposable --admin-password-file /external/probe/initial-admin-password
```

For official-client acceptance, keep the test archive active and capture the disposable session to a protected external file:

```sh
python3 tools/test-pmtiles.py --disposable --admin-password-file /external/probe/initial-admin-password --leave-active --browser-cookie-file /external/probe/browser-cookie.json
node tools/test-pmtiles-client.mjs /external/probe/browser-cookie.json
```

The Python probe generates a genuinely valid bounded v3 archive with one 256×256 checkerboard PNG at z0. It is **test data, not a geographic basemap or the user's archive**. The Node probe exercises the unmodified bundled official client against real authenticated `206` responses and decompresses that PNG; it is not a browser-render test. Both tools require only existing Python/Node runtimes, with no package install or upstream network dependency. Stop the disposable host and remove the protected session file after testing. User archive acceptance still requires actual rendering/coverage/license verification.

For vector acceptance, start a separate disposable host at `http://127.0.0.1:5096` with the normal upload cap and a real bounded Protomaps extract. Use separate map/keyring/temp storage and no SQL connection string:

```sh
python3 tools/test-vector-pmtiles.py --disposable --admin-password-file /external/probe/initial-admin-password --fixture /external/probe/Regional_map_Z7.pmtiles --cookie-file /external/probe/browser-cookie.json
node tools/test-vector-browser.mjs /path/to/chromium /external/probe/browser-cookie.json /external/probe/vector-browser.png
node tools/test-vector-style.mjs
node tools/test-map-upload.mjs
```

The browser runner uses Chromium's local debugging protocol and Node's built-in WebSocket client. It verifies actual rendered features and labels, local glyph/sprite requests, a business-marker popup, authenticated `206` archive responses, and absence of upstream HTTP requests across the page and workers. The runner uses software WebGL for headless verification and a disposable browser profile. It does not establish every workstation's GPU compatibility or the user's archive coverage/performance. Stop the staging host and remove its protected cookie after acceptance; never commit map fixtures, cookies or browser profiles.

## Runtime tile path (ZIP fallback)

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

Coverage is an asset acceptance gate, not a JavaScript setting. Folder presence or aggregate file counts do not establish complete world or regional coverage at any zoom. Audit the actual approved package against each required location and zoom; do not infer higher-zoom coverage from a complete lower-zoom grid. Validate imagery quality and license/attribution before acceptance. Do not synthesize/upscale lower-zoom tiles and describe them as detailed map data. The app shows a coverage warning when a tile is absent.

The current browser requests `.png` URLs. Use PNG raster XYZ packages for the deployed basemap. Importers may accept other raster extensions, but importing JPEG/WebP alone does not make those assets render at the fixed PNG URL. A zoom-folder/count check proves neither geographic completeness nor license suitability.

## Package separation

A normal Argus release package should look like:

```text
Argus-1.0.0-win-x64.zip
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

Argus keeps map data out of GitHub so each organization can choose an appropriate basemap, license, and coverage area. The current import script expects a raster XYZ tile package laid out as `{z}\{x}\{y}.png`. Protomaps Basemap v4 MVT and raster PNG/JPEG/WebP PMTiles v3 can be uploaded directly as described above. Other vector schemas, MBTiles or unsupported PMTiles types/compression require a compatible export pipeline.

Recommended sources to evaluate:

| Source | Browse/select maps | Typical output | Notes |
| --- | --- | --- | --- |
| OpenMapTiles | <https://openmaptiles.org/> | Vector tiles, styles, and self-hosting/export workflows | Good open-source-oriented path for self-hosted maps. Use a style/export pipeline to produce the Argus raster XYZ package for the selected coverage and zoom range. |
| MapTiler | <https://www.maptiler.com/maps/> | Styled map packages, hosting/server products, and export tooling | Good choice for polished light/dark/topographic styles. Confirm offline/server licensing before production use, then export the selected area/zooms into the Argus import layout. |
| Protomaps | <https://protomaps.com/> | PMTiles/vector-oriented offline map packages | Good modern offline map source. Protomaps Basemap v4 vector extracts and supported raster PMTiles can be uploaded directly; other vector schemas require their own export pipeline. |

Do not bulk-download public map tiles from OpenStreetMap, Google, Bing, or similar public tile servers unless their terms explicitly allow the exact offline use. For Argus installs, prefer provider-supported exports, self-hosted generation, or an internally approved tile package.

## Map behavior before tiles are installed

The `/Map` page still loads Leaflet and Argus location markers even when tiles have not been imported. If the tile requests fail, the page shows a warning that the post-install tile import task is still required.

## Storage planning

A full world raster tile set for zoom levels 3 through 8 contains about 87,360 tiles. Depending on image format and style, practical storage can range from roughly 1 GB to 18 GB. Verify actual package size, staging/free-space requirements and retention before deployment rather than assuming another installation's storage profile applies.
