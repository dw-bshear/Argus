// Controller regression tests. Leaflet/transport seams record camera policy;
// tools/test-map-framing-browser.mjs exercises the bundled renderers in Chromium.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import { test } from 'node:test';
const script = fs.readFileSync('Argus.Web/wwwroot/js/argus-map.js', 'utf8');
const settle = () => new Promise(resolve => setImmediate(resolve));
const world = { id: 'a'.repeat(64), minZoom: 0, maxZoom: 8, south: -85, north: 85, west: -180, east: 180 };
async function scenario({ type = 'zip', width = 3840, source = world, locations = [], locationsFirst = false } = {}) {
  const element = { clientWidth: width, dataset: {} };
  const events = {}, fits = [], state = {};
  let vectorOptions, rasterOptions, zipOptions, release;
  const gate = new Promise(resolve => { release = resolve; });
  const map = {
    setView(center, zoom) { state.center = center; state.zoom = zoom; return this; },
    setMinZoom(value) { state.min = value; state.zoom = Math.max(state.zoom, value); },
    setMaxZoom(value) { state.max = value; state.zoom = Math.min(state.zoom, value); },
    setMaxBounds() {}, on(name, handler) { events[name] = handler; return this; },
    fitBounds(bounds, options) { fits.push({ bounds, options }); state.zoom = Math.max(state.min, Math.min(options.maxZoom, 1)); },
    addLayer() {}, removeLayer() {}
  };
  const layer = { addTo() {}, on() {}, getMaplibreMap() { return { on() {} }; } };
  vm.runInNewContext(script, {
    document: { getElementById: id => id === 'argus-map' ? element : { hidden: true } },
    location: { origin: 'http://localhost' }, URL,
    L: { map: (_, options) => { state.min = options.minZoom; state.max = options.maxZoom; return map; },
      tileLayer: (_, options) => { zipOptions = options; return layer; },
      maplibreGL: options => { vectorOptions = options; return layer; },
      markerClusterGroup: () => ({ addLayer() {}, getBounds() { return 'markers'; } }),
      marker: () => ({ bindPopup() {} }), divIcon() {} },
    pmtiles: { PMTiles: class { async getHeader() {} async getZxy() {} }, Protocol: class { add() {} },
      leafletRasterLayer: (_, options) => { rasterOptions = options; return layer; } },
    maplibregl: { addProtocol() {} },
    fetch: async url => {
      const isSource = url === '/api/map/source';
      const isFeed = url === '/api/map/locations';
      if ((isSource && locationsFirst) || (isFeed && !locationsFirst)) await gate;
      return { ok: true, json: async () => isSource ? (type === 'zip' ? null : { ...source, tileType: type === 'vector' ? 'MVT' : 'PNG' }) : isFeed ? { locations } : { sources: {} } };
    }
  });
  await settle(); release(); await settle();
  return { state, fits, element, events, vectorOptions, rasterOptions, zipOptions };
}
for (const type of ['zip', 'raster', 'vector']) {
  test(`${type}: wide initial camera cannot span multiple worlds`, async () => {
    const { state, zipOptions, rasterOptions, vectorOptions } = await scenario({ type });
    assert(state.min >= 4, `3840px viewport needs Leaflet zoom >=4, got ${state.min}`);
    assert(state.zoom >= state.min);
    if (type === 'zip') assert.equal(zipOptions.noWrap, true);
    if (type === 'raster') assert.equal(rasterOptions.noWrap, true);
    if (type === 'vector') assert.equal(vectorOptions.renderWorldCopies, false);
  });
  test(`${type}: resizing updates viewport-derived minimum without forbidding useful zoom`, async () => {
    const { state, element, events } = await scenario({ type, width: 900 });
    assert.equal(state.min, type === 'zip' ? 3 : 2);
    element.clientWidth = 7680; events.resize(); assert.equal(state.min, 5);
    element.clientWidth = 900; events.resize(); assert.equal(state.min, type === 'zip' ? 3 : 2);
  });
}
test('vector disables world copies even when a low-zoom archive cannot fill the viewport', async () => {
  const { state, vectorOptions } = await scenario({ type: 'vector', source: { ...world, maxZoom: 0 } });
  assert.equal(state.min, 0); assert.equal(state.max, 0);
  assert.equal(vectorOptions.renderWorldCopies, false);
});
for (const type of ['raster', 'vector']) for (const locationsFirst of [false, true]) {
  test(`${type}: locations own final initial framing regardless of response order (${locationsFirst})`, async () => {
    const { fits } = await scenario({ type, locationsFirst, locations: [{ latitude: 38, longitude: -77 }] });
    assert.equal(fits.at(-1).bounds, 'markers');
    assert.equal(fits.at(-1).options.maxZoom, 8, 'Location framing must not be capped at overview zoom 3');
  });
}
test('regional archive fits its extent rather than capping at world overview zoom', async () => {
  const { fits } = await scenario({ type: 'raster', source: { ...world, south: 37, north: 39, west: -78, east: -76 } });
  assert.equal(fits[0].options.maxZoom, 8);
});
