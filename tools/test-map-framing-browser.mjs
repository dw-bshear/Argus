// Isolated Chromium acceptance: real bundled Leaflet, PMTiles and MapLibre.
// Synthetic archives exercise rendering/camera policy, not geographic/style quality.
// Usage: node tools/test-map-framing-browser.mjs /absolute/path/to/chrome
import assert from 'node:assert/strict';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn, spawnSync } from 'node:child_process';
const chrome = process.argv[2];
assert(chrome, 'Supply Chromium binary');
const root = path.resolve('Argus.Web/wwwroot');
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
function varint(n) { const b = []; while (n > 127) { b.push((n & 127) | 128); n = Math.floor(n / 128); } return Buffer.from([...b, n]); }
const field = (tag, bytes) => Buffer.concat([varint(tag), varint(bytes.length), bytes]);
// A valid MVT polygon covering one tile; no downloaded or fabricated geographic data.
const geometry = Buffer.concat([9, 0, 0, 26, 8192, 0, 0, 8192, 8191, 0, 15].map(varint));
const feature = Buffer.concat([Buffer.from([24, 3]), field(34, geometry)]);
const mvt = field(26, Buffer.concat([field(10, Buffer.from('earth')), field(18, feature), Buffer.from([40, 128, 32, 120, 2])]));
const pngResult = spawnSync('python3', ['-c', 'import runpy,sys; p=runpy.run_path("tools/test-pmtiles.py")["fixture"](); import struct; o=struct.unpack_from("<Q",p,56)[0]; sys.stdout.buffer.write(p[o:])']);
assert.equal(pngResult.status, 0, pngResult.stderr.toString());
const png = pngResult.stdout;
function archive(tile, type, maxZoom) {
  const count = (4 ** (maxZoom + 1) - 1) / 3;
  const directory = Buffer.concat([varint(1), varint(0), varint(count), varint(tile.length), varint(1)]);
  const metadata = Buffer.from('{}');
  const header = Buffer.alloc(127); header.write('PMTiles'); header[7] = 3;
  [127, directory.length, 127 + directory.length, metadata.length, 127 + directory.length + metadata.length, 0, 127 + directory.length + metadata.length, tile.length, count, 1, 1]
    .forEach((n, i) => header.writeBigUInt64LE(BigInt(n), 8 + 8 * i));
  header.set([1, 1, 1, type, 0, maxZoom], 96);
  [-1800000000, -850000000, 1800000000, 850000000].forEach((n, i) => header.writeInt32LE(n, 102 + i * 4));
  return Buffer.concat([header, directory, metadata, tile]);
}
const archives = { raster: archive(png, 2, 8), vector: archive(mvt, 1, 8), low: archive(mvt, 1, 0) };
let mode = 'zip', markers = false, ranges = 0;
const assets = ['/lib/leaflet/leaflet.js', '/lib/leaflet.markercluster/leaflet.markercluster.js', '/lib/maplibre/maplibre-gl.js', '/lib/maplibre/leaflet-maplibre-gl.js', '/lib/pmtiles/pmtiles.js'];
const server = http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  const json = value => { res.setHeader('Content-Type', 'application/json'); res.end(JSON.stringify(value)); };
  if (url.pathname === '/') {
    res.setHeader('Content-Type', 'text/html');
    res.end(`<!doctype html><link rel="stylesheet" href="/lib/leaflet/leaflet.css"><link rel="stylesheet" href="/lib/maplibre/maplibre-gl.css"><style>body{margin:0}#argus-map{width:100vw;height:600px}</style><div id="map-tile-warning" hidden></div><div id="argus-map"></div>${assets.map(src => `<script src="${src}"></script>`).join('')}<script>const original=L.map;L.map=(...args)=>window.testMap=original(...args);</script><script src="/js/argus-map.js"></script>`); return;
  }
  if (url.pathname === '/api/map/source') {
    json(mode === 'zip' ? null : { id: mode, tileType: mode === 'raster' ? 'PNG' : 'MVT', minZoom: 0, maxZoom: mode === 'low' ? 0 : 8, south: -85, north: 85, west: -180, east: 180 }); return;
  }
  if (url.pathname === '/api/map/locations') { json({ locations: markers ? [{ name: 'Framing probe', latitude: 38, longitude: -77 }] : [] }); return; }
  if (url.pathname === '/lib/protomaps/style.json') { json({ version: 8, sources: {}, layers: [{ id: 'earth', type: 'fill', source: 'protomaps', 'source-layer': 'earth', paint: { 'fill-color': '#29896a' } }] }); return; }
  if (url.pathname.startsWith('/map-data/')) {
    const bytes = archives[mode]; const range = /^bytes=(\d+)-(\d+)$/.exec(req.headers.range || '');
    if (range) { const start = +range[1], end = Math.min(+range[2], bytes.length - 1); res.writeHead(206, { 'Content-Type': 'application/vnd.pmtiles', 'Accept-Ranges': 'bytes', 'Content-Range': `bytes ${start}-${end}/${bytes.length}` }); res.end(bytes.subarray(start, end + 1)); ranges++; }
    else res.end(bytes); return;
  }
  if (url.pathname.startsWith('/map-tiles/')) { res.setHeader('Content-Type', 'image/png'); res.end(png); return; }
  if (url.pathname === '/favicon.ico') { res.writeHead(204); res.end(); return; }
  const target = path.resolve(root, '.' + url.pathname);
  if (!target.startsWith(root + path.sep)) { res.writeHead(404); res.end(); return; }
  let descriptor;
  try {
    descriptor = fs.openSync(target, fs.constants.O_RDONLY | (fs.constants.O_NOFOLLOW || 0) | (fs.constants.O_NONBLOCK || 0));
    if (!fs.fstatSync(descriptor).isFile()) { res.writeHead(404); res.end(); return; }
    const content = fs.readFileSync(descriptor);
    const type = { '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.json': 'application/json' }[path.extname(target)] || 'application/octet-stream';
    res.setHeader('Content-Type', type); res.end(content);
  } catch (error) {
    res.writeHead(['ENOENT', 'ENOTDIR', 'ELOOP', 'EACCES'].includes(error.code) ? 404 : 500); res.end();
  } finally {
    if (descriptor !== undefined) fs.closeSync(descriptor);
  }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const base = `http://127.0.0.1:${server.address().port}`;
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'argus-framing-'));
const browser = spawn(chrome, ['--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--enable-unsafe-swiftshader', '--use-angle=swiftshader', '--remote-debugging-address=127.0.0.1', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { stdio: 'ignore', detached: true });
let ws, id = 0; const pending = new Map(); const errors = [];
function command(method, params = {}) {
  return new Promise((resolve, reject) => {
    const n = ++id; const timer = setTimeout(() => { pending.delete(n); reject(new Error(`CDP timeout ${method}`)); }, 15000);
    pending.set(n, { resolve, reject, timer }); ws.send(JSON.stringify({ id: n, method, params }));
  });
}
async function evaluate(expression) {
  const result = await command('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
  return result.result.value;
}
try {
  const portFile = path.join(profile, 'DevToolsActivePort');
  for (let i = 0; i < 100 && !fs.existsSync(portFile); i++) { assert.equal(browser.exitCode, null); await delay(100); }
  const port = fs.readFileSync(portFile, 'utf8').split('\n')[0];
  const tabs = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  ws = new WebSocket(tabs.find(t => t.type === 'page').webSocketDebuggerUrl);
  await new Promise((resolve, reject) => { ws.onopen = resolve; ws.onerror = reject; });
  ws.onmessage = event => {
    const message = JSON.parse(event.data), item = pending.get(message.id);
    if (item) { clearTimeout(item.timer); pending.delete(message.id); message.error ? item.reject(new Error(message.error.message)) : item.resolve(message.result); }
    if (message.method === 'Runtime.exceptionThrown') errors.push(message.params.exceptionDetails.text);
  };
  await command('Page.enable'); await command('Runtime.enable');
  const reports = [];
  for (const next of ['zip', 'raster', 'vector', 'low']) {
    mode = next;
    await command('Emulation.setDeviceMetricsOverride', { width: 3840, height: 700, deviceScaleFactor: 1, mobile: false });
    await command('Page.navigate', { url: base + '/?case=' + mode });
    let state;
    for (let i = 0; i < 100; i++) {
      state = await evaluate(`(() => {const e=document.getElementById('argus-map'), m=window.testMap, g=e?.argusVectorMap;return {source:e?.dataset.activeSource, zoom:m?.getZoom(), min:m?.getMinZoom(), width:e?.clientWidth, rendered:g ? g.loaded() && g.queryRenderedFeatures().length>0 : !!document.querySelector('img.leaflet-tile-loaded'), copies:g?.getRenderWorldCopies()};})()`);
      if (state.rendered && state.source === (mode === 'zip' ? 'zip' : mode === 'raster' ? 'pmtiles' : 'vector-pmtiles')) break;
      await delay(100);
    }
    assert(state.rendered, `${mode} failed to render ${JSON.stringify(state)}`);
    assert.equal(state.min, mode === 'low' ? 0 : mode === 'zip' ? 4 : 4);
    if (mode === 'vector' || mode === 'low') assert.equal(state.copies, false);
    if (mode !== 'low') {
      assert(state.zoom >= 4);
      await command('Emulation.setDeviceMetricsOverride', { width: 900, height: 700, deviceScaleFactor: 1, mobile: false });
      await delay(250);
      const resized = await evaluate('({min:testMap.getMinZoom(),width:testMap.getSize().x})');
      assert.equal(resized.min, mode === 'zip' ? 3 : 2); assert.equal(resized.width, 900);
      await evaluate('testMap.setZoom(testMap.getMinZoom(),{animate:false}); true');
    }
    const tileCoordinates = await evaluate(`(() => { const a=[]; testMap.eachLayer(l=>{if(l._tiles) for(const t of Object.values(l._tiles)){const c=t.coords;a.push([c.x,c.y,c.z]);}});return a;})()`);
    assert(tileCoordinates.every(([x, y, z]) => x >= 0 && x < 2 ** z && y >= 0 && y < 2 ** z), 'Wrapped raster tile coordinates');
    reports.push({ mode, ...state, rasterTileCount: tileCoordinates.length });
  }
  // Real marker framing must use the site's useful local zoom, not overview 3.
  mode = 'vector'; markers = true;
  await command('Page.navigate', { url: base + '/?markers=1' });
  let zoom;
  for (let i = 0; i < 100; i++) { zoom = await evaluate('window.testMap?.getZoom()'); if (zoom === 8) break; await delay(100); }
  assert.equal(zoom, 8); assert.deepEqual(errors, []);
  assert(ranges > 0, 'Official archive range transport was not exercised');
  console.log(JSON.stringify({ result: 'PASS', cases: reports, markerZoom: zoom, archiveRangeResponses: ranges, limitation: 'Synthetic tile fixtures; software WebGL; no authenticated app or geographic dataset acceptance' }, null, 2));
} finally {
  ws?.close();
  try { process.kill(-browser.pid, 'SIGTERM'); } catch (e) { if (e.code !== 'ESRCH') throw e; }
  await delay(300);
  try { process.kill(-browser.pid, 'SIGKILL'); } catch (e) { if (e.code !== 'ESRCH') throw e; }
  await new Promise(resolve => server.close(resolve));
  fs.rmSync(profile, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
}
