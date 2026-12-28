import test from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';

const fixtureSource = `
const fs = require('node:fs');
const input = fs.createReadStream(null, { fd: 3 });
const output = fs.createWriteStream(null, { fd: 4 });
const send = message => output.write(JSON.stringify(message) + '\\0');
let buffer = '';
input.on('data', chunk => {
  buffer += chunk.toString();
  let end;
  while ((end = buffer.indexOf('\\0')) !== -1) {
    const message = JSON.parse(buffer.slice(0, end));
    buffer = buffer.slice(end + 1);
    handle(message);
  }
});
`;

async function fixture(t, body, options) {
  const { createChromiumPipe } = await import('./chromium-pipe.mjs');
  const child = spawn(process.execPath, ['-e', fixtureSource + body], {
    stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'],
  });
  const observed = [[child, 'exit'], [child, 'error'], ...[3, 4].flatMap(fd =>
    ['error', 'close', 'end', 'data'].map(event => [child.stdio[fd], event]))];
  const baseline = observed.map(([emitter, event]) => emitter.listenerCount(event));
  const client = createChromiumPipe(child, options);
  t.after(async () => {
    client.close();
    if (child.exitCode === null && child.signalCode === null) child.kill('SIGKILL');
    if (child.exitCode === null && child.signalCode === null) {
      await new Promise((resolve, reject) => {
        const timer = setTimeout(() => reject(new Error('Fixture cleanup deadline')), 2000);
        child.once('exit', () => { clearTimeout(timer); resolve(); });
      });
    }
  });
  return { child, client, observed, baseline };
}

test('correlates out-of-order responses and preserves flattened sessions', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `
    const requests = [];
    function handle(m) {
      requests.push(m);
      if (requests.length === 2) for (const request of requests.reverse()) {
        send({id: request.id, result: request});
      }
    }
  `);
  const [first, second] = await Promise.all([
    client.command('Runtime.first', { value: 'one' }, 'session-one'),
    client.command('Runtime.second'),
  ]);
  assert.equal(first.method, 'Runtime.first');
  assert.deepEqual(first.params, { value: 'one' });
  assert.equal(first.sessionId, 'session-one');
  assert.equal(second.method, 'Runtime.second');
  assert.deepEqual(second.params, {});
  assert.equal(Object.hasOwn(second, 'sessionId'), false);
  assert.notEqual(first.id, second.id);
});

test('decodes split UTF-8 and multiple NUL-delimited messages with session notifications', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `
    function handle(m) {
      const bytes = Buffer.from(JSON.stringify({method:'Runtime.notice', sessionId:'s', params:{text:'a😀雪'}}) + '\\0'
        + JSON.stringify({id:m.id, result:{text:'😀雪'}}) + '\\0');
      const split = bytes.indexOf(Buffer.from('😀')) + 1;
      output.write(bytes.subarray(0, split));
      setTimeout(() => output.write(bytes.subarray(split)), 10);
    }
  `);
  const events = [];
  client.on('event', m => events.push(m));
  assert.deepEqual(await client.command('Runtime.evaluate'), { text: '😀雪' });
  assert.deepEqual(events, [{ method: 'Runtime.notice', sessionId: 's', params: { text: 'a😀雪' } }]);
});

test('protocol failures expose the method but no response or parameter details', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `
    function handle(m) { send({id:m.id, error:{code:-1,message:'private-response',data:'private-data'}}); }
  `);
  await assert.rejects(client.command('Runtime.evaluate', { expression: 'private-param' }), error => {
    assert.match(error.message, /Runtime\.evaluate/);
    assert.doesNotMatch(String(error), /private-/);
    assert.equal(error.cause, undefined);
    return true;
  });
});

test('times out, ignores late IDs, and remains usable', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `
    function handle(m) {
      if (m.method === 'Runtime.never') return;
      send({id:1, result:{stale:true}});
      send({id:m.id, result:{ok:true}});
    }
  `, { timeout: 500 });
  await assert.rejects(client.command('Runtime.never'), /Runtime\.never.*timed out/);
  assert.deepEqual(await client.command('Runtime.next'), { ok: true });
});

test('explicit close rejects all pending work, emits once, and removes owned listeners', { timeout: 5000 }, async t => {
  const { client, child, observed, baseline } = await fixture(t, 'function handle(m) {}');
  let closes = 0;
  client.on('close', error => { assert.ok(error instanceof Error); closes++; });
  const a = assert.rejects(client.command('Runtime.first'), /closed/);
  const b = assert.rejects(client.command('Runtime.second'), /closed/);
  client.close();
  client.close();
  await Promise.all([a, b]);
  await assert.rejects(client.command('Runtime.after'), /closed/);
  assert.equal(closes, 1);
  assert.deepEqual(observed.map(([emitter, event]) => emitter.listenerCount(event)), baseline);
  assert.equal(child.exitCode, null, 'client does not own process termination');
});

for (const code of [0, 7]) {
  test(`child exit ${code} rejects pending work`, { timeout: 5000 }, async t => {
    const { client } = await fixture(t, `function handle(m) { process.exit(${code}); }`);
    await assert.rejects(client.command('Runtime.wait'), /closed|exited/);
    await assert.rejects(client.command('Runtime.after'), /closed|exited/);
  });
}

for (const fd of [3, 4]) {
  test(`pipe ${fd} failure rejects pending work without disclosing errors`, { timeout: 5000 }, async t => {
    const { client, child } = await fixture(t, 'function handle(m) {}');
    const rejected = assert.rejects(client.command('Runtime.wait'), error => {
      assert.doesNotMatch(String(error), /private-stream/);
      return /pipe|closed/.test(error.message);
    });
    child.stdio[fd].destroy(new Error('private-stream'));
    await rejected;
  });
}

test('write to an already destroyed pipe rejects and closes', { timeout: 5000 }, async t => {
  const { client, child } = await fixture(t, 'function handle(m) {}');
  child.stdio[3].destroy();
  await assert.rejects(client.command('Runtime.write'), /pipe|closed/);
});

test('read EOF closes pending commands even while child is alive', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, 'function handle(m) { output.end(); }');
  await assert.rejects(client.command('Runtime.wait'), /pipe|closed/);
});

for (const raw of ['{private-malformed', 'null', '[]', '42', '{}', '{"id":1}', '{"id":1,"result":{},"error":{}}']) {
  test(`rejects malformed frame shape ${raw.startsWith('{private') ? 'invalid JSON' : raw}`, { timeout: 5000 }, async t => {
    const { client } = await fixture(t, `function handle(m) { output.write(${JSON.stringify(raw)} + '\\0'); }`);
    await assert.rejects(client.command('Runtime.wait'), error => {
      assert.match(error.message, /protocol|frame/i);
      assert.doesNotMatch(String(error), /private-malformed/);
      return true;
    });
  });
}

test('rejects invalid UTF-8 without reflecting the bytes', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `function handle(m) { output.write(Buffer.from([0xff, 0])); }`);
  await assert.rejects(client.command('Runtime.wait'), /protocol|frame/i);
});

for (const terminated of [false, true]) {
  test(`bounds oversized ${terminated ? 'terminated' : 'unterminated'} frame accumulation`, { timeout: 5000 }, async t => {
    const { client } = await fixture(t, `function handle(m) {
      output.write(Buffer.alloc(40, 32));
      setTimeout(() => output.write(Buffer.alloc(40, 32)), 5);
      ${terminated ? "setTimeout(() => output.write('\\0'), 10);" : ''}
    }`, { maxFrameBytes: 64 });
    await assert.rejects(client.command('Runtime.wait'), /frame.*limit|frame.*large/i);
  });
}

test('accepts exactly maxFrameBytes and resets budget between frames', { timeout: 5000 }, async t => {
  const raw = JSON.stringify({ id: 1, result: { text: '雪' } });
  const { client } = await fixture(t, `function handle(m) {
    send({id:m.id,result:{text:'雪'}});
  }`, { maxFrameBytes: Buffer.byteLength(raw) });
  assert.deepEqual(await client.command('Runtime.first'), { text: '雪' });
  assert.deepEqual(await client.command('Runtime.next'), { text: '雪' });
});

test('serialization failure is generic and does not poison subsequent commands', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, 'function handle(m) { send({id:m.id,result:{ok:true}}); }');
  const circular = {};
  circular.self = circular;
  await assert.rejects(client.command('Runtime.evaluate', circular), /serialize|encode/i);
  assert.deepEqual(await client.command('Runtime.next'), { ok: true });
});

test('rejects invalid limits before installing listeners', async () => {
  const { createChromiumPipe } = await import('./chromium-pipe.mjs');
  for (const options of [{ timeout: 0 }, { timeout: Infinity }, { maxFrameBytes: 0 }, { maxFrameBytes: 1.5 }]) {
    assert.throws(() => createChromiumPipe({}, options), /timeout|maxFrameBytes/);
  }
  assert.throws(() => createChromiumPipe({}), /stdio|pipe/i);
});

test('a later transport error includes only the command method and generic failure', { timeout: 5000 }, async t => {
  const { client, child } = await fixture(t, 'function handle(m) {}');
  const rejected = assert.rejects(client.command('Network.setCookies', { cookies: ['private-cookie'] }), error => {
    assert.match(error.message, /Network\.setCookies/);
    assert.doesNotMatch(String(error), /private-/);
    return true;
  });
  child.stdio[3].destroy(new Error('private-pipe-error'));
  await rejected;
});

test('peer closing its input rejects pending work without an unhandled stream error', { timeout: 5000 }, async t => {
  const { client } = await fixture(t, `function handle(m) {
    input.destroy();
    setInterval(() => {}, 1000);
  }`, { timeout: 1000 });
  await assert.rejects(client.command('Runtime.ready'), /pipe|closed/);
  await assert.rejects(client.command('Runtime.write'), /pipe|closed/);
  await new Promise(resolve => setImmediate(resolve));
});
