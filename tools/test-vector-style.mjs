// Exercise real map controller against local style assets with a minimal Leaflet seam.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
const origin = 'http://127.0.0.1:5096';
const element = { dataset: {} };
let options;
const map = { on() {}, setView() { return this; }, setMinZoom() {}, setMaxZoom() {}, setMaxBounds() {}, fitBounds() {}, addLayer() {} };
const layer = { on() {}, addTo() {}, getMaplibreMap() { return { on() {} }; } };
const style = { sprite: '/lib/protomaps/sprites/light', glyphs: '/lib/protomaps/fonts/{fontstack}/{range}.pbf', sources: {} };
class Archive { async getHeader() {} async getZxy() {} }
const context = {
  document: { getElementById: id => id === 'argus-map' ? element : { hidden: true } },
  L: { map: () => map, tileLayer: () => ({ on() {} }), markerClusterGroup: () => ({}), maplibreGL: value => { options = value; return layer; } },
  pmtiles: { PMTiles: Archive, Protocol: class { add() {} } },
  maplibregl: { addProtocol() {} }, location: { origin }, URL,
  fetch: async url => ({ ok: true, json: async () => url === '/api/map/source' ? { id: 'a'.repeat(64), tileType: 'MVT', minZoom: 0, maxZoom: 7, south: 37, north: 39, west: -78, east: -76, attribution: 'test' } : url.includes('style') ? style : { locations: [] } })
};
vm.runInNewContext(fs.readFileSync('Argus.Web/wwwroot/js/argus-map.js', 'utf8'), context);
await new Promise(resolve => setImmediate(resolve));
assert(options, 'Vector layer initialized');
assert.equal(options.style.sprite, origin + '/lib/protomaps/sprites/light', 'Inline MapLibre styles need an absolute local sprite URL');
assert.equal(options.style.glyphs, origin + '/lib/protomaps/fonts/{fontstack}/{range}.pbf');
assert.throws(() => options.transformRequest('https://external.invalid/image.png'), /Non-local/);
console.log('PASS inline vector style resolves sprite/glyph URLs locally and refuses external resources');
