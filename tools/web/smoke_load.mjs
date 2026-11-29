#!/usr/bin/env node
// Chibi Clash web smoke + load-time tool. Zero dependencies (Node 22+, built-in WebSocket / fetch / http).
// Drives headless Chrome over the DevTools Protocol, loads the game, records console, errors, bytes and milestones.
//
//   node tools/web/smoke_load.mjs --dir build/WebGL --query selftest=1 \
//        --wait-for '\[Startup\] menu ready' --wait-for '\[SelfTest\] PASS' --timeout 600
//   node tools/web/smoke_load.mjs --url https://eurekaorwhatever.github.io/ChibiSmashUnity/ --wait-bar --settle 20 --warm
//
// Options: --dir <folder> | --url <url>; --query <qs>; --throttle <MB/s>; --latency <ms>; --wait-for <regex> (repeatable);
//   --wait-bar (also wait until the old template hides #unity-loading-bar); --settle <s> (keep recording after the waits);
//   --timeout <s> (default 300); --screenshot <png>; --warm; --gh; --out <json>; --chrome <path>; --quiet (no console echo).
// Exit 0 only if every --wait-for matched in time and there was no [SelfTest] FAIL, [ContentPacks] FAILED or uncaught exception.
import http from 'node:http';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawn, spawnSync } from 'node:child_process';

// ---------------------------------------------------------------- args
const argv = process.argv.slice(2);
const opt = { waitFor: [] };
const flags = new Set(['warm', 'gh', 'wait-bar', 'quiet']);
for (let i = 0; i < argv.length; i++) {
  const a = argv[i];
  if (!a.startsWith('--')) { console.error('Unexpected argument: ' + a); process.exit(2); }
  const k = a.slice(2);
  if (flags.has(k)) { opt[k] = true; continue; }
  const v = argv[++i];
  if (v === undefined) { console.error('Missing value for ' + a); process.exit(2); }
  if (k === 'wait-for') opt.waitFor.push(v); else opt[k] = v;
}
if (!opt.dir && !opt.url) { console.error('Give --dir <folder> or --url <url>'); process.exit(2); }
const timeoutMs = (parseFloat(opt.timeout) || 300) * 1000;
const settleMs = (parseFloat(opt.settle) || 0) * 1000;
const waitRes = opt.waitFor.map((s) => new RegExp(s));
const MILESTONES = {
  menuReady: /\[Startup\] menu ready/,
  indexLoaded: /\[ContentPacks\] index loaded/,
  allPacksReady: /\[ContentPacks\] all packs ready/,
  selfTestPass: /\[SelfTest\] PASS/,
};
const FAILS = [/\[SelfTest\] FAIL/, /\[ContentPacks\] FAILED/];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const mb = (b) => (b / 1048576).toFixed(1);

// ---------------------------------------------------------------- static server (mimics GitHub Pages)
const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.json': 'application/json', '.txt': 'text/plain; charset=utf-8', '.png': 'image/png', '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg', '.ico': 'image/x-icon', '.svg': 'image/svg+xml', '.wasm': 'application/wasm',
  '.data': 'application/octet-stream', '.unityweb': 'application/octet-stream', '.br': 'application/octet-stream',
  '.gz': 'application/octet-stream', '.ttf': 'font/ttf', '.woff': 'font/woff', '.woff2': 'font/woff2',
  '.mp3': 'audio/mpeg', '.wav': 'audio/wav', '.ogg': 'audio/ogg', '.bundle': 'application/octet-stream',
};
function serve(root) {
  root = path.resolve(root);
  const server = http.createServer((req, res) => {
    try {
      let rel = decodeURIComponent(new URL(req.url, 'http://x').pathname);
      let file = path.resolve(root, '.' + rel);
      if (file !== root && !file.startsWith(root + path.sep)) { res.writeHead(403).end(); return; }
      if (fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, 'index.html');
      if (!fs.existsSync(file)) { res.writeHead(404, { 'Content-Type': 'text/plain' }).end('not found'); return; }
      const st = fs.statSync(file);
      // GitHub Pages: no Content-Encoding for any file (so Unity must use its decompression fallback), 10 min cache.
      const h = {
        'Content-Type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream',
        'Accept-Ranges': 'bytes', 'Cache-Control': 'max-age=600', 'Last-Modified': st.mtime.toUTCString(),
        'ETag': `"${st.size.toString(16)}-${Math.floor(st.mtimeMs).toString(16)}"`,
      };
      const m = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range || '');
      let start = 0, end = st.size - 1, code = 200;
      if (m && (m[1] || m[2])) {
        if (m[1]) { start = +m[1]; if (m[2]) end = Math.min(+m[2], end); } else { start = Math.max(0, st.size - +m[2]); }
        if (start > end) { res.writeHead(416, { 'Content-Range': `bytes */${st.size}` }).end(); return; }
        code = 206; h['Content-Range'] = `bytes ${start}-${end}/${st.size}`;
      }
      h['Content-Length'] = end - start + 1;
      res.writeHead(code, h);
      if (req.method === 'HEAD') { res.end(); return; }
      fs.createReadStream(file, { start, end }).pipe(res);
    } catch (e) { res.writeHead(500).end(String(e && e.message)); }
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve(server)));
}

// ---------------------------------------------------------------- chrome
function findChrome() {
  if (opt.chrome) return opt.chrome;
  const c = process.platform === 'win32'
    ? ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
       'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe']
    : process.platform === 'darwin'
      ? ['/Applications/Google Chrome.app/Contents/MacOS/Google Chrome']
      : ['/usr/bin/google-chrome', '/usr/bin/google-chrome-stable', '/usr/bin/chromium', '/usr/bin/chromium-browser'];
  const hit = c.find((p) => fs.existsSync(p));
  if (!hit) { console.error('No Chrome/Edge found; pass --chrome <path>'); process.exit(2); }
  return hit;
}

async function launchChrome(profile) {
  const args = [
    '--headless=new', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--mute-audio',
    '--autoplay-policy=no-user-gesture-required', '--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream',
    '--no-first-run', '--no-default-browser-check', '--remote-debugging-port=0', '--disable-extensions',
    '--window-size=1280,720', `--user-data-dir=${profile}`, 'about:blank',
  ];
  if (process.platform === 'linux') { args.push('--disable-dev-shm-usage'); if (process.env.CI) args.push('--no-sandbox'); }
  const child = spawn(findChrome(), args, { stdio: 'ignore', windowsHide: true });
  const portFile = path.join(profile, 'DevToolsActivePort');
  for (let i = 0; i < 200; i++) {
    if (fs.existsSync(portFile)) {
      const [port, p] = fs.readFileSync(portFile, 'utf8').split('\n');
      if (port && p) return { child, ws: `ws://127.0.0.1:${port.trim()}${p.trim()}` };
    }
    if (child.exitCode !== null) throw new Error('Chrome exited early (code ' + child.exitCode + ')');
    await sleep(100);
  }
  throw new Error('Chrome did not publish DevToolsActivePort');
}

function killChrome(child) {
  if (!child || child.exitCode !== null) return;
  try {
    if (process.platform === 'win32') spawnSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
    else child.kill('SIGKILL');
  } catch { /* already gone */ }
}

class Cdp {
  constructor(url) { this.id = 0; this.pending = new Map(); this.handlers = []; this.url = url; }
  open() {
    return new Promise((resolve, reject) => {
      this.ws = new WebSocket(this.url);
      this.ws.onopen = () => resolve();
      this.ws.onerror = () => reject(new Error('DevTools socket error'));
      this.ws.onmessage = (ev) => {
        const m = JSON.parse(ev.data);
        if (m.id && this.pending.has(m.id)) {
          const { res, rej } = this.pending.get(m.id); this.pending.delete(m.id);
          m.error ? rej(new Error(m.error.message)) : res(m.result);
        } else if (m.method) for (const h of this.handlers) h(m);
      };
    });
  }
  send(method, params = {}, sessionId) {
    const id = ++this.id;
    return new Promise((res, rej) => { this.pending.set(id, { res, rej }); this.ws.send(JSON.stringify({ id, method, params, sessionId })); });
  }
  on(h) { this.handlers.push(h); }
  close() { try { this.ws.close(); } catch { /* ignore */ } }
}

// ---------------------------------------------------------------- one visit
async function visit(cdp, session, url, label) {
  const R = {
    label, url: url.replace(/\?.*$/, '') + (url.includes('?') ? '?' + url.split('?')[1] : ''),
    fcpMs: null, milestones: {}, waits: {}, bytesTotal: 0, bytesAtMilestone: {},
    console: [], exceptions: [], badRequests: [], failedChecks: [], matchedAll: false, timedOut: false, requests: 0,
  };
  const reqs = new Map();
  let t0 = 0, barSeen = false, doneAt = 0;
  const now = () => Math.round(performance.now() - t0);
  const mark = (name, extra) => { if (R.milestones[name] === undefined) { R.milestones[name] = now(); R.bytesAtMilestone[name] = R.bytesTotal; if (extra) R[name + 'Info'] = extra; } };
  const onLine = (text) => {
    const line = { t: now(), text: text.length > 500 ? text.slice(0, 500) + '...' : text };
    R.console.push(line);
    if (!opt.quiet) console.log(`  [${(line.t / 1000).toFixed(1)}s] ${line.text.replace(/\s+/g, ' ').slice(0, 220)}`);
    for (const [name, re] of Object.entries(MILESTONES)) if (re.test(text)) mark(name);
    waitRes.forEach((re, i) => { if (R.waits[i] === undefined && re.test(text)) R.waits[i] = now(); });
    for (const re of FAILS) if (re.test(text)) R.failedChecks.push(line.text);
  };
  cdp.handlers.length = 0;
  cdp.on((m) => {
    if (m.sessionId !== session) return;
    const p = m.params;
    switch (m.method) {
      case 'Runtime.consoleAPICalled':
        onLine(p.args.map((a) => (a.value !== undefined ? String(a.value) : a.description || a.type)).join(' ')); break;
      case 'Log.entryAdded': onLine(`[${p.entry.level}] ${p.entry.text}${p.entry.url ? ' (' + p.entry.url + ')' : ''}`); break;
      case 'Runtime.exceptionThrown': {
        const d = p.exceptionDetails;
        R.exceptions.push({ t: now(), text: (d.exception && (d.exception.description || d.exception.value)) || d.text }); break;
      }
      case 'Network.requestWillBeSent': reqs.set(p.requestId, p.request.url); R.requests++; break;
      case 'Network.responseReceived':
        if (p.response.status >= 400) R.badRequests.push({ url: p.response.url, status: p.response.status }); break;
      case 'Network.loadingFailed':
        if (!p.canceled) R.badRequests.push({ url: reqs.get(p.requestId) || '?', error: p.errorText }); break;
      case 'Network.loadingFinished': R.bytesTotal += p.encodedDataLength || 0; break;
      default: break;
    }
  });
  await cdp.send('Page.navigate', { url: 'about:blank' }, session);
  await sleep(200);
  t0 = performance.now();
  await cdp.send('Page.navigate', { url }, session);

  const poll = async () => {
    try {
      const r = await cdp.send('Runtime.evaluate', {
        expression: `(()=>{const e=document.querySelector('#unity-loading-container')||document.querySelector('#unity-loading-bar');const f=performance.getEntriesByName('first-contentful-paint')[0];` +
          `return JSON.stringify({bar:e?getComputedStyle(e).display:null,fcp:f?Math.round(f.startTime):null})})()`, returnByValue: true,
      }, session);
      const v = JSON.parse(r.result.value);
      if (v.fcp !== null && R.fcpMs === null) R.fcpMs = v.fcp;
      if (v.bar !== null) {
        if (v.bar !== 'none') barSeen = true;
        else if (barSeen) mark('loadingBarHidden');
      }
    } catch { /* page navigating */ }
  };
  while (now() < timeoutMs) {
    await sleep(500);
    await poll();
    const waitsOk = waitRes.every((_, i) => R.waits[i] !== undefined) && (!opt['wait-bar'] || R.milestones.loadingBarHidden !== undefined);
    const bad = R.failedChecks.length || R.exceptions.length;
    if (waitsOk && !doneAt) doneAt = now();
    if (waitsOk && now() - doneAt >= settleMs) break;
    if (bad && !opt['keep-going']) { await sleep(1000); break; }   // fail fast; give the log a moment to flush
  }
  await poll();
  R.matchedAll = waitRes.every((_, i) => R.waits[i] !== undefined) && (!opt['wait-bar'] || R.milestones.loadingBarHidden !== undefined);
  R.timedOut = !R.matchedAll && !(R.failedChecks.length || R.exceptions.length);
  R.durationMs = now();
  R.waitPatterns = opt.waitFor;
  R.ok = R.matchedAll && !R.failedChecks.length && !R.exceptions.length;
  return R;
}

function summary(R) {
  const L = [`== ${R.label} visit: ${R.ok ? 'OK' : 'FAILED'} (${(R.durationMs / 1000).toFixed(1)} s) ==`];
  const ms = (v) => (v === undefined || v === null ? 'never' : (v / 1000).toFixed(1) + ' s');
  L.push(`  first contentful paint : ${ms(R.fcpMs)}`);
  for (const k of ['loadingBarHidden', 'menuReady', 'indexLoaded', 'allPacksReady', 'selfTestPass']) {
    if (R.milestones[k] !== undefined) L.push(`  ${k.padEnd(22)} : ${ms(R.milestones[k])}  (${mb(R.bytesAtMilestone[k])} MB received before)`);
  }
  L.push(`  bytes received (total) : ${mb(R.bytesTotal)} MB in ${R.requests} requests`);
  R.waitPatterns.forEach((p, i) => L.push(`  wait-for ${p} : ${R.waits[i] !== undefined ? 'matched at ' + ms(R.waits[i]) : 'NOT MATCHED'}`));
  if (opt['wait-bar']) L.push(`  wait-bar : ${R.milestones.loadingBarHidden !== undefined ? 'hidden' : 'NOT hidden'}`);
  for (const f of R.failedChecks) L.push('  FAIL line: ' + f.slice(0, 200));
  for (const e of R.exceptions.slice(0, 5)) L.push('  EXCEPTION: ' + String(e.text).slice(0, 300));
  for (const b of R.badRequests.slice(0, 8)) L.push('  bad request: ' + (b.status || b.error) + ' ' + b.url);
  if (R.timedOut) L.push('  TIMED OUT');
  return L.join('\n');
}

// ---------------------------------------------------------------- main
let server, chrome, profile, cdp, exitCode = 1;
try {
  let base = opt.url;
  if (opt.dir) {
    server = await serve(opt.dir);
    base = `http://127.0.0.1:${server.address().port}/`;
  }
  let url = base;
  if (opt.query) url += (url.includes('?') ? '&' : '?') + opt.query.replace(/^\?/, '');
  profile = fs.mkdtempSync(path.join(os.tmpdir(), 'chibi-smoke-'));
  const launched = await launchChrome(profile);
  chrome = launched.child;
  cdp = new Cdp(launched.ws);
  await cdp.open();
  const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await cdp.send('Target.attachToTarget', { targetId, flatten: true });
  for (const d of ['Page', 'Runtime', 'Log', 'Network']) await cdp.send(d + '.enable', {}, sessionId);
  await cdp.send('Emulation.setDeviceMetricsOverride', { width: 1280, height: 720, deviceScaleFactor: 1, mobile: false }, sessionId);
  if (opt.throttle || opt.latency) {
    await cdp.send('Network.emulateNetworkConditions', {
      offline: false, latency: parseFloat(opt.latency) || 0,
      downloadThroughput: opt.throttle ? Math.round(parseFloat(opt.throttle) * 1048576) : -1,
      uploadThroughput: opt.throttle ? Math.round(parseFloat(opt.throttle) * 1048576) : -1,
    }, sessionId);
  }
  const visits = [];
  const cold = await visit(cdp, sessionId, url, 'cold (first)');
  visits.push(cold);
  if (opt.screenshot) {
    try {
      const shot = await cdp.send('Page.captureScreenshot', { format: 'png' }, sessionId);
      fs.mkdirSync(path.dirname(path.resolve(opt.screenshot)), { recursive: true });
      fs.writeFileSync(opt.screenshot, Buffer.from(shot.data, 'base64'));
    } catch (e) { console.error('screenshot failed: ' + e.message); }
  }
  console.log(summary(cold));
  if (opt.warm) {
    const warm = await visit(cdp, sessionId, url, 'warm (repeat)');
    visits.push(warm);
    console.log(summary(warm));
  }
  const result = { ok: visits.every((v) => v.ok), throttleMBps: opt.throttle ? +opt.throttle : null, latencyMs: opt.latency ? +opt.latency : null, visits };
  if (opt.gh) {
    for (const v of visits) {
      const m = v.milestones;
      if (m.menuReady !== undefined) console.log(`::notice title=Web ${v.label}: menu ready::${(m.menuReady / 1000).toFixed(1)} s, ${mb(v.bytesAtMilestone.menuReady)} MB received before it` + (opt.throttle ? ` (throttle ${opt.throttle} MB/s)` : ''));
      if (m.allPacksReady !== undefined) console.log(`::notice title=Web ${v.label}: all packs ready::${(m.allPacksReady / 1000).toFixed(1)} s, ${mb(v.bytesTotal)} MB total`);
      if (m.selfTestPass !== undefined) console.log(`::notice title=Web ${v.label}: self-test passed::${(m.selfTestPass / 1000).toFixed(1)} s`);
      for (const f of v.failedChecks) console.log(`::error title=Web ${v.label} check failed::${f.replace(/[\r\n]+/g, ' ').slice(0, 300)}`);
      for (const e of v.exceptions.slice(0, 3)) console.log(`::error title=Web ${v.label} uncaught exception::${String(e.text).replace(/[\r\n]+/g, ' ').slice(0, 300)}`);
      if (v.timedOut) console.log(`::error title=Web ${v.label} timed out::Not matched: ${v.waitPatterns.filter((_, i) => v.waits[i] === undefined).join(' | ')}`);
    }
  }
  if (opt.out) { fs.mkdirSync(path.dirname(path.resolve(opt.out)), { recursive: true }); fs.writeFileSync(opt.out, JSON.stringify(result, null, 2)); }
  const slim = { ok: result.ok, throttleMBps: result.throttleMBps, latencyMs: result.latencyMs, visits: visits.map((v) => ({
    label: v.label, ok: v.ok, fcpMs: v.fcpMs, milestones: v.milestones, bytesAtMilestone: v.bytesAtMilestone, bytesTotal: v.bytesTotal,
    requests: v.requests, badRequests: v.badRequests.length, exceptions: v.exceptions.length, failedChecks: v.failedChecks, timedOut: v.timedOut })) };
  console.log(JSON.stringify(slim));
  exitCode = result.ok ? 0 : 1;
} catch (e) {
  console.error('smoke_load error: ' + (e && e.message));
  if (opt.gh) console.log(`::error title=Web smoke tool error::${String(e && e.message).replace(/[\r\n]+/g, ' ').slice(0, 300)}`);
  exitCode = 1;
} finally {
  try { cdp && cdp.close(); } catch { /* ignore */ }
  killChrome(chrome);
  try { server && server.close(); } catch { /* ignore */ }
  if (profile) { await sleep(500); try { fs.rmSync(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }); } catch { /* temp dir left behind */ } }
}
process.exit(exitCode);
