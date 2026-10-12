// Real official PMTiles client against the isolated Argus HTTP range endpoint.
// This is a client/archive acceptance test, not a claimed browser-render test.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { inflateSync } from 'node:zlib';
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const cookieFile = process.argv[2];
assert(cookieFile, 'Provide the protected disposable browser-cookie.json path');
const cookie = JSON.parse(fs.readFileSync(cookieFile, 'utf8'));
const base = 'http://127.0.0.1:5094';
const requests = [];
const request = async (url, options = {}) => {
  assert.equal(new URL(url).origin, base, 'No upstream asset/network requests');
  const headers = new Headers(options.headers);
  headers.set('Cookie', `${cookie.name}=${cookie.value}`);
  const response = await fetch(url, { ...options, headers });
  requests.push({ path: new URL(url).pathname, range: headers.get('Range'), status: response.status });
  return response;
};
const context = { fetch: request, console, AbortController, TextDecoder, TextEncoder, DecompressionStream, Response, Headers };
vm.createContext(context);
vm.runInContext(fs.readFileSync(path.join(root, 'Argus.Web/wwwroot/lib/pmtiles/pmtiles.js'), 'utf8'), context);
const response = await request(base + '/api/map/source');
assert.equal(response.status, 200);
const source = await response.json();
assert(source, 'Requires the active checkerboard fixture from test-pmtiles.py --leave-active');
const archive = new context.pmtiles.PMTiles(`${base}/map-data/${source.id}.pmtiles`);
const header = await archive.getHeader();
assert.equal(header.tileType, 2); assert.equal(header.minZoom, 0); assert.equal(header.maxZoom, 0);
const metadata = await archive.getMetadata();
assert.equal(metadata.name, 'Argus test fixture only');
const tile = await archive.getZxy(0, 0, 0);
const png = Buffer.from(tile.data);
assert(png.subarray(0, 8).equals(Buffer.from([137,80,78,71,13,10,26,10])));
assert.equal(png.readUInt32BE(16), 256); assert.equal(png.readUInt32BE(20), 256);
let imageData = [];
for (let p = 8; p < png.length;) {
  const length = png.readUInt32BE(p);
  if (png.toString('ascii', p + 4, p + 8) === 'IDAT') imageData.push(png.subarray(p + 8, p + 8 + length));
  p += 12 + length;
}
assert.equal(inflateSync(Buffer.concat(imageData)).length, 256 * (1 + 256 * 3));
assert.equal(await archive.getZxy(1,0,0), undefined);
const ranges = requests.filter(r => r.path.startsWith('/map-data/'));
assert(ranges.length >= 2);
assert(ranges.every(r => r.status === 206 && /^bytes=\d+-\d+$/.test(r.range)));
console.log(`PASS bundled official PMTiles 4.5.0 reads header, metadata and genuine 256x256 PNG through ${ranges.length} real authenticated 206 range responses; missing zoom returns no tile; no upstream requests`);
