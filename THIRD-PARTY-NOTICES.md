# Third-party notices and asset provenance

## Scope and first-party licensing

This index identifies third-party material shipped under
`Argus.Web/wwwroot/lib/`. The full license texts linked below, including their
copyright notices, conditions and disclaimers, remain controlling. This file
is an index and attribution record, not a replacement license or permission
to relicense third-party components.

**Argus-authored code:** the repository owner has selected
[Apache-2.0](LICENSE). This project license does not replace or relicense the
third-party material identified below; retain its applicable original terms.

**Argus branding:** the repository owner states that the supplied peacock
artwork was created using generative AI tools and has approved public
redistribution of it and its derived favicons/application icons. The assets
are included as provided. This records owner approval, not a determination
of copyrightability, registration, third-party rights or AI-provider terms,
and does not grant trademark rights. The vendor notices below do not license
the Argus branding.

## Direct vendored components

All local paths in this table are relative to `Argus.Web/wwwroot/lib/`.
License labels are navigational summaries; retain the complete referenced
legal files, not just this table.

| Component | Shipped version | Shipped material | Full local notices |
|---|---|---|---|
| Bootstrap | 5.3.3 | CSS/JS, full/minified/RTL variants and source maps | [MIT](Argus.Web/wwwroot/lib/bootstrap/LICENSE); bundled Popper separately below |
| Popper (`@popperjs/core`) | 2.11.8 | Code embedded in Bootstrap bundle variants and maps | [MIT — Federico Zivolo](Argus.Web/wwwroot/lib/bootstrap/POPPER-LICENSE.md) |
| jQuery | 3.7.1 | Full/slim JS, minified variants and source maps | [MIT — OpenJS Foundation and other contributors](Argus.Web/wwwroot/lib/jquery/LICENSE.txt) |
| jQuery Validation | 1.21.0 | Validation and additional-methods JS, readable/minified | [MIT — Jörn Zaefferer](Argus.Web/wwwroot/lib/jquery-validation/LICENSE.md) |
| jQuery Validation Unobtrusive | 4.0.0 | Readable/minified JS | [Published package MIT notice — .NET Foundation and Contributors](Argus.Web/wwwroot/lib/jquery-validation-unobtrusive/LICENSE.txt); upstream banner inconsistency explained below |
| Leaflet | 1.9.4 | JS/CSS and marker PNGs | [BSD-2-Clause — Volodymyr Agafonkin / CloudMade](Argus.Web/wwwroot/lib/leaflet/LICENSE) |
| Leaflet.markercluster | 1.5.3 | JS and both marker-cluster stylesheets | [MIT — David Leaver](Argus.Web/wwwroot/lib/leaflet.markercluster/MIT-LICENCE.txt) |
| MapLibre GL JS | 5.0.1 | Browser bundle, included worker and CSS | [BSD-3-Clause and included upstream notices](Argus.Web/wwwroot/lib/maplibre/LICENSE.txt); [supplemental bundled-dependency notices](Argus.Web/wwwroot/lib/maplibre/THIRD-PARTY-LICENSES.txt) |
| MapLibre–Leaflet bridge (`@maplibre/maplibre-gl-leaflet`) | 0.1.0 | `leaflet-maplibre-gl.js` | [ISC — MapLibre contributors / Mapbox](Argus.Web/wwwroot/lib/maplibre/LEAFLET-LICENSE) |
| PMTiles | 4.5.0 | Official browser bundle, including its Leaflet raster adapter | [BSD-3-Clause — Protomaps LLC](Argus.Web/wwwroot/lib/pmtiles/LICENSE); [package provenance](Argus.Web/wwwroot/lib/pmtiles/README.txt) |
| fflate | 0.8.2 | Decompression code embedded in PMTiles | [MIT — Arjun Barrett, 2023](Argus.Web/wwwroot/lib/pmtiles/THIRD-PARTY-LICENSES.txt) |
| Protomaps basemap style generator (`@protomaps/basemaps`) | 5.7.2 | Generated local `style.json`, not the generator package itself | [Complete upstream code, CC0 visual-design and schema notices](Argus.Web/wwwroot/lib/protomaps/LICENSE.md); [local modifications/provenance](Argus.Web/wwwroot/lib/protomaps/PROVENANCE.md) |
| Noto font glyph assets | basemaps-assets commit `028c18f713baecad011301ff7a69acc39bcc2ae7` | Four PBF fontstacks described below | [SIL OFL 1.1 — The Noto Project Authors](Argus.Web/wwwroot/lib/protomaps/fonts/OFL.txt) |
| Protomaps v4 light sprites / Mapzen icons | Same basemaps-assets commit | Normal/2x JSON and PNG sprites | [MIT — Mapzen, 2017](Argus.Web/wwwroot/lib/protomaps/sprites/LICENSE.md); retain the additional upstream credits in the style notices |

The bridge's `maplibre/LEAFLET-LICENSE` is **not** the license for Leaflet
itself. Preserve both it and `leaflet/LICENSE`.

### MapLibre bundled dependencies

The supplemental notice file retains the full published legal texts for:

| Package | Version | License text retained |
|---|---|---|
| `@mapbox/geojson-rewind` | 0.5.2 | ISC |
| `@mapbox/point-geometry` | 0.1.0 | ISC |
| `@mapbox/tiny-sdf` | 2.0.6 | BSD-2-Clause |
| `@mapbox/unitbezier` | 0.0.1 | BSD-2-Clause, Apple Inc. |
| `@mapbox/vector-tile` | 1.3.1 | BSD-3-Clause |
| `@mapbox/whoots-js` | 3.1.0 | ISC |
| `@maplibre/maplibre-gl-style-spec` | 23.0.0 | Actual LICENSE.txt: BSD-3-Clause plus embedded notices; npm metadata says ISC |
| `earcut` | 3.0.1 | ISC |
| `geojson-vt` | 4.0.2 | ISC |
| `gl-matrix` | 3.4.3 | MIT |
| `ieee754` | 1.2.1 | BSD-3-Clause |
| `kdbush` | 4.0.2 | ISC |
| `murmurhash-js` | 1.0.0 | MIT text from package README.md |
| `pbf` | 3.3.0 | BSD-3-Clause |
| `potpack` | 2.0.0 | ISC |
| `quickselect` | 3.0.0 | ISC |
| `supercluster` | 8.0.1 | ISC |
| `tinyqueue` | 3.0.0 | ISC |
| `tslib` | 2.8.1 | 0BSD; voluntarily retained, without a notice-retention condition |
| `vt-pbf` | 3.1.3 | MIT and included Mapbox notice |

The official MapLibre 5.0.1 source map identifies embedded modules;
composition with the style-spec source map identifies nested quickselect
code. Versions are recorded in the upstream MapLibre source commit
`f1d58f29d9c27aa2c7268375736cb5f983388262`, `package-lock.json`.
The supplemental file gives the exact published primary package URL for
each notice. The existing MapLibre LICENSE.txt additionally preserves
Mapbox GL JS, glfx.js / Evan Wallace and d3-color / Mike Bostock notices.
Package metadata is not a substitute for those complete legal texts.

### Unobtrusive validation: upstream notice inconsistency

The official `jquery-validation-unobtrusive@4.0.0` package distributes JS
headers referring to Apache License 2.0 while its LICENSE.txt contains the
MIT notice. The vendored readable/minified files and MIT notice retain that
published upstream combination. This index documents the discrepancy; it
does not rewrite the JS banner, choose a new license, add an invented Apache
NOTICE, or represent that upstream has resolved the inconsistency. Seek
upstream clarification if distribution policy requires that ambiguity to be
resolved.

## Glyph, sprite and style provenance

- Published assets come from `protomaps/basemaps-assets` commit
  `028c18f713baecad011301ff7a69acc39bcc2ae7`. Retain
  [PROVENANCE.md](Argus.Web/wwwroot/lib/protomaps/PROVENANCE.md) and the existing
  [asset checksums](Argus.Web/wwwroot/lib/protomaps/SHA256SUMS.json).
- **Noto Sans Regular**, **Noto Sans Medium**, **Noto Sans Italic**, and
  **Noto Sans Devanagari Regular v1** each have 256 glyph ranges: 1,024 PBF
  paths. PBFs here contain font glyphs, not geographic tiles. All glyph
  contents match the pinned published assets, resolving upstream symlinks.
- For the Devanagari stack, 252 ranges are dereferenced copies of upstream
  symlinks to Noto Sans Regular. The four special ranges `62720-62975`,
  `62976-63231`, `63232-63487`, `63488-63743` come upstream from
  `wipfli/pgf-glyph-ranges`, `font/NotoSansDevanagari-Regular-v1`.
  That project's README and `font/OFL.txt` license the glyphs under SIL OFL;
  its font notice matches the aggregate OFL retained here. Generator-code
  licensing is separate.
- Upstream `scripts/create_fonts.sh` combines multiple Noto script families.
  Its original font-source revisions are not fully pinned; this record pins
  published glyph bytes, not a reproducible original-font build or a single
  Latin TTF version. Retain the full OFL and do not relicense the font glyphs
  under the Argus project's Apache-2.0 license.
- Sprite files match `sprites/v4/light{,@2x}.{json,png}` at the same asset
  commit. The retained MIT notice comes from `tangrams/icons`; the visual
  design and schema credits are also retained in `protomaps/LICENSE.md`.
- `style.json` was generated with `@protomaps/basemaps@5.7.2`, with source and
  glyph/sprite URLs adapted for Argus' local archives/assets as documented in
  PROVENANCE.md. Its source commit is
  `3ea8293a28131c3dc63f1bb20827bdb8a76df06f`.

## Geographic datasets are supplied separately

Rendering-library licenses do not grant rights to map data. The tracked
rendering assets do not include a geographic PMTiles/MBTiles archive. Before
redistributing or displaying a separately supplied archive, identify its
actual provider/version, data licenses, attribution and any share-alike or
other conditions. Do not infer its rights solely from the archive format or
JavaScript client license.

[protomaps/LICENSE_DATA.md](Argus.Web/wwwroot/lib/protomaps/LICENSE_DATA.md)
retains the full upstream data-license reference behind the generated style,
with an explicit Argus distribution boundary. It covers potential inputs
including OpenStreetMap and osmdata.openstreetmap.de (ODbL), Natural Earth
(public domain), and Daylight Landcover derived from ESA WorldCover
(CC-BY 4.0 when displaying that landcover layer). Apply the licenses and
credits actually applicable to the supplied archive, including provider
terms; an OSM/Natural Earth credit alone may not be sufficient.

## Primary upstream references

Use these release sources in addition to the complete local notices; no
network access to them is required at application runtime.

- Bootstrap 5.3.3: `https://github.com/twbs/bootstrap/tree/v5.3.3`
- Popper 2.11.8: `https://github.com/popperjs/popper-core/tree/v2.11.8`
- jQuery 3.7.1: `https://github.com/jquery/jquery/tree/3.7.1`
- jQuery Validation 1.21.0: `https://github.com/jquery-validation/jquery-validation/tree/1.21.0`
- Unobtrusive 4.0.0: `https://registry.npmjs.org/jquery-validation-unobtrusive/-/jquery-validation-unobtrusive-4.0.0.tgz` and `https://github.com/aspnet/jquery-validation-unobtrusive/tree/v4.0.0`
- Leaflet 1.9.4: `https://github.com/Leaflet/Leaflet/tree/v1.9.4`
- Leaflet.markercluster 1.5.3: `https://github.com/Leaflet/Leaflet.markercluster/tree/v1.5.3`
- MapLibre 5.0.1: `https://github.com/maplibre/maplibre-gl-js/tree/v5.0.1`
- MapLibre–Leaflet bridge 0.1.0: `https://github.com/maplibre/maplibre-gl-leaflet/tree/v0.1.0`
- PMTiles 4.5.0: `https://registry.npmjs.org/pmtiles/-/pmtiles-4.5.0.tgz`; source commit `https://github.com/protomaps/PMTiles/tree/3b10e67edb65c6b04549f74c0279cef8328d859c`
- fflate 0.8.2: `https://github.com/101arrowz/fflate/tree/v0.8.2`; PMTiles' published bundle source map contains matching 0.8.2 source, not a later release's 2026 notice.
- Basemap generator 5.7.2: `https://github.com/protomaps/basemaps/tree/3ea8293a28131c3dc63f1bb20827bdb8a76df06f`
- Glyph/sprite assets: `https://github.com/protomaps/basemaps-assets/tree/028c18f713baecad011301ff7a69acc39bcc2ae7`
- Devanagari intermediate source: `https://github.com/wipfli/pgf-glyph-ranges` (distributed bytes pinned through basemaps-assets).
- Sprite notice: `https://github.com/tangrams/icons/blob/master/LICENSE.md`

## Distribution checks

Include this index and all applicable full local notice files in source and
binary distributions. Verify the actual packaged output; adding a root
notice file does not by itself make a packaging script include it. This
index addresses vendored browser/rendering assets, not a complete inventory
of every NuGet, runtime or native dependency in a future release. The
project-code license and the owner-approved artwork provenance are recorded
separately above; they do not supersede third-party obligations.
