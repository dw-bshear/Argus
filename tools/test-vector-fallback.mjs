// Real bundled PMTiles archive + official Protocol; only IO/renderer/Leaflet are seams.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import { test } from 'node:test';
const controller = fs.readFileSync('Argus.Web/wwwroot/js/argus-map.js', 'utf8');
const official = fs.readFileSync('Argus.Web/wwwroot/lib/pmtiles/pmtiles.js', 'utf8');
const origin = 'http://127.0.0.1:5096';
const source = { id: 'a'.repeat(64), tileType: 'MVT', minZoom: 0, maxZoom: 7, south: 37, north: 39, west: -78, east: -76 };
const settle = () => new Promise(resolve => setImmediate(resolve));
async function scenario(mode) {
  const element = { dataset: {} }; const warning = { hidden: true };
  const events = {}; const added = []; const removed = []; const markerLayers = [];
  let options, protocolTile, wrappedArchive, reads = 0, zipAdds = 0;
  const vectorLayer = { addTo() { added.push(this); }, getMaplibreMap() { return { on(name, callback) { events[name] = callback; } }; } };
  const zipLayer = { on() {}, addTo() { zipAdds++; added.push(this); } };
  const cluster = { addLayer(marker) { markerLayers.push(marker); }, getBounds() { return []; } };
  const map = { on() {}, setView() { return this; }, setMinZoom() {}, setMaxZoom() {}, setMaxBounds() {}, fitBounds() {}, addLayer(layer) { added.push(layer); }, removeLayer(layer) { removed.push(layer); } };
  const context = vm.createContext({ URL, Headers, AbortController, Uint8Array, console,
    document: { getElementById: id => id === 'argus-map' ? element : warning },
    location: { origin },
    L: { map: () => map, tileLayer: () => zipLayer, markerClusterGroup: () => cluster,
      marker: () => ({ bindPopup() {} }), divIcon() {}, maplibreGL: value => { options = value; return vectorLayer; } },
    maplibregl: { addProtocol(name, tile) { assert.equal(name, 'pmtiles'); protocolTile = tile; } },
    fetch: async url => {
      if (url === '/api/map/source') return { ok: true, json: async () => source };
      if (url === '/lib/protomaps/style.json') return { ok: true, json: async () => ({ sources: {} }) };
      if (url === '/api/map/locations') return { ok: true, json: async () => ({ locations: [{ name: 'Preserved marker', latitude: 38, longitude: -77 }] }) };
      throw new Error(`Unexpected archive IO: ${url}`);
    }
  });
  vm.runInContext(official, context);
  // Inject transport outcomes into the real archive. Do not replace Protocol.
  context.pmtiles.PMTiles.prototype.getHeader = async function () {
    wrappedArchive ??= this;
    return { tileType: 1, minZoom: 0, maxZoom: 7, minLon: -78, maxLon: -76, minLat: 37, maxLat: 39 };
  };
  context.pmtiles.PMTiles.prototype.getZxy = async function () {
    reads++;
    if (mode === 'missing') return undefined;
    if (mode === 'abort') { const error = new Error('Canceled tile'); error.name = 'AbortError'; throw error; }
    throw new Error('Injected asynchronous zxy transport failure');
  };
  vm.runInContext(controller, context);
  await settle();
  assert.equal(element.dataset.activeSource, 'vector-pmtiles');
  assert.equal(markerLayers.length, 1);
  assert(added.includes(cluster), 'Business marker cluster must be installed independently');
  const tileUrl = `${options.style.sources.protomaps.url}/0/0/0`;
  if (mode === 'renderer-first') {
    events.error({ error: new Error('Injected renderer failure') });
    assert.equal(element.dataset.activeSource, 'zip', 'Renderer failure must immediately select ZIP');
  }
  if (mode === 'abort') {
    await assert.rejects(protocolTile({ url: tileUrl, type: 'arrayBuffer' }, new AbortController()), { name: 'AbortError' });
  } else {
    const result = await protocolTile({ url: tileUrl, type: 'arrayBuffer' }, new AbortController());
    assert.equal(result.data.length, 0);
  }
  assert.equal(reads, 1, 'Official Protocol must use the injected archive transport');
  if (mode === 'missing' || mode === 'abort') {
    assert.equal(zipAdds, 0); assert.equal(removed.length, 0);
    assert.equal(element.dataset.activeSource, 'vector-pmtiles');
    assert.equal(warning.hidden, mode === 'abort', 'Absent coverage warns; canceled requests do not');
  } else {
    assert.equal(element.dataset.activeSource, 'zip', 'Asynchronous archive/renderer failure must select ZIP');
    events.error({ error: new Error('Repeated renderer failure after archive failure') });
    await protocolTile({ url: tileUrl, type: 'arrayBuffer' }, new AbortController());
    events.idle();
    assert.equal(zipAdds, 1, 'ZIP selected exactly once across repeated archive + renderer errors');
    assert.deepEqual(removed, [vectorLayer], 'Vector layer removed once, never the marker cluster');
    assert.equal(element.dataset.activeSource, 'zip');
    assert.notEqual(element.dataset.vectorReady, 'true', 'Retired renderer cannot report readiness');
    assert.equal(warning.hidden, false); assert(added.includes(cluster));
  }
  assert.equal(wrappedArchive.source.getKey(), `${origin}/map-data/${source.id}.pmtiles`, 'Archive registration and style must have the same canonical absolute URL');
}
for (const mode of ['archive-first', 'renderer-first', 'missing', 'abort']) {
  test(`official PMTiles Protocol fallback: ${mode}`, () => scenario(mode));
}
