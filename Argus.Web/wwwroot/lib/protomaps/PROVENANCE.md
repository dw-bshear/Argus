# Offline vector asset provenance

These are application rendering assets, not geographic tile archives.

- MapLibre GL JS **5.0.1**, npm `maplibre-gl@5.0.1`: `../maplibre/maplibre-gl.js`, CSS and `LICENSE.txt` (BSD-3-Clause). Main bundle includes its worker; no CDN worker is referenced.
- Leaflet bridge **0.1.0**, npm `@maplibre/maplibre-gl-leaflet@0.1.0`: `../maplibre/leaflet-maplibre-gl.js`, ISC license in `../maplibre/LEAFLET-LICENSE`.
- Style generator **5.7.2**, npm `@protomaps/basemaps@5.7.2`, BSD-3-Clause in `LICENSE.md`. `style.json` was generated using `basemaps.layers('protomaps', basemaps.namedFlavor('light'), {lang:'en'})`: 71 layers, empty source replaced by Argus with the active archive. Fonts and sprite URLs changed to local `/lib/protomaps/` paths. This generator release targets the Protomaps **v4** tile schema; its npm major version is not the tile schema major.
- Fonts and v4 light sprites: `https://github.com/protomaps/basemaps-assets`, commit **028c18f713baecad011301ff7a69acc39bcc2ae7**. All four fontstacks are carried locally: Noto Sans Regular, Medium, Italic and Noto Sans Devanagari Regular v1. Noto fonts use SIL OFL 1.1 (`fonts/OFL.txt`); icons are derived from tangrams/icons under MIT (`sprites/LICENSE.md`). Sprite files include normal and 2x densities.
- PMTiles official client already bundled separately; see `../pmtiles/` for its provenance and license.

## Published glyph and sprite sources

The pinned basemaps-assets commit contains 256 ranges for each of the four
fontstacks (1,024 PBF paths). These are font glyph containers, not geographic
tiles. The local bytes match that published commit: 252 upstream files in
`Noto Sans Devanagari Regular v1` are symlinks to corresponding
`Noto Sans Regular` ranges and are stored here as dereferenced file contents.
The four special Devanagari ranges are `62720-62975`, `62976-63231`,
`63232-63487` and `63488-63743`.

Upstream `scripts/create_fonts.sh` combines multiple Noto script families for
the Regular and Medium stacks. The original font-source revisions are not
pinned by that script; the published glyph asset commit above, rather than a
reproducible build from a single TTF version, is the provenance recorded here.
Upstream `scripts/symlink_and_download_devanagari.sh` obtains the four special
ranges from `wipfli/pgf-glyph-ranges`, `font/NotoSansDevanagari-Regular-v1`.
That project's README places its font glyph ranges under the SIL Open Font
License, and its `font/OFL.txt` matches the aggregate `fonts/OFL.txt` retained
here. Its generator-code license is separate from the font license.

The four sprite files come from `sprites/v4/light{,@2x}.{json,png}` in the
pinned basemaps-assets commit. The full Mapzen MIT notice in
`sprites/LICENSE.md` is retained from `tangrams/icons`. The fonts remain under
SIL OFL 1.1; an Argus code license does not replace their license.

MapLibre's bundled dependencies have separate notices in
`../maplibre/THIRD-PARTY-LICENSES.txt`, in addition to its existing
`../maplibre/LICENSE.txt`. The bridge's `../maplibre/LEAFLET-LICENSE` is an
ISC notice for the bridge, not the BSD-2-Clause license for Leaflet itself;
see `../leaflet/LICENSE` for Leaflet.

## Separately supplied geographic datasets

`LICENSE_DATA.md` retains the complete upstream data-license reference from
the basemaps 5.7.2 package's source commit
`3ea8293a28131c3dc63f1bb20827bdb8a76df06f`. It describes possible upstream
inputs; it is not a grant for an arbitrary uploaded archive and does not mean
those datasets are bundled with these rendering assets. Record the actual
provider, version, license and attribution for each separately supplied map
archive before redistribution or display. In particular, the upstream data
reference also identifies Daylight Landcover derived from ESA WorldCover
under CC-BY 4.0 when displaying that landcover layer; do not assume OSM and
Natural Earth credits alone cover every archive. Preserve applicable ODbL,
CC-BY and provider-specific terms and credits.

Prepare/download assets only on an approved connected preparation machine, then transfer the complete offline package. There are no dynamic upstream style/glyph/sprite downloads. Geographic data has separate terms: the Protomaps basemap contains OpenStreetMap (ODbL) and Natural Earth data; retain applicable attribution, review provider/data licenses, and distribute the map archive separately. Uploaded attribution is treated as literal escaped text, not trusted HTML. Package licenses do not confer unrestricted rights to third-party geographic data.

`SHA256SUMS.json` records the exact rendering asset bytes. The schema check is not a source signature and does not prove complete coverage; validate the actual intended archive in a disconnected browser before production acceptance.
