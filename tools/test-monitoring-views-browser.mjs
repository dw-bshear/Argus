// Actual-app Chromium geometry/preview acceptance. Cookie is disposable fixture auth only.
// Called by test-monitoring-views.py when ARGUS_TEST_CHROME is set.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { createChromiumPipe } from './chromium-pipe.mjs';
const [chrome,base,cookieFile,artifactDir]=process.argv.slice(2);
assert(chrome && /^http:\/\/127\.0\.0\.1:\d+$/.test(base) && cookieFile && artifactDir);
const profile=fs.mkdtempSync(path.join(os.tmpdir(),'argus-view-browser-'));
const browser=spawn(chrome,['--headless=new','--no-sandbox','--disable-crashpad-for-testing','--disable-dev-shm-usage','--remote-debugging-pipe',`--user-data-dir=${profile}`,'about:blank'],{stdio:['ignore','ignore','ignore','pipe','pipe'],env:{...process.env,XDG_CONFIG_HOME:path.join(profile,'config'),XDG_CACHE_HOME:path.join(profile,'cache')}});
const delay=ms=>new Promise(r=>setTimeout(r,ms));
const cdp=createChromiumPipe(browser);let sessionId;const errors=[];
function command(method,params={}) {return cdp.command(method,params,sessionId);}
cdp.on('event',message=>{if(message.sessionId===sessionId && message.method==='Runtime.exceptionThrown')errors.push(message.params.exceptionDetails.text);});
async function evaluate(expression) {const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails) throw new Error(r.exceptionDetails.text);return r.result.value;}
async function navigate(route) {
  const navigation=await command('Page.navigate',{url:base+route});
  assert.equal(navigation.errorText,undefined,'Browser navigation failed');
  let state;
  for(let i=0;i<100;i++){await delay(50);state=await evaluate(`({path:location.pathname,ready:document.readyState})`);if(state.path===route.split('?')[0] && state.ready==='complete')return;}
  throw new Error(`Navigation timed out for ${route.split('?')[0]}: ${JSON.stringify(state)}`);
}
try {
  const {targetId}=await cdp.command('Target.createTarget',{url:'about:blank'});
  ({sessionId}=await cdp.command('Target.attachToTarget',{targetId,flatten:true}));
  await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
  const cookies=JSON.parse(fs.readFileSync(cookieFile,'utf8'));
  await command('Network.setCookies',{cookies:cookies.map(cookie=>({...cookie,url:base}))});
  fs.mkdirSync(artifactDir,{recursive:true});
  for(const [label,width,height] of [['desktop',1440,900],['mobile',390,844]]) {
    await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:label==='mobile'});
    for(const route of ['/?view=default-dashboard','/Map?view=default-map']) {
      await navigate(route);
      // CSS's layout viewport excludes a classic scrollbar; innerWidth does not.
      const before=await evaluate(`(() => {const b=document.querySelector('.site-header .view-banner');const h=document.querySelector('.site-header');const n=document.querySelector('.argus-nav');return {banner:!!b,width:b?.getBoundingClientRect().width,viewport:document.documentElement.clientWidth,bannerTop:b?.getBoundingClientRect().top,navBottom:n.getBoundingClientRect().bottom,position:getComputedStyle(h).position,overflow:document.documentElement.scrollWidth>document.documentElement.clientWidth};})()`);
      assert.ok(before.banner);assert.equal(before.position,'sticky');assert.ok(Math.abs(before.width-before.viewport)<2,JSON.stringify(before));assert.ok(Math.abs(before.bannerTop-before.navBottom)<2);assert.equal(before.overflow,false);
      // Force scroll range without records; bypass Bootstrap's smooth-scroll animation.
      await evaluate(`(() => {const s=document.createElement('div');s.style.height='1500px';document.body.append(s);window.scrollTo({left:0,top:600,behavior:'instant'});})()`);await delay(100);
      const after=await evaluate(`(() => {const b=document.querySelector('.site-header .view-banner').getBoundingClientRect();return {scroll:scrollY,scrollBehavior:getComputedStyle(document.documentElement).scrollBehavior,maxScroll:document.documentElement.scrollHeight-innerHeight,top:b.top,bottom:b.bottom,headerTop:document.querySelector('.site-header').getBoundingClientRect().top};})()`);
      assert.equal(after.scroll,600,JSON.stringify(after));assert.ok(Math.abs(after.headerTop)<2);assert.ok(after.top>=0 && after.bottom<height);
      const png=await command('Page.captureScreenshot',{format:'png'});
      fs.writeFileSync(path.join(artifactDir,`${label}-${route.startsWith('/Map')?'map':'dashboard'}-sticky.png`),Buffer.from(png.data,'base64'));
      console.log('PASS real browser sticky geometry',JSON.stringify({label,route,before,after}));
    }
    await navigate('/Admin/Settings');
    assert.equal(await evaluate(`document.querySelectorAll('.site-header .view-banner').length`),0);
    assert.equal(await evaluate(`document.documentElement.scrollWidth>document.documentElement.clientWidth`),false);
    const preview=await evaluate(`(() => {const f=document.querySelector('form[action*="handler=SaveBanner"]');const t=f.querySelector('[name="bannerText"]');t.value='<script>PREVIEW</script>';t.dispatchEvent(new Event('input',{bubbles:true}));const p=f.querySelector('[data-banner-preview]');return {text:p.textContent,script:!!p.querySelector('script')};})()`);
    assert.equal(preview.text,'<script>PREVIEW</script>');assert.equal(preview.script,false);
    const png=await command('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(artifactDir,`${label}-settings.png`),Buffer.from(png.data,'base64'));
  }
  assert.deepEqual(errors,[]);
  console.log('PASS actual Chromium desktop/mobile: sticky full-width marking, no page overflow, Settings exclusion, safe live preview');
} finally {
  cdp.close();
  browser.kill('SIGTERM');await new Promise(resolve=>{if(browser.exitCode!==null || browser.signalCode!==null)return resolve();const timer=setTimeout(()=>{browser.kill('SIGKILL');resolve();},5000);browser.once('exit',()=>{clearTimeout(timer);resolve();});});
  fs.rmSync(profile,{recursive:true,force:true});
}
