// Optional real-Chromium IPC acceptance; no app, lab credentials or geographic data.
// ARGUS_TEST_CHROME=/path/to/chrome node --test tools/test-chromium-pipe-browser.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { createChromiumPipe } from './chromium-pipe.mjs';

const chrome = process.env.ARGUS_TEST_CHROME;
test('real Chromium uses owned pipes for file payloads and flattened worker sessions', { skip: !chrome, timeout: 30000 }, async t => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'argus-real-pipe-'));
  let browser, cdp;
  let trapRequests = 0, authenticatedRequests = 0;
  const trap = http.createServer((req, res) => { trapRequests++; res.end('not the browser'); });
  trap.on('upgrade', (req, socket) => { trapRequests++; socket.destroy(); });
  const site = http.createServer((req, res) => {
    if (req.headers.cookie?.includes('Argus.PipeFixture=pipe-only-fixture')) authenticatedRequests++;
    res.writeHead(200, { 'Content-Type': 'text/html' });
    res.end('<!doctype html><title>Owned pipe fixture</title>');
  });
  t.after(async () => {
    cdp?.close();
    if (browser && browser.exitCode === null && browser.signalCode === null) {
      browser.kill('SIGKILL');
      await new Promise((resolve, reject) => {
        const timer = setTimeout(() => reject(new Error('Browser cleanup deadline')), 3000);
        browser.once('exit', () => { clearTimeout(timer); resolve(); });
      });
    }
    site.closeAllConnections(); trap.closeAllConnections();
    await Promise.all([site, trap].map(server => new Promise(resolve => server.close(resolve))));
    fs.rmSync(folder, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
  });
  await Promise.all([site, trap].map(server => new Promise(resolve => server.listen(0, '127.0.0.1', resolve))));
  await (await fetch(`http://127.0.0.1:${trap.address().port}/json/list`, { redirect: 'error' })).text();
  assert.equal(trapRequests, 1, 'Endpoint trap positive control did not execute');
  trapRequests = 0;
  const base = `http://127.0.0.1:${site.address().port}`;
  const profile = path.join(folder, 'profile'); fs.mkdirSync(profile, { mode: 0o700 });
  // A syntactically valid stale/forged endpoint points at the trap, not this child.
  fs.writeFileSync(path.join(profile, 'DevToolsActivePort'), `${trap.address().port}\n/devtools/browser/trap\n`, { mode: 0o600 });
  const scriptFile = path.join(folder, 'exercise.js');
  fs.writeFileSync(scriptFile, `globalThis.pipeWorker = new Worker(URL.createObjectURL(new Blob(['console.log("PIPE_WORKER_READY")'], {type:'text/javascript'}))); 'pipe eval 😀';`, { mode: 0o600 });
  browser = spawn(chrome, ['--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--disable-background-networking', '--remote-debugging-pipe', `--user-data-dir=${profile}`, 'about:blank'], { stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'] });
  cdp = createChromiumPipe(browser, { timeout: 5000 });
  const sessions = new Map(), errors = [];
  let workerReadyResolve;
  const workerReady = new Promise(resolve => { workerReadyResolve = resolve; });
  async function configure(sessionId, info) {
    await cdp.command('Network.enable', {}, sessionId);
    await cdp.command('Runtime.enable', {}, sessionId);
    await cdp.command('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true }, sessionId);
    if (info.type === 'page') await cdp.command('Page.enable', {}, sessionId);
    await cdp.command('Runtime.runIfWaitingForDebugger', {}, sessionId);
    sessions.set(info.targetId, { sessionId, type: info.type });
  }
  cdp.on('event', message => {
    if (message.method === 'Target.attachedToTarget') configure(message.params.sessionId, message.params.targetInfo).catch(() => errors.push('Target configuration failed'));
    if (message.method === 'Runtime.consoleAPICalled' && message.params.args.some(arg => arg.value === 'PIPE_WORKER_READY')) workerReadyResolve(message.sessionId);
  });
  assert.match((await cdp.command('Browser.getVersion')).product, /Chrome/);
  await cdp.command('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true });
  const { targetId } = await cdp.command('Target.createTarget', { url: 'about:blank' });
  for (let i = 0; i < 100 && !sessions.has(targetId); i++) await new Promise(resolve => setTimeout(resolve, 20));
  assert(sessions.has(targetId), 'Page session did not become ready');
  const { sessionId } = sessions.get(targetId);
  assert.equal((await cdp.command('Network.setCookie', { name: 'Argus.PipeFixture', value: 'pipe-only-fixture', url: base, httpOnly: true }, sessionId)).success, true);
  const navigation = await cdp.command('Page.navigate', { url: base }, sessionId);
  assert.equal(navigation.errorText, undefined);
  for (let i = 0; i < 100; i++) {
    const state = await cdp.command('Runtime.evaluate', { expression: "document.title === 'Owned pipe fixture' && document.readyState === 'complete'", returnByValue: true }, sessionId);
    if (state.result.value) break;
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  const result = await cdp.command('Runtime.evaluate', { expression: fs.readFileSync(scriptFile, 'utf8'), returnByValue: true }, sessionId);
  assert.equal(result.exceptionDetails, undefined);
  assert.equal(result.result.value, 'pipe eval 😀');
  let timer;
  try {
    const workerSession = await Promise.race([workerReady, new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Worker session deadline')), 5000); })]);
    assert.notEqual(workerSession, sessionId);
    assert.equal((await cdp.command('Runtime.evaluate', { expression: '6 * 7', returnByValue: true }, workerSession)).result.value, 42);
  } finally { clearTimeout(timer); }
  assert.deepEqual(errors, []);
  assert(authenticatedRequests > 0, 'Origin-scoped fixture cookie was not delivered');
  assert.equal(trapRequests, 0, 'Port-file data influenced a network destination');
});
