// Local corrected assets in an owned browser at the existing internal origin.
// The only live API call is an anonymous GET expected to return 401. No login,
// authenticated data, server files or database records are changed.
import assert from 'node:assert/strict';
import { readFile, mkdir, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const origin = 'http://10.226.248.191:8080';
const source = new URL('../Frontend/Lims.Programming.Web/', import.meta.url);
const output = new URL('../artifacts/daily-programming/browser/', import.meta.url);
const target = await (await fetch('http://127.0.0.1:9443/json/new?about:blank', { method: 'PUT' })).json();
const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((resolve, reject) => { ws.addEventListener('open', resolve, { once: true }); ws.addEventListener('error', reject, { once: true }); });
let sequence = 0;
const waiting = new Map(), requests = [], errors = [], networkErrors = [];
function send(method, params = {}) {
  const id = ++sequence;
  return new Promise((resolve, reject) => { waiting.set(id, { resolve, reject }); ws.send(JSON.stringify({ id, method, params })); });
}
async function evaluate(expression) {
  const result = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
  return result.result.value;
}
const allowedFiles = new Set(['index.html', 'config.js', 'access.js', 'login-laboratory.png', 'favicon.svg', 'lims-theme.css', 'styles.css', 'icons.js', 'api.js', 'app.js', 'views.js', 'motion.js', 'sw.js']);
ws.addEventListener('message', async event => {
  const message = JSON.parse(event.data);
  if (message.id) {
    const pending = waiting.get(message.id); waiting.delete(message.id);
    if (message.error) pending?.reject(new Error(JSON.stringify(message.error))); else pending?.resolve(message.result);
  }
  if (message.method === 'Network.requestWillBeSent') requests.push(message.params.request.url);
  if (message.method === 'Network.loadingFailed') networkErrors.push(message.params);
  if (message.method === 'Runtime.exceptionThrown') errors.push(message.params.exceptionDetails.text);
  if (message.method === 'Fetch.requestPaused') {
    const { requestId, request } = message.params;
    try {
      const file = new URL(request.url).pathname.slice('/programacion/'.length);
      // Use the real top-level response so the browser records its LAN address
      // space. Fulfilling that document locally would fabricate a public origin
      // and make Chromium's Local Network Access policy reject the live API.
      if (file === 'index.html') { await send('Fetch.continueRequest', { requestId }); return; }
      if (!allowedFiles.has(file)) { await send('Fetch.fulfillRequest', { requestId, responseCode: 404, body: '' }); return; }
      const bytes = await readFile(new URL(file, source));
      const type = file.endsWith('.js') ? 'text/javascript' : file.endsWith('.css') ? 'text/css' : file.endsWith('.png') ? 'image/png' : file.endsWith('.svg') ? 'image/svg+xml' : 'text/html';
      await send('Fetch.fulfillRequest', { requestId, responseCode: 200, body: bytes.toString('base64'), responseHeaders: [
        { name: 'Content-Type', value: type + '; charset=utf-8' }, { name: 'Cache-Control', value: 'no-store' },
        { name: 'Content-Security-Policy', value: "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; object-src 'none'" }
      ] });
    } catch (error) { errors.push(error.message); await send('Fetch.failRequest', { requestId, errorReason: 'Failed' }); }
  }
});
try {
  await send('Page.enable'); await send('Runtime.enable'); await send('Network.enable');
  await send('Fetch.enable', { patterns: [{ urlPattern: origin + '/programacion/*', requestStage: 'Request' }] });
  await send('Page.navigate', { url: origin + '/programacion/index.html?demo=1' });
  let ready = false;
  for (let attempt = 0; attempt < 100; attempt++) {
    ready = await evaluate("!!document.querySelector('#login-form')");
    if (ready) break;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  assert.equal(ready, true, 'The old demo URL must open the real login');
  const result = await evaluate(`(async () => {
    const {LimsApi,createRequestId}=await import('./api.js');
    let status, apiError;
    try {await new LimsApi({},()=>{}).request('/api/planning/daily?Day=2026-12-16');}
    catch(error) {status=error.status;apiError=error.message;}
    return {origin:location.origin,query:location.search,secure:window.isSecureContext,
      randomUUID:typeof crypto.randomUUID,requestId:createRequestId(),status,apiError,
      login:!!document.querySelector('#login-form'),rows:document.querySelectorAll('tbody tr').length};
  })()`);
  assert.equal(result.origin, origin); assert.equal(result.secure, false);
  assert.equal(result.query, ''); assert.equal(result.login, true); assert.equal(result.rows, 0);
  assert.equal(result.randomUUID, 'undefined');
  assert.match(result.requestId, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
  assert.equal(result.status, 401, 'The real API must still require existing LIMS authentication: ' + JSON.stringify({result,networkErrors}));
  assert.equal(requests.some(url => /demo\.js|fixtures|auth\/login/.test(url)), false);
  assert.deepEqual(errors, []);
  await mkdir(output, { recursive: true });
  const evidence = { scope: 'Local corrected assets injected in owned Edge at internal HTTP origin; one live anonymous GET; no authenticated access or deployment', ...result, requests, errors };
  await writeFile(new URL('real-entry.json', output), JSON.stringify(evidence, null, 2));
  process.stdout.write(JSON.stringify({ passed: true, ...result, evidence: fileURLToPath(new URL('real-entry.json', output)) }, null, 2));
} finally { await send('Page.close').catch(() => {}); ws.close(); }
