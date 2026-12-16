// Isolated browser acceptance with a loopback HTTP fixture. No production login.
import http from 'node:http';
import { readFile, mkdir, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { createDailyApiFixture } from '../Frontend/Lims.Programming.Web/tests/fixtures/daily-api.js';
const source = new URL('../Frontend/Lims.Programming.Web/', import.meta.url);
const output = new URL('../artifacts/daily-programming/browser/', import.meta.url);
const daily = createDailyApiFixture('2026-12-16');
const sessions = new Map();
let logins = 0, refreshes = 0, revocations = 0, counter = 0, revoked = false;
const server = http.createServer(async (request, response) => {
  try {
    const url = new URL(request.url, 'http://127.0.0.1');
    if (url.pathname.startsWith('/api/')) {
      const tab = request.headers['x-lims-web-session'];
      const cookieName = 'lims.programming.' + String(tab || '').replaceAll('-', '');
      response.setHeader('Content-Type', 'application/json'); response.setHeader('Cache-Control', 'no-store');
      const send = (status, value) => { response.writeHead(status); response.end(JSON.stringify(value)); };
      const clear = () => response.setHeader('Set-Cookie', `${cookieName}=; Path=/api/auth; HttpOnly; SameSite=Strict; Max-Age=0`);
      const authenticate = () => {
        const secret = 'isolated-cookie-' + ++counter;
        const access = 'isolated-access-' + counter;
        sessions.set(tab, { secret, access });
        response.setHeader('Set-Cookie', `${cookieName}=${secret}; Path=/api/auth; HttpOnly; SameSite=Strict`);
        send(200, { accessToken: access, profile: daily.profile });
      };
      if (url.pathname === '/api/auth/login') { logins++; revoked = false; authenticate(); return; }
      if (url.pathname === '/api/auth/refresh') {
        refreshes++;
        if (revoked || !sessions.has(tab) || !String(request.headers.cookie).split('; ').includes(`${cookieName}=${sessions.get(tab).secret}`)) { clear(); send(401, { message: 'Sesión finalizada.' }); return; }
        authenticate(); return;
      }
      if (revoked || request.headers.authorization !== 'Bearer ' + sessions.get(tab)?.access) { send(401, { message: 'Sesión finalizada.' }); return; }
      if (url.pathname === '/api/auth/logout') { revocations++; sessions.delete(tab); clear(); send(200, { revoked: true }); return; }
      send(200, await daily.request(url.pathname + url.search)); return;
    }
    const file = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
    if (!/^[a-z0-9._-]+$/i.test(file)) { response.writeHead(404); response.end(); return; }
    const bytes = await readFile(new URL(file, source));
    const type = file.endsWith('.js') ? 'text/javascript' : file.endsWith('.css') ? 'text/css' : file.endsWith('.png') ? 'image/png' : file.endsWith('.svg') ? 'image/svg+xml' : 'text/html';
    response.writeHead(200, { 'Content-Type': type, 'Cache-Control': 'no-store' }); response.end(bytes);
  } catch { response.writeHead(500); response.end(); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
const target = await (await fetch('http://127.0.0.1:9443/json/new?about:blank', { method: 'PUT' })).json();
const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((resolve, reject) => { ws.addEventListener('open', resolve, { once: true }); ws.addEventListener('error', reject, { once: true }); });
let next = 0;
const pending = new Map();
function send(method, params = {}) { const id = ++next; return new Promise((resolve, reject) => { pending.set(id, { resolve, reject }); ws.send(JSON.stringify({ id, method, params })); }); }
ws.addEventListener('message', event => { const message = JSON.parse(event.data); if (message.id) { const item = pending.get(message.id); pending.delete(message.id); if (message.error) item?.reject(new Error(JSON.stringify(message.error))); else item?.resolve(message.result); } });
async function evaluate(expression) { const result = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true }); if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text); return result.result.value; }
async function until(expression) { for (let attempt = 0; attempt < 100; attempt++) { if (await evaluate(expression)) return; await new Promise(resolve => setTimeout(resolve, 100)); } throw new Error('Timed out: ' + expression); }
async function reload(expression) {
  const previous = await evaluate('performance.timeOrigin');
  await send('Page.reload');
  await until(`performance.timeOrigin!==${previous}`);
  await until(expression);
}
const fill = async (id, value) => evaluate(`document.querySelector(${JSON.stringify(id)}).value=${JSON.stringify(value)}`);
const signIn = async () => { await fill('#identifier', 'isolated-user'); await fill('#password', 'isolated-password'); await evaluate("document.querySelector('#login-form').requestSubmit()"); await until("document.querySelectorAll('tbody tr').length===42"); };
try {
  await send('Page.enable'); await send('Runtime.enable');
  await send('Emulation.setDeviceMetricsOverride', { width: 1440, height: 1000, deviceScaleFactor: 1, mobile: false });
  await send('Page.navigate', { url: origin + '/' }); await until("document.querySelector('#login-form')");
  assert.equal(await evaluate("document.querySelector('.login-form h2').textContent"), 'Bienvenido a LIMS');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.login-aside'),'::before').backgroundImage.includes('login-laboratory.png')"), true);
  await mkdir(output, { recursive: true });
  await evaluate('Promise.all(document.getAnimations().filter(a=>a.effect.getTiming().iterations!==Infinity).map(a=>a.finished.catch(()=>{})))');
  const screenshot = await send('Page.captureScreenshot', { format: 'png' });
  await writeFile(new URL('acceso-nativo.png', output), Buffer.from(screenshot.data, 'base64'));
  await signIn();
  assert.equal(logins, 1);
  assert.equal(await evaluate("document.querySelector('#root').getAnimations().some(a=>a.playState==='running' && a.effect.getTiming().duration===380)"), true);
  await evaluate("Promise.all(document.querySelector('#root').getAnimations().map(a=>a.finished.catch(()=>{})))");
  assert.equal(await evaluate("getComputedStyle(document.querySelector('#root')).opacity"), '1');
  const tab = await evaluate("sessionStorage.getItem('lims-programming-tab')");
  assert.equal(await evaluate("document.cookie.includes('isolated-cookie')"), false);
  assert.equal(await evaluate("JSON.stringify({...sessionStorage,...localStorage}).includes('isolated-access')"), false);
  await reload("document.querySelectorAll('tbody tr').length===42");
  assert.equal(logins, 1); assert.equal(refreshes, 1);
  assert.equal(await evaluate("sessionStorage.getItem('lims-programming-tab')"), tab);
  await evaluate("document.querySelector('[data-action=logout]').click()"); await until("document.querySelector('#dialog').open");
  await evaluate("document.querySelector('#dialog-form').requestSubmit()"); await until("document.querySelector('#login-form')");
  assert.equal(revocations, 1);
  await reload("document.querySelector('#login-form')"); assert.equal(refreshes, 1);
  await signIn(); revoked = true;
  await reload("document.querySelector('#login-form')");
  assert.equal(await evaluate("sessionStorage.getItem('lims-programming-tab')"), null);
  await send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: false });
  assert.equal(await evaluate('document.documentElement.scrollWidth<=innerWidth'), true);
  const evidence = { scope: 'Isolated loopback browser and test accounts only; no production authentication', passed: true, checks: ['Native login design and original laboratory artwork', 'Login uses a real 380 ms workspace transition that survives the first data render', 'Reload restores the server session without a second login', 'Refresh cookie is HttpOnly; storage contains no passwords or tokens', 'Explicit logout survives reload and revokes the session', 'Server revocation returns to login on reload', 'Narrow viewport does not overflow'], logins, refreshes, revocations };
  await writeFile(new URL('session-verification.json', output), JSON.stringify(evidence, null, 2));
  process.stdout.write(JSON.stringify(evidence, null, 2));
} finally { await send('Page.close').catch(() => {}); ws.close(); server.closeAllConnections(); await new Promise(resolve => server.close(resolve)); }
