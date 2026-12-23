// Actual-app Chromium geometry/preview acceptance. Cookie is disposable fixture auth only.
// Called by test-monitoring-views.py when ARGUS_TEST_CHROME is set.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
const [chrome,base,cookieFile,artifactDir]=process.argv.slice(2);
assert(chrome && /^http:\/\/127\.0\.0\.1:\d+$/.test(base) && cookieFile && artifactDir);
const profile=fs.mkdtempSync(path.join(os.tmpdir(),'argus-view-browser-'));
const browser=spawn(chrome,['--headless=new','--no-sandbox','--disable-crashpad-for-testing','--disable-dev-shm-usage','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',env:{...process.env,XDG_CONFIG_HOME:path.join(profile,'config'),XDG_CACHE_HOME:path.join(profile,'cache')}});
const delay=ms=>new Promise(r=>setTimeout(r,ms));
let ws,id=0;const pending=new Map();const errors=[];
function command(method,params={}) {return new Promise((resolve,reject)=>{ const n=++id;const timer=setTimeout(()=>{pending.delete(n);reject(new Error(`CDP timeout ${method}`));},15000);pending.set(n,{resolve,reject,timer});ws.send(JSON.stringify({id:n,method,params}));});}
async function evaluate(expression) {const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails) throw new Error(r.exceptionDetails.text);return r.result.value;}
async function navigate(route) {
  await command('Page.navigate',{url:base+route});
  for(let i=0;i<100;i++){await delay(50);if(await evaluate(`location.pathname===${JSON.stringify(route.split('?')[0])} && document.readyState==='complete'`))return;}
  throw new Error('Navigation timed out');
}
try {
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100 && !fs.existsSync(portFile);i++){assert.equal(browser.exitCode,null);await delay(100);}
  const port=fs.readFileSync(portFile,'utf8').split('\n')[0];
  let tab;
  for(let i=0;i<100 && !tab;i++) {const tabs=await(await fetch(`http://127.0.0.1:${port}/json/list`)).json();tab=tabs.find(t=>t.type==='page');if(!tab)await delay(100);}
  assert(tab,'Chromium did not create the test page');
  ws=new WebSocket(tab.webSocketDebuggerUrl);
  await new Promise((resolve,reject)=>{ws.onopen=resolve;ws.onerror=reject;});
  ws.onmessage=event=>{const m=JSON.parse(event.data),p=pending.get(m.id);if(p){clearTimeout(p.timer);pending.delete(m.id);m.error?p.reject(new Error(m.error.message)):p.resolve(m.result);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.text);};
  await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
  const cookies=JSON.parse(fs.readFileSync(cookieFile,'utf8'));
  await command('Network.setExtraHTTPHeaders',{headers:{Cookie:cookies.map(c=>`${c.name}=${c.value}`).join('; ')}});
  fs.mkdirSync(artifactDir,{recursive:true});
  for(const [label,width,height] of [['desktop',1440,900],['mobile',390,844]]) {
    await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:label==='mobile'});
    for(const route of ['/?view=default-dashboard','/Map?view=default-map']) {
      await navigate(route);
      const before=await evaluate(`(() => {const b=document.querySelector('.site-header .view-banner');const h=document.querySelector('.site-header');const n=document.querySelector('.argus-nav');return {banner:!!b,width:b?.getBoundingClientRect().width,viewport:innerWidth,bannerTop:b?.getBoundingClientRect().top,navBottom:n.getBoundingClientRect().bottom,position:getComputedStyle(h).position,overflow:document.documentElement.scrollWidth>innerWidth};})()`);
      assert.ok(before.banner);assert.equal(before.position,'sticky');assert.ok(Math.abs(before.width-before.viewport)<2);assert.ok(Math.abs(before.bannerTop-before.navBottom)<2);assert.equal(before.overflow,false);
      // Force scroll range without inventing extra business records.
      await evaluate(`(() => {const s=document.createElement('div');s.style.height='1500px';document.body.append(s);window.scrollTo(0,600);})()`);await delay(100);
      const after=await evaluate(`(() => {const b=document.querySelector('.site-header .view-banner').getBoundingClientRect();return {scroll:scrollY,top:b.top,bottom:b.bottom,headerTop:document.querySelector('.site-header').getBoundingClientRect().top};})()`);
      assert.equal(after.scroll,600);assert.ok(Math.abs(after.headerTop)<2);assert.ok(after.top>=0 && after.bottom<height);
      const png=await command('Page.captureScreenshot',{format:'png'});
      fs.writeFileSync(path.join(artifactDir,`${label}-${route.startsWith('/Map')?'map':'dashboard'}-sticky.png`),Buffer.from(png.data,'base64'));
      console.log('PASS real browser sticky geometry',JSON.stringify({label,route,before,after}));
    }
    await navigate('/Admin/Settings');
    assert.equal(await evaluate(`document.querySelectorAll('.site-header .view-banner').length`),0);
    assert.equal(await evaluate(`document.documentElement.scrollWidth>innerWidth`),false);
    const preview=await evaluate(`(() => {const f=document.querySelector('form[action*="handler=SaveBanner"]');const t=f.querySelector('[name="bannerText"]');t.value='<script>PREVIEW</script>';t.dispatchEvent(new Event('input',{bubbles:true}));const p=f.querySelector('[data-banner-preview]');return {text:p.textContent,script:!!p.querySelector('script')};})()`);
    assert.equal(preview.text,'<script>PREVIEW</script>');assert.equal(preview.script,false);
    const png=await command('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(artifactDir,`${label}-settings.png`),Buffer.from(png.data,'base64'));
  }
  assert.deepEqual(errors,[]);
  console.log('PASS actual Chromium desktop/mobile: sticky full-width marking, no page overflow, Settings exclusion, safe live preview');
} finally {
  ws?.close();for(const p of pending.values())clearTimeout(p.timer);
  browser.kill('SIGTERM');await new Promise(resolve=>{if(browser.exitCode!==null || browser.signalCode!==null)return resolve();const timer=setTimeout(()=>{browser.kill('SIGKILL');resolve();},5000);browser.once('exit',()=>{clearTimeout(timer);resolve();});});
  fs.rmSync(profile,{recursive:true,force:true});
}
