// Real Chromium/CDP acceptance against the isolated vector PMTiles host.
// Usage: node tools/test-vector-browser.mjs <chrome> <protected-cookie.json> <screenshot.png>
// Requires an activated real Protomaps fixture on http://127.0.0.1:5096.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
const [chrome, cookieFile, screenshot] = process.argv.slice(2);
assert(chrome && cookieFile && screenshot, 'Supply Chromium path, protected cookie file, screenshot path');
const base = 'http://127.0.0.1:5096';
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'argus-vector-browser-'));
const browser = spawn(chrome, ['--headless=new', '--no-sandbox', '--disable-dev-shm-usage', '--enable-unsafe-swiftshader', '--use-angle=swiftshader', '--remote-debugging-address=127.0.0.1', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { stdio: 'ignore', detached: process.platform !== 'win32' });
const delay = (ms) => new Promise(r => setTimeout(r, ms));
let ws;
let nextId = 0;
const pending = new Map();
const sessions = new Map();
const requests = [];
const responses = [];
const failures = [];
const errors = [];
const consoleErrors = [];
const runtimeExceptions = [];
const tasks = new Set();
function command(method, params = {}, sessionId) {
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error(`CDP timeout: ${method}`)); }, 15000);
    pending.set(id, { resolve, reject, timer });
    ws.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
  });
}
async function configure(sessionId, targetInfo) {
  await command('Network.enable', {}, sessionId);
  await command('Runtime.enable', {}, sessionId);
  await command('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true }, sessionId);
  if (targetInfo.type === 'page') await command('Page.enable', {}, sessionId);
  await command('Runtime.runIfWaitingForDebugger', {}, sessionId);
  sessions.set(targetInfo.targetId, sessionId);
}
async function evaluate(sessionId, expression) {
  const result = await command('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }, sessionId);
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
  return result.result.value;
}
try {
  const portFile = path.join(profile, 'DevToolsActivePort');
  for (let i = 0; i < 100 && !fs.existsSync(portFile); i++) {
    assert(browser.exitCode === null, 'Chromium exited before debugging became available');
    await delay(100);
  }
  const [port, endpoint] = fs.readFileSync(portFile, 'utf8').trim().split('\n');
  ws = new WebSocket(`ws://127.0.0.1:${port}${endpoint}`);
  await new Promise((resolve, reject) => { ws.addEventListener('open', resolve, { once: true }); ws.addEventListener('error', reject, { once: true }); });
  ws.addEventListener('message', event => {
    const message = JSON.parse(event.data);
    if (message.id) {
      const item = pending.get(message.id);
      if (item) { clearTimeout(item.timer); pending.delete(message.id); message.error ? item.reject(new Error(message.error.message)) : item.resolve(message.result); }
      return;
    }
    if (message.method === 'Target.attachedToTarget') {
      const task = configure(message.params.sessionId, message.params.targetInfo).catch(e => errors.push(e.message));
      tasks.add(task); task.finally(() => tasks.delete(task));
    }
    if (message.method === 'Network.requestWillBeSent') requests.push({ session: message.sessionId, id: message.params.requestId, url: message.params.request.url });
    if (message.method === 'Network.responseReceived') responses.push({ url: message.params.response.url, status: message.params.response.status });
    if (message.method === 'Network.loadingFailed' && !message.params.canceled) failures.push(message.params.errorText);
    if (message.method === 'Runtime.consoleAPICalled' && message.params.type === 'error') consoleErrors.push(message.params.args.map(a => a.description || a.value || '').join(' '));
    if (message.method === 'Runtime.exceptionThrown') runtimeExceptions.push(message.params.exceptionDetails.exception?.description || message.params.exceptionDetails.text);
  });
  await command('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true });
  const { targetId } = await command('Target.createTarget', { url: 'about:blank' });
  for (let i = 0; i < 100 && !sessions.has(targetId); i++) await delay(50);
  assert(sessions.has(targetId), 'Could not attach page');
  const session = sessions.get(targetId);
  const cookie = JSON.parse(fs.readFileSync(cookieFile, 'utf8'));
  assert((await command('Network.setCookie', { ...cookie, url: base, httpOnly: true }, session)).success);
  await command('Page.navigate', { url: base + '/Map' }, session);
  let state;
  for (let i = 0; i < 120; i++) {
    state = await evaluate(session, `(() => { const e=document.getElementById('argus-map'); const m=e?.argusVectorMap; return {source:e?.dataset.activeSource, ready:!!m?.loaded() && !!m?.areTilesLoaded(), features:m?.queryRenderedFeatures().length}; })()`);
    if (state.ready && state.features) break;
    await delay(250);
  }
  assert(state.ready && state.features, `Vector map failed to render: ${JSON.stringify(state)}`);
  let report;
  try {
    report = await evaluate(session, fs.readFileSync(path.join(root, 'tools/verify-vector-browser.js'), 'utf8'));
  } catch (error) {
    console.error(JSON.stringify({ state, responses, failures, errors, consoleErrors }, null, 2));
    const capture = await command('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false }, session);
    fs.writeFileSync(screenshot, Buffer.from(capture.data, 'base64'));
    throw error;
  }
  const popup = await evaluate(session, `(() => { const marker=document.querySelector('.argus-location-icon'); if(!marker) return false; marker.click(); return !!document.querySelector('.argus-map-popup'); })()`);
  assert(popup, 'Location marker popup did not open');
  const external = requests.filter(r => /^https?:/.test(r.url) && new URL(r.url).origin !== base);
  assert.deepEqual(external, [], 'External runtime requests, including workers');
  assert(responses.some(r => r.url.includes('/map-data/') && r.status === 206), 'No real 206 archive response');
  assert.deepEqual(errors, [], 'CDP worker instrumentation failed');
  assert.deepEqual(failures, [], 'Failed resource requests');
  assert.deepEqual(consoleErrors, [], 'Unexpected browser console errors');
  assert.deepEqual(runtimeExceptions, [], 'Unexpected browser runtime exceptions');
  const capture = await command('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false }, session);
  fs.writeFileSync(screenshot, Buffer.from(capture.data, 'base64'));
  await evaluate(session, `(() => { document.getElementById('argus-map').argusVectorMap.fire('error', { error: new Error('Controlled browser acceptance failure') }); return true; })()`);
  await delay(100);
  const fallback = await evaluate(session, `({source: document.getElementById('argus-map').dataset.activeSource, markers: document.querySelectorAll('.argus-location-icon,.argus-cluster').length, popup: !!document.querySelector('.argus-map-popup')})`);
  assert.equal(fallback.source, 'zip', 'Asynchronous vector renderer errors must select ZIP fallback');
  assert(fallback.markers > 0 && fallback.popup, 'Fallback must preserve business markers and popup');
  console.log(JSON.stringify({ ...report, locationPopup: popup, asyncRendererFallback: 'PASS', archiveRangeResponses: responses.filter(r => r.url.includes('/map-data/') && r.status === 206).length, instrumentedSessions: sessions.size, upstreamIncludingWorkers: external.length, screenshot }, null, 2));
} finally {
  ws?.close();
  if (process.platform !== 'win32') {
    try { process.kill(-browser.pid, 'SIGTERM'); } catch (error) { if (error.code !== 'ESRCH') throw error; }
  } else browser.kill('SIGTERM');
  await new Promise(resolve => { if (browser.exitCode !== null) resolve(); else { browser.once('exit', resolve); setTimeout(() => { browser.kill('SIGKILL'); resolve(); }, 5000).unref(); } });
  if (process.platform !== 'win32') {
    try { process.kill(-browser.pid, 'SIGKILL'); } catch (error) { if (error.code !== 'ESRCH') throw error; }
  }
  await delay(100);
  fs.rmSync(profile, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
}
