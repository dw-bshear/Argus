# Map framing regression checks

The initial camera uses the configured overview for ZIP tiles and fits the archive extent for PMTiles. Once location data and basemap discovery complete, location bounds take priority regardless of HTTP response order. Location fitting can zoom to the configured maximum (8 by default), limited by the active archive maximum; it is not capped at overview zoom 3. Business markers are installed without waiting for the basemap.

All sources use a viewport-dependent minimum: `ceil(log2(containerWidth / 256))`, bounded by their supported zoom range. This keeps a normal viewport from spanning more than one Leaflet world without imposing a fixed high minimum on smaller displays. The minimum is recalculated on resize, and ZIP fallback restores the ZIP range with the same viewport rule. ZIP and raster PMTiles retain `noWrap: true`; vector PMTiles explicitly set MapLibre `renderWorldCopies: false` (Leaflet's `worldCopyJump: false` does not disable GL world copies).

If an archive's maximum zoom cannot fill the viewport, its maximum remains authoritative: blank space is preferable to fabricated/repeated geography. A zoom-0 archive remains usable at zoom 0.

Run from the repository root:

```sh
node --test tools/test-map-framing.mjs tools/test-vector-fallback.mjs
node tools/test-vector-style.mjs
node --check Argus.Web/wwwroot/js/argus-map.js
node tools/test-map-framing-browser.mjs /absolute/path/to/chrome
```

The browser check launches its own ephemeral loopback HTTP server and disposable Chromium profile under `TMPDIR` (set this to a scratch directory). It loads the actual bundled Leaflet, raster PMTiles adapter, PMTiles Protocol, MapLibre and Leaflet/GL bridge. It checks rendered ZIP/raster/vector tiles, 3840px framing, resizing to 900px, non-wrapped raster coordinates, disabled GL world copies, a zoom-0 vector archive, and zoom-8 marker framing. Archives contain explicitly synthetic PNG/MVT fixtures served through real HTTP 206 requests; this is not an authenticated application acceptance test or geographic/style-quality validation. Software WebGL does not establish workstation GPU compatibility. No credentials or persistent application data are used.
