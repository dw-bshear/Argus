// Execute the actual map-framing fixture handler without starting Chromium.
// All files and replacement races belong to an isolated temporary directory.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import vm from 'node:vm';

const source = fs.readFileSync(new URL('./test-map-framing-browser.mjs', import.meta.url), 'utf8');
const start = source.indexOf('const server = http.createServer(');
const end = source.indexOf('\nawait new Promise(resolve => server.listen', start);
assert(start >= 0 && end > start, 'Actual fixture handler boundaries must be present');
const handlerSource = source.slice(start, end) + '\nserver;';

async function fixture(run, overrides = {}) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'argus-fixture-files-'));
  const root = path.join(folder, 'wwwroot');
  fs.mkdirSync(root);
  const file = path.join(root, 'fixture.js');
  fs.writeFileSync(file, 'original fixture');
  const server = vm.runInNewContext(handlerSource, {
    http, fs: { ...fs, ...overrides }, path, root, URL,
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  try {
    await run({ folder, root, file, base: `http://127.0.0.1:${server.address().port}` });
  } finally {
    await new Promise(resolve => server.close(resolve));
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

function request(url) {
  return new Promise((resolve, reject) => {
    const req = http.get(url, response => {
      const body = [];
      response.on('data', chunk => body.push(chunk));
      response.on('end', () => resolve({ status: response.statusCode, type: response.headers['content-type'], body: Buffer.concat(body).toString() }));
      response.on('error', reject);
    });
    req.setTimeout(3000, () => req.destroy(new Error('Fixture request timed out')));
    req.on('error', reject);
  });
}

test('fixture serves an existing regular file with its content type', async () => {
  await fixture(async ({ base }) => {
    const response = await request(base + '/fixture.js');
    assert.equal(response.status, 200);
    assert.equal(response.type, 'text/javascript');
    assert.equal(response.body, 'original fixture');
  });
});

test('fixture returns 404 for missing paths and directories', async () => {
  await fixture(async ({ root, base }) => {
    fs.mkdirSync(path.join(root, 'directory'));
    assert.equal((await request(base + '/missing.js')).status, 404);
    assert.equal((await request(base + '/directory')).status, 404);
  });
});

test('fixture reads the validated descriptor even if its pathname is replaced', async () => {
  let target;
  let replaced = false;
  function replace() {
    if (replaced) return;
    replaced = true;
    fs.renameSync(target, target + '.original');
    fs.writeFileSync(target, 'replacement fixture');
  }
  await fixture(async ({ file, base }) => {
    target = file;
    const response = await request(base + '/fixture.js');
    assert(replaced, 'Race stimulus did not execute');
    assert.equal(response.status, 200);
    assert.equal(response.body, 'original fixture', 'Read reopened the checked pathname');
  }, {
    statSync(file, ...args) { const result = fs.statSync(file, ...args); if (file === target) replace(); return result; },
    fstatSync(descriptor, ...args) { const result = fs.fstatSync(descriptor, ...args); replace(); return result; },
  });
});

test('fixture closes descriptors after a read failure and returns no file details', async () => {
  const opened = [];
  const closed = [];
  await fixture(async ({ base }) => {
    const response = await request(base + '/fixture.js');
    assert.equal(response.status, 500);
    assert.equal(response.body, '');
    assert.equal(opened.length, 1, 'Expected one file open');
    assert.deepEqual(closed, opened, 'Opened descriptor was not closed');
  }, {
    openSync(...args) { const descriptor = fs.openSync(...args); opened.push(descriptor); return descriptor; },
    readFileSync() { throw Object.assign(new Error('Synthetic read failure'), { code: 'EIO' }); },
    closeSync(descriptor) { closed.push(descriptor); return fs.closeSync(descriptor); },
  });
});

test('fixture refuses leaf symlinks when O_NOFOLLOW is available', { skip: !fs.constants.O_NOFOLLOW }, async () => {
  await fixture(async ({ folder, root, base }) => {
    const outside = path.join(folder, 'outside.txt');
    fs.writeFileSync(outside, 'outside fixture');
    fs.symlinkSync(outside, path.join(root, 'linked.js'));
    const response = await request(base + '/linked.js');
    assert.equal(response.status, 404);
    assert.equal(response.body, '');
  });
});
