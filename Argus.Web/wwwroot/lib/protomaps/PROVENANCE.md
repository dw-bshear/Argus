# Offline vector asset provenance

These are application rendering assets, not geographic tile archives.

- MapLibre GL JS **5.0.1**, npm `maplibre-gl@5.0.1`: `../maplibre/maplibre-gl.js`, CSS and `LICENSE.txt` (BSD-3-Clause). Main bundle includes its worker; no CDN worker is referenced.
- Leaflet bridge **0.1.0**, npm `@maplibre/maplibre-gl-leaflet@0.1.0`: `../maplibre/leaflet-maplibre-gl.js`, ISC license in `../maplibre/LEAFLET-LICENSE`.
- Style generator **5.7.2**, npm `@protomaps/basemaps@5.7.2`, BSD-3-Clause in `LICENSE.md`. `style.json` was generated using `basemaps.layers('protomaps', basemaps.namedFlavor('light'), {lang:'en'})`: 71 layers, empty source replaced by Argus with the active archive. Fonts and sprite URLs changed to local `/lib/protomaps/` paths. This generator release targets the Protomaps **v4** tile schema; its npm major version is not the tile schema major.
- Fonts and v4 light sprites: `https://github.com/protomaps/basemaps-assets`, commit **028c18f713baecad011301ff7a69acc39bcc2ae7**. All four fontstacks are carried locally: Noto Sans Regular, Medium, Italic and Noto Sans Devanagari Regular v1. Noto fonts use SIL OFL 1.1 (`fonts/OFL.txt`); icons are derived from tangrams/icons under MIT (`sprites/LICENSE.md`). Sprite files include normal and 2x densities.
- PMTiles official client already bundled separately; see `../pmtiles/` for its provenance and license.

Prepare/download assets only on an approved connected preparation machine, then transfer the complete offline package. There are no dynamic upstream style/glyph/sprite downloads. Geographic data has separate terms: the Protomaps basemap contains OpenStreetMap (ODbL) and Natural Earth data; retain applicable attribution, review provider/data licenses, and distribute the map archive separately. Uploaded attribution is treated as literal escaped text, not trusted HTML. Package licenses do not confer unrestricted rights to third-party geographic data.

`SHA256SUMS.json` records the exact rendering asset bytes. The schema check is not a source signature and does not prove complete coverage; validate the actual intended archive in a disconnected browser before production acceptance.
