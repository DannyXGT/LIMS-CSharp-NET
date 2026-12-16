// Browser QA against explicit synthetic data. Uses the locally owned headless Edge CDP port.
import { mkdir, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
const output = fileURLToPath(new URL('../artifacts/daily-programming/browser/', import.meta.url));
await mkdir(output, { recursive: true });
const target = await (await fetch('http://127.0.0.1:9443/json/new?http://127.0.0.1:4173/', { method: 'PUT' })).json();
const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((resolve, reject) => { ws.addEventListener('open', resolve, { once: true }); ws.addEventListener('error', reject, { once: true }); });
let nextId = 0;
const waiting = new Map(), errors = [], checks = [];
ws.addEventListener('message', e => {
  const message = JSON.parse(e.data);
  if (message.id) { const pending = waiting.get(message.id); waiting.delete(message.id); if (message.error) pending?.reject(new Error(JSON.stringify(message.error))); else pending?.resolve(message.result); }
  if (message.method === 'Runtime.exceptionThrown') errors.push(message.params.exceptionDetails.text + ': ' + (message.params.exceptionDetails.exception?.description || ''));
});
function send(method, params = {}) {
  const id = ++nextId;
  return new Promise((resolve, reject) => { waiting.set(id, { resolve, reject }); ws.send(JSON.stringify({ id, method, params })); });
}
async function evaluate(expression) {
  const result = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
  return result.result.value;
}
async function until(expression) {
  for (let i = 0; i < 120; i++) { if (await evaluate(expression)) return; await new Promise(r => setTimeout(r, 100)); }
  throw new Error('Timed out: ' + expression);
}
async function shot(name) {
  await evaluate('Promise.all(document.getAnimations().filter(a=>a.effect.getTiming().iterations!==Infinity).map(a=>a.finished.catch(()=>{})))');
  const data = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
  await writeFile(output + name + '.png', Buffer.from(data.data, 'base64'));
}
async function click(selector) {
  assert.ok(await evaluate(`!!document.querySelector(${JSON.stringify(selector)})`), 'Missing ' + selector);
  await evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
  await evaluate("import('/motion.js').then(m=>m.waitForNavigation())");
  await evaluate('Promise.all(document.getAnimations().filter(a=>a.effect.getTiming().iterations!==Infinity).map(a=>a.finished.catch(()=>{})))');
}
async function fill(selector, value) { await evaluate(`{const e=document.querySelector(${JSON.stringify(selector)});e.value=${JSON.stringify(value)};e.dispatchEvent(new Event('input',{bubbles:true}));}`); }
async function key(key, code, modifiers = 0) {
  const windowsVirtualKeyCode = key === 'Enter' ? 13 : key === 'Escape' ? 27 : 75;
  await send('Input.dispatchKeyEvent', { type: 'keyDown', key, code, modifiers, windowsVirtualKeyCode, ...(key === 'Enter' ? { text: '\r' } : {}) });
  await send('Input.dispatchKeyEvent', { type: 'keyUp', key, code, modifiers, windowsVirtualKeyCode });
}
try {
  await send('Page.enable'); await send('Runtime.enable');
  // Inject test-only HTTP responses into this owned QA browser. The application
  // always follows its real login/API path and contains no demonstration mode.
  const initialFixtureScript = await send('Page.addScriptToEvaluateOnNewDocument', { source: `
    sessionStorage.removeItem('lims-programming-tab'); const actualFetch=window.fetch.bind(window); window.__qaRequests=[]; window.__assignmentDelay=0;
    window.fetch=async function(url,init={}) {
      if(!String(url).startsWith('/api/')) return actualFetch(url,init);
      window.__qaRequests.push({url,signal:init.signal});
      if(String(url).includes('/daily?') && !window.__initialReadHandled) {window.__initialReadHandled=true;await new Promise(resolve=>setTimeout(resolve,1200));}
      if(window.__assignmentDelay && ['/user-rules','/users','/assignment-tests'].some(path=>String(url).endsWith(path))) await new Promise(resolve=>setTimeout(resolve,window.__assignmentDelay));
      window.__fixture ||= (await import('/tests/fixtures/daily-api.js')).createDailyApiFixture(new Intl.DateTimeFormat('en-CA',{timeZone:'America/Guatemala',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date()));
      const body=init.body?JSON.parse(init.body):undefined;
      const value=String(url).endsWith('/auth/login')
        ? {accessToken:'isolated-qa-token',refreshToken:'isolated-qa-refresh',profile:window.__fixture.profile}
        : String(url).endsWith('/auth/logout') ? {} : await window.__fixture.request(String(url),{body});
      return new Response(JSON.stringify(value),{status:200,headers:{'Content-Type':'application/json'}});
    };
  ` });
  await send('Emulation.setDeviceMetricsOverride', { width: 1600, height: 1000, deviceScaleFactor: 1, mobile: false });
  await send('Page.navigate', { url: 'http://127.0.0.1:4173/' });
  await until("document.querySelector('#login-form')");
  await fill('#identifier', 'isolated-qa-user'); await fill('#password', 'isolated-qa-password');
  await evaluate("document.querySelector('#login-form').requestSubmit()");
  await until("document.querySelector('.loading-state')");
  assert.equal(await evaluate("document.querySelector('.loading-state').getAttribute('role')"), 'status');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.loading-orbit'),'::before').animationName"), 'saving-spin');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.skeleton'),'::after').animationName"), 'skeleton-sweep');
  await shot('carga-programacion');
  checks.push('Initial loading shows an accessible animated indicator and decorative skeletons without invented values');
  await until("document.querySelectorAll('tbody tr').length===42");
  assert.equal(await evaluate("document.documentElement.scrollWidth<=innerWidth"), true);
  checks.push('Desktop initial rendering and viewport bounds'); await shot('programacion-1600');
  await send('Emulation.setDeviceMetricsOverride', { width: 1536, height: 820, deviceScaleFactor: 1, mobile: false });
  const density = await evaluate(`(()=>{
    const viewport=document.querySelector('#table-scroll').getBoundingClientRect();
    const heading=document.querySelector('thead').getBoundingClientRect();
    return {visibleRows:[...document.querySelectorAll('tbody tr')].filter(row=>{const r=row.getBoundingClientRect();return r.top>=heading.bottom&&r.bottom<=viewport.bottom}).length,
      mainText:parseFloat(getComputedStyle(document.querySelector('.job-button')).fontSize),
      tableWidth:document.querySelector('.work-table').getBoundingClientRect().width,
      viewportWidth:viewport.width};
  })()`);
  assert.ok(density.visibleRows >= 8, JSON.stringify(density));
  assert.ok(density.mainText >= 13);
  assert.ok(density.tableWidth <= density.viewportWidth + 1);
  checks.push('1536 × 820 shows at least eight complete rows, readable primary text and a single full-width toolbar');
  await shot('programacion-1536');
  await send('Emulation.setDeviceMetricsOverride', { width: 1920, height: 1080, deviceScaleFactor: 1, mobile: false });
  await shot('programacion-1920');
  await send('Emulation.setDeviceMetricsOverride', { width: 1600, height: 1000, deviceScaleFactor: 1, mobile: false });
  await click('[data-view="team"]'); await until("document.querySelectorAll('.team-table tbody tr').length===6");
  await shot('equipo-1600'); checks.push('Team view with six explicit synthetic assignments');
  await click('[data-view="programming"]'); await until("document.querySelectorAll('tbody tr').length===42");
  // Each row exposes one next action; the two operational marks remain distinct.
  const nextRow = await evaluate("document.querySelector('[data-mark-action=Prepare]').dataset.mark");
  await click('[data-mark-action="Prepare"]:not(:disabled)');
  await until(`document.querySelector('[data-row="${nextRow}"] [data-mark-action="Complete"]')`);
  assert.equal(await evaluate(`document.querySelectorAll('[data-row="${nextRow}"] [data-mark]').length`), 1);
  checks.push('Preparation advances the row to one clear Complete action');
  await click('[data-state-filter="Overdue"]');
  await until("document.querySelector('#state')?.value==='Overdue' && document.querySelectorAll('tbody tr').length===11");
  assert.equal(await evaluate("[...document.querySelectorAll('tbody tr')].every(r=>r.querySelector('.due-warning'))"), true);
  await click('[data-state-filter=""]'); await until("document.querySelectorAll('tbody tr').length===42");
  checks.push('Summary shortcuts open the matching operational queue');
  await click('tr:has([data-mark-action="Prepare"]) [data-select]');
  assert.equal(await evaluate("document.querySelector('#select-page').indeterminate"), true);
  await click('tr:has([data-mark-action="Prepare"]) [data-select]:not(:checked)');
  assert.equal(await evaluate("document.querySelectorAll('[data-select]:checked').length"), 2);
  await click('[data-action="bulk-prepare"]'); await until("document.querySelector('#dialog').open");
  assert.equal(await evaluate("document.querySelectorAll('#dialog li').length"), 2);
  await shot('seleccion-1600');
  await click('[data-dialog-close]'); await click('[data-action="clear-selection"]');
  checks.push('Partial selection is visible and bulk preparation reviews the exact chosen trials');
  await click('.job-button'); await until("document.querySelector('.timeline-item')");
  assert.equal(await evaluate("document.querySelector('.layout').inert"), true);
  assert.equal(await evaluate("document.activeElement.id"), 'close-detail');
  await shot('detalle-1600');
  await fill('#comment', 'Nota pendiente de revisión');
  await click('.drawer-head [data-action="close-detail"]'); await until("document.querySelector('#dialog').open");
  await click('[data-dialog-close]');
  assert.equal(await evaluate("document.querySelector('#comment').value"), 'Nota pendiente de revisión');
  await fill('#comment', ''); await click('.drawer-head [data-action="close-detail"]');
  assert.equal(await evaluate("document.activeElement.classList.contains('job-button')"), true);
  checks.push('Work detail traps background interaction, preserves unsaved notes, and restores focus');
  await click('[data-state-filter="Completed"]'); await until("document.querySelectorAll('tbody tr').length===8");
  const correctedRow = await evaluate("document.querySelector('tbody tr').dataset.row");
  await click('.job-button'); await until("document.querySelector('.timeline-item')");
  await click('.correction-menu summary'); await click('[data-mark-action="UndoComplete"]');
  await until("document.querySelector('#dialog').open");
  assert.equal(await evaluate("document.querySelector('#mark-reason').required"), true);
  await fill('#mark-reason', 'Corrección sintética para verificar trazabilidad');
  await evaluate("document.querySelector('#dialog-form').requestSubmit()");
  await until("!document.querySelector('#dialog').open && document.querySelectorAll('tbody tr').length===7");
  assert.equal(await evaluate("!!document.querySelector('.drawer')"), false);
  await click('[data-state-filter=""]'); await until("document.querySelectorAll('tbody tr').length===42");
  await click(`[data-row="${correctedRow}"] .job-button`);
  await until("document.querySelector('.timeline')?.textContent.includes('Corrección sintética')");
  assert.equal(await evaluate("document.querySelector('.detail-status .work-state').textContent.trim()"), 'Preparada');
  checks.push('Corrections require a reason and retain an audited event');
  await click('.drawer-head [data-action="close-detail"]');
  await click('[data-state-filter=""]'); await until("document.querySelectorAll('tbody tr').length===42");
  await send('Emulation.setDeviceMetricsOverride', { width: 1366, height: 768, deviceScaleFactor: 1, mobile: false });
  await shot('programacion-1366');
  const compactHeight = await evaluate("document.querySelector('tbody tr').getBoundingClientRect().height");
  await click('[data-action="density"]');
  assert.ok(await evaluate("document.querySelector('tbody tr').getBoundingClientRect().height") > compactHeight);
  await click('[data-action="density"]');
  checks.push('Work-row density switches between compact and comfortable');
  await evaluate("window.__assignmentDelay=1800;window.__qaRequests=[];window.__navStarted=performance.now();document.querySelector('[data-view=assignments]').click()");
  await until("document.querySelector('.view-assignments')");
  await evaluate("import('/motion.js').then(m=>m.waitForNavigation())");
  assert.ok(await evaluate("performance.now()-window.__navStarted<1100"));
  assert.equal(await evaluate("document.querySelector('.view-assignments').getAttribute('aria-busy')"), 'true');
  assert.equal(await evaluate("!!document.querySelector('.loading-assignments')"), true);
  assert.equal(await evaluate("window.__qaRequests.some(r=>r.url.includes('/daily?'))"), false);
  assert.equal(await evaluate("window.__qaRequests.length"), 3);
  await shot('carga-asignaciones');
  await click('[data-view="programming"]');
  assert.equal(await evaluate("window.__qaRequests.filter(r=>['/user-rules','/users','/assignment-tests'].some(path=>r.url.endsWith(path))).every(r=>r.signal.aborted)"), true);
  await evaluate("window.__assignmentDelay=0");
  await click('[data-view="assignments"]'); await until("document.querySelectorAll('.assignment-user').length===6");
  checks.push('Assignments opens before delayed responses, skips daily synchronization and aborts requests when leaving');
  await shot('asignaciones-1366');
  await click('[data-assignment-user="2"]');
  assert.equal(await evaluate("document.querySelector('.assigned-user-heading h2').textContent"), 'Diego Morales');
  assert.equal(await evaluate("document.querySelectorAll('[data-assignment-rule]').length"), 2);
  await click('[data-action="show-available"]'); await until("document.querySelectorAll('[data-add-test]').length===6");
  await shot('pruebas-disponibles-1366');
  await click('[data-add-test="CROCKING"]'); await until("document.querySelector('#dialog').open");
  assert.equal(await evaluate("!document.querySelector('#rule-category') && document.querySelector('#rule-reason').required"), true);
  assert.ok(await evaluate("document.querySelector('.assignment-confirm').textContent.includes('Diego Morales')"));
  await fill('#rule-reason', 'Asignación sintética confirmada para Diego');
  await shot('agregar-prueba-1366');
  await evaluate("document.querySelector('#dialog-form').requestSubmit()");
  await until("!document.querySelector('#dialog').open");
  await click('[data-assignment-tab="assigned"]');
  assert.equal(await evaluate("document.querySelectorAll('[data-assignment-rule]').length"), 3);
  const ruleId = await evaluate("[...document.querySelectorAll('[data-assignment-rule]')].find(c=>c.querySelector('h3').textContent==='CROCKING').dataset.assignmentRule");
  await click(`[data-toggle-rule="${ruleId}"]`); await until("document.querySelector('#dialog').open");
  assert.ok(await evaluate("document.querySelector('#dialog-title').textContent.includes('Diego Morales')"));
  await fill('#rule-change-reason', 'Retiro sintético con historial');
  await evaluate("document.querySelector('#dialog-form').requestSubmit()");
  await until("!document.querySelector('#dialog').open && document.querySelectorAll('[data-assignment-rule]').length===2");
  await click('[data-action="show-available"]'); await click('[data-add-test="CROCKING"]');
  await fill('#rule-reason', 'Restauración sintética de la misma asignación');
  await evaluate("document.querySelector('#dialog-form').requestSubmit()"); await until("!document.querySelector('#dialog').open");
  await click('[data-assignment-tab="assigned"]');
  assert.ok(await evaluate(`!!document.querySelector('[data-assignment-rule="${ruleId}"]')`));
  await click('[data-assignment-user="1"]');
  assert.equal(await evaluate("document.querySelectorAll('[data-assignment-rule]').length"), 2);
  await fill('#assignment-search', 'Diego');
  assert.equal(await evaluate("document.querySelectorAll('.assignment-user').length"), 1);
  await fill('#assignment-search', '');
  checks.push('Administrator assigns, removes and restores tests per user without changing another user or replacing the assignment identity');
  await click('[data-view="history"]'); await until("document.querySelectorAll('.timeline-item').length>0");
  await shot('actividad-1366');
  await click('[data-view="programming"]'); await until("document.querySelectorAll('tbody tr').length===42");
  assert.equal(await evaluate("!!document.querySelector('[data-action=publish]')"), false);
  assert.equal(await evaluate("document.querySelectorAll('.repeat-badge').length"), 2);
  checks.push('Automatic queue has no review/publication control and labels repeat executions');
  await send('Page.navigate', { url: 'http://127.0.0.1:4173/' });
  await until("document.querySelector('#login-form')"); await shot('acceso-1366');
  // From here, exercise the real HTTP client using a browser-only in-memory API fixture.
  await send('Page.removeScriptToEvaluateOnNewDocument', { identifier: initialFixtureScript.identifier });
  await send('Page.addScriptToEvaluateOnNewDocument', { source: `
    sessionStorage.removeItem('lims-programming-tab'); const realFetch=window.fetch.bind(window);
    window.__requests=[]; window.__failReads=false; window.__failAfterWrite=false; window.__readDelay=0;
    window.fetch=async function(url,init={}) {
      if(!String(url).startsWith('/api/')) return realFetch(url,init);
      window.__fixture ||= (await import('/tests/fixtures/daily-api.js')).createDailyApiFixture(new Intl.DateTimeFormat('en-CA',{timeZone:'America/Guatemala',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date()));
      const body=init.body?JSON.parse(init.body):undefined;
      window.__requests.push({url,body,method:init.method});
      if(window.__readDelay && !body) await new Promise(resolve=>setTimeout(resolve,window.__readDelay));
      let result;
      if(String(url).endsWith('/auth/login')) result={accessToken:'synthetic-ui-test-token',refreshToken:'synthetic-ui-test-refresh',profile:{...window.__fixture.profile,role:'Analista',department:'Laboratorio Físico'}};
      else if(String(url).endsWith('/auth/logout')) result={};
      else {
        if(window.__failReads && !init.body) throw new TypeError('Synthetic read failure');
        result=await window.__fixture.request(String(url),{body});
        if(window.__failAfterWrite && String(url).endsWith('/marks')) {window.__failAfterWrite=false;throw new TypeError('Synthetic lost response after persistence');}
      }
      return new Response(JSON.stringify(result),{status:200,headers:{'Content-Type':'application/json'}});
    };
  ` });
  await send('Page.reload'); await until("Array.isArray(window.__requests) && document.querySelector('#login-form')");
  await fill('#identifier', 'synthetic-ui-user'); await fill('#password', 'synthetic-ui-password');
  await evaluate("document.querySelector('#login-form').requestSubmit()");
  await until("document.querySelectorAll('tbody tr').length===42");
  assert.equal(await evaluate("!!document.querySelector('[data-view=assignments]')"), false);
  checks.push('Assignment administration stays hidden for a non-administrator even with a management permission');
  assert.equal(await evaluate("getComputedStyle(document.documentElement).getPropertyValue('--lims-accent-color').trim()"), '#176fc1ff');
  assert.equal(await evaluate("document.querySelector('.brand-logo').naturalWidth>0"), true);
  checks.push('The native LIMS theme and logo load in the web module');
  // A slow response must leave the new view visible and the navigation usable.
  await evaluate("window.__readDelay=1800;window.__navStarted=performance.now();document.querySelector('[data-view=team]').click()");
  await until("document.querySelector('.view-team')");
  await evaluate("import('/motion.js').then(m=>m.waitForNavigation())");
  assert.ok(await evaluate("performance.now()-window.__navStarted<1100"));
  assert.equal(await evaluate("document.querySelector('.work-card').getAttribute('aria-busy')"), 'true');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.work-card'),'::before').animationName"), 'loading-travel');
  await until("document.querySelector('.work-card').getAttribute('aria-busy')!=='true'");
  const nativeTransition = await evaluate("!!document.startViewTransition");
  await evaluate("window.__nativeViewTransition=document.startViewTransition;document.startViewTransition=undefined;window.__navStarted=performance.now();document.querySelector('[data-view=programming]').click()");
  await until("document.querySelector('.view-programming')");
  await evaluate("import('/motion.js').then(m=>m.waitForNavigation())");
  assert.ok(await evaluate("performance.now()-window.__navStarted<1100"));
  assert.equal(await evaluate("document.querySelector('.work-card').getAttribute('aria-busy')"), 'true');
  assert.equal(await evaluate("parseFloat(getComputedStyle(document.querySelector('.work-card')).opacity)"), 1);
  await until("document.querySelector('.work-card').getAttribute('aria-busy')!=='true'");
  await evaluate("document.startViewTransition=window.__nativeViewTransition;window.__readDelay=0");
  assert.equal(nativeTransition, true);
  checks.push('Native and fallback transitions finish independently of slow network requests and keep the destination visible');
  const rowsBeforeFailure = await evaluate("document.querySelectorAll('tbody tr').length");
  await evaluate('window.__failReads=true'); await click('[data-action="refresh"]');
  await until("document.querySelector('.notice.error')");
  assert.equal(await evaluate("document.querySelectorAll('tbody tr').length"), rowsBeforeFailure);
  assert.equal(await evaluate("document.querySelectorAll('[data-mark]:not(:disabled)').length"), 0);
  checks.push('Refresh failure preserves existing rows and disables writes'); await shot('error-con-datos-conservados');
  await evaluate('window.__failReads=false'); await click('.notice [data-action="refresh"]');
  await until("!document.querySelector('.notice.error')");
  await evaluate('window.__failAfterWrite=true'); await click('[data-mark-action="Prepare"]:not(:disabled)');
  await until("document.querySelector('[data-action=retry]')");
  const firstRequest = await evaluate("window.__requests.filter(r=>r.url.endsWith('/marks')).at(-1).body.requestId");
  await click('[data-action="retry"]'); await until("!document.querySelector('[data-action=retry]')");
  assert.equal(await evaluate("window.__requests.filter(r=>r.url.endsWith('/marks')).at(-1).body.requestId"), firstRequest);
  checks.push('Lost mutation response retries the same persisted request identity');
  await click('.job-button'); await until("document.querySelector('.timeline-item')");
  await fill('#comment', '<img src=x onerror="window.__xss=true"> Synthetic note');
  await evaluate("document.querySelector('#comment-form').requestSubmit()");
  await until("document.querySelector('.timeline')?.textContent.includes('Synthetic note')");
  assert.equal(await evaluate("!!window.__xss || !!document.querySelector('.timeline img')"), false);
  checks.push('Notes render untrusted text safely and remain in history');
  await click('.drawer-head [data-action="close-detail"]');
  await fill('#search', 'NO-SYNTHETIC-MATCH'); await until("document.querySelector('.empty-state h3')?.textContent==='Sin pruebas en esta vista'");
  assert.ok(await evaluate("Number(document.querySelector('.stat-value').textContent.trim())>0"));
  checks.push('Empty search leaves authoritative full-scope metrics intact');
  await click('[data-action="clear-filters"]'); await until("document.querySelectorAll('tbody tr').length===42");
  assert.equal(await evaluate("!!document.querySelector('[data-category],.badge.color,.badge.group') || document.body.innerText.includes('Por grupo') || document.body.innerText.includes('Agregar del LIMS')"), false);
  assert.equal(await evaluate("window.__requests.some(r=>r.url.includes('Category='))"), false);
  checks.push('The workspace has no legacy spreadsheet categories or category query filter');
  // Exercise actual keyboard events, including a reopen during the closing timeline.
  for (let cycle = 0; cycle < 4; cycle++) {
    await key('k', 'KeyK', 2);
    await until("document.querySelector('#dialog').open && document.activeElement.id==='quick-search'");
    await key('k', 'KeyK', 2);
    await until("!document.querySelector('#dialog').open");
  }
  await key('k', 'KeyK', 2);
  await key('k', 'KeyK', 2);
  await key('k', 'KeyK', 2);
  await evaluate("Promise.all(document.querySelector('#dialog').getAnimations().map(a=>a.finished.catch(()=>{})))");
  assert.equal(await evaluate("document.querySelector('#dialog').open"), true);
  await key('Escape', 'Escape'); await until("!document.querySelector('#dialog').open");
  await key('k', 'KeyK', 2); await click('.dialog-header [data-dialog-close]');
  await until("!document.querySelector('#dialog').open");
  await key('k', 'KeyK', 2);
  await send('Input.dispatchMouseEvent', { type: 'mousePressed', x: 8, y: 8, button: 'left', clickCount: 1 });
  await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: 8, y: 8, button: 'left', clickCount: 1 });
  await until("!document.querySelector('#dialog').open");
  checks.push('Quick search repeatedly toggles with Ctrl+K, survives rapid reopening and closes with Escape, X and backdrop');
  await click('[data-view="team"]');
  await key('k', 'KeyK', 2); await fill('#quick-search', 'CROCKING');
  await shot('busqueda-rapida');
  await key('Enter', 'Enter');
  await until("!document.querySelector('#dialog').open && document.querySelectorAll('tbody tr').length>0 && document.querySelector('#search')?.value==='CROCKING'");
  assert.equal(await evaluate("[...document.querySelectorAll('tbody tr')].every(row=>row.innerText.includes('CROCKING'))"), true);
  await key('k', 'KeyK', 2); await fill('#quick-search', 'CANCELLED-SEARCH');
  await key('Escape', 'Escape'); await until("!document.querySelector('#dialog').open");
  assert.equal(await evaluate("document.querySelector('#search').value"), 'CROCKING');
  await click('[data-action="clear-filters"]'); await until("document.querySelectorAll('tbody tr').length===42");
  checks.push('Quick search works from another tab, submits a real filter with Enter and preserves it when cancelled');
  await evaluate("window.__readDelay=900;document.querySelector('.refresh-button').click()");
  assert.equal(await evaluate("document.querySelector('.layout').dataset.manualRefresh"), 'true');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.refresh-button .icon')).animationName"), 'saving-spin');
  assert.equal(await evaluate("document.querySelector('.refresh-button').disabled"), true);
  await shot('actualizacion-manual');
  await until("document.querySelector('.layout').dataset.manualRefresh==='false'");
  await evaluate('window.__readDelay=0');
  assert.equal(await evaluate("getComputedStyle(document.querySelector('.refresh-button .icon')).animationName"), 'none');
  checks.push('Manual refresh spins while fetching, prevents duplicate clicks and stops when complete');
  // Reproduce the screenshot: empty assigned queue with a long real-shaped catalog notice.
  await evaluate(`window.__originalRequest=window.__fixture.request;
    window.__fixture.request=async function(url,options){const result=await window.__originalRequest(url,options);
      return String(url).includes('/daily?')?{...result,items:[],total:0,unassigned:80,unassignedTests:Array.from({length:80},(_,i)=>'ISOLATED TEST '+i+' LONG TEST NAME')}:result;};
    document.querySelector('.refresh-button').click();`);
  await until("document.querySelector('.unassigned-details') && document.querySelector('.empty-state') && document.querySelector('.layout').dataset.manualRefresh==='false'");
  for (const width of [1920,1366]) {
    await send('Emulation.setDeviceMetricsOverride', { width, height: 1000, deviceScaleFactor: 1, mobile: false });
    const bounds = await evaluate(`(()=>{const card=document.querySelector('.work-card').getBoundingClientRect(),empty=document.querySelector('.empty-state').getBoundingClientRect(),notice=document.querySelector('.queue-notice').getBoundingClientRect(),toolbar=document.querySelector('.toolbar').getBoundingClientRect();return {card:card.width,empty:empty.width,notice:notice.width,noticeHeight:notice.height,toolbar:toolbar.width,overflow:document.documentElement.scrollWidth>innerWidth};})()`);
    assert.ok(bounds.empty>bounds.card-4 && bounds.notice>bounds.card-4, JSON.stringify(bounds));
    assert.ok(bounds.toolbar>bounds.card*.6 && bounds.noticeHeight<100 && !bounds.overflow, JSON.stringify(bounds));
  }
  await shot('cola-vacia-aviso-compacto');
  await click('.unassigned-details summary');
  assert.ok(await evaluate("document.querySelector('.unassigned-list').getBoundingClientRect().height<=120"));
  await click('.refresh-button');
  assert.equal(await evaluate("document.querySelector('.unassigned-details').open"), true);
  await shot('aviso-pruebas-desplegado');
  await evaluate('window.__fixture.request=window.__originalRequest'); await click('.refresh-button');
  await until("document.querySelectorAll('tbody tr').length===42");
  checks.push('Empty queue and long unassigned-test notice retain full-width layout at 1920 and 1366; disclosure stays bounded and survives refresh');
  // Capture themes after a fresh login to the isolated HTTP fixture, without prior failure notifications.
  await send('Page.navigate', { url: 'http://127.0.0.1:4173/' });
  await until("document.querySelector('#login-form')");
  await fill('#identifier', 'isolated-qa-user'); await fill('#password', 'isolated-qa-password');
  await evaluate("document.querySelector('#login-form').requestSubmit()");
  await until("document.querySelectorAll('tbody tr').length===42");
  await click('[data-action="theme"]'); await shot('programacion-oscuro-1366');
  await click('[data-action="theme"]');
  await send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-reduced-motion', value: 'reduce' }] });
  await click('.job-button'); await until("document.querySelector('.drawer')");
  assert.equal(await evaluate("document.querySelector('.drawer').getAnimations().length"), 0);
  await click('.drawer-head [data-action="close-detail"]');
  await send('Emulation.setEmulatedMedia', { features: [] });
  await evaluate("document.querySelector('.job-button').click()");
  assert.ok(await evaluate("document.querySelector('.drawer').getAnimations().some(a=>a.effect.getTiming().duration===300)"));
  await until("document.querySelector('.timeline-item')");
  await click('.drawer-head [data-action="close-detail"]');
  checks.push('Drawer uses a real 300 ms timeline and respects reduced-motion preferences');
  await send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: false });
  assert.equal(await evaluate('document.documentElement.scrollWidth<=innerWidth'), true); await shot('adaptacion-390');
  checks.push('Narrow viewport keeps horizontal overflow inside the work table');
  assert.deepEqual(errors, []);
  await writeFile(output + 'verification.json', JSON.stringify({ evidence: 'Isolated synthetic browser QA; no production data or API contacted', checks, errors }, null, 2));
  process.stdout.write(JSON.stringify({ passed: checks.length, checks, evidenceDirectory: output }, null, 2));
} finally { ws.close(); }
