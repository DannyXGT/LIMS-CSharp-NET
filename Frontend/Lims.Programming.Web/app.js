import { LimsApi, ApiError, createRequestId } from './api.js';
import { shell, loginView, restoringView, esc, date, number, actionName } from './views.js';
import { icon } from './icons.js';
import { canAccessProgramming, isPhysicalDepartment, physicalAssignmentUsers } from './access.js';
import { animateWorkspace, resetWorkspaceMotion, transitionSession, transitionContent, showDialog, dismissDrawer, dismissDialog } from './motion.js';

const root = document.querySelector('#root');
const dialog = document.querySelector('#dialog');
const base = '/api/planning/daily';
const params = new URLSearchParams(location.search);
// Retire saved demo links. All operational entry points use the real LIMS API.
if (params.has('demo')) {
  params.delete('demo');
  history.replaceState(null, '', `${location.pathname}${params.size ? '?' + params : ''}${location.hash}`);
}
const parts = new Intl.DateTimeFormat('en-CA', { year: 'numeric', month: '2-digit', day: '2-digit', timeZone: 'America/Guatemala' }).formatToParts(new Date());
const today = ['year', 'month', 'day'].map(key => parts.find(p => p.type === key).value).join('-');
const state = {
  profile: null, view: 'programming', day: today,
  filters: { technicianId: '', state: '', search: '' }, page: 1,
  data: null, dataKey: '', selected: new Set(), detail: null, detailEvents: null, detailOutOfView: false, draft: '',
  events: null, rules: null, users: null, loading: false, manualRefreshing: false, slowLoading: false, busy: false, stale: false,
  error: '', pending: null, canManage: false, canSupervise: false, canMark: false, isAdministrator: false,
  assignmentUserId: null, assignmentSearch: '', assignmentTestSearch: '', assignmentTab: 'assigned', assignmentTests: []
};
let epoch = 0, sequence = 0, activeQuery, searchTimer, pollTimer, slowTimer, api, renderedKey = '', dialogOrigin, queryInFlight = false;
const has = permission => state.profile?.role === 'Administrador' || state.profile?.permissions?.includes(permission);
const key = () => JSON.stringify([state.day, state.filters, state.page]);
const requestId = createRequestId;

try {
  // Retire only the worker shipped by the former scheduling HTML, before authenticating.
  if ('serviceWorker' in navigator) {
    const registrations = await navigator.serviceWorker.getRegistrations();
    let retired = false;
    for (const registration of registrations) {
      const worker = registration.active || registration.waiting || registration.installing;
      if (worker && new URL(worker.scriptURL).pathname === new URL('./sw.js', location.href).pathname) {
        await registration.unregister(); retired = true;
      }
    }
    if (retired && 'caches' in window) for (const name of await caches.keys()) if (/^prog-v\d+$/.test(name)) await caches.delete(name);
    if (retired && navigator.serviceWorker.controller && !sessionStorage.getItem('lims-programming-worker-retired')) {
      sessionStorage.setItem('lims-programming-worker-retired', '1'); location.reload();
      await new Promise(() => {});
    }
  }
  api = new LimsApi(window.LIMS_PROGRAMMING_CONFIG || {}, () => logoutLocally('Tu sesión terminó. Vuelve a ingresar.'));
  try {
    document.documentElement.dataset.theme = localStorage.getItem('lims-programming-theme') || 'light';
    document.documentElement.dataset.density = localStorage.getItem('lims-programming-density') || 'compact';
  } catch { /* Presentation preferences are optional. */ }
  root.innerHTML = restoringView();
  const profile = await api.restore();
  if (profile) void transitionSession(root, () => start(profile)).catch(error => logoutLocally(error.message)); else showLogin();
} catch (e) {
  root.innerHTML = `<main class="boot" id="main"><div class="brand-mark">L</div><h1>Programación no disponible</h1><p>${esc(e.message)}</p><button class="btn" type="button" data-action="reload">Volver a intentar</button></main>`;
}

function showLogin(error = '') {
  root.innerHTML = loginView(error);
  document.querySelector('#identifier')?.focus();
}
function updateLoginDomain() {
  const domain = document.querySelector('#login-domain');
  if (domain) domain.hidden = document.querySelector('#identifier')?.value.includes('@');
}
function start(profile) {
  if (!canAccessProgramming(profile)) {
    logoutLocally(isPhysicalDepartment(profile?.department)
      ? 'Tu cuenta no tiene permiso de consulta. Solicita acceso al administrador del LIMS.'
      : 'Programación física está disponible para el departamento Laboratorio Físico y los administradores del LIMS.');
    return;
  }
  state.profile = profile;
  resetWorkspaceMotion();
  state.isAdministrator = profile.role === 'Administrador';
  state.canManage = has('planning.daily.manage');
  state.canSupervise = state.canManage || has('planning.daily.supervise');
  state.canMark = has('planning.daily.mark');
  render(); load();
  clearInterval(pollTimer);
  pollTimer = setInterval(() => {
    if (!document.hidden && state.profile && !state.busy && !state.pending && state.view !== 'assignments') load({ silent: true });
  }, 2000);
}
document.addEventListener('visibilitychange', () => {
  if (!document.hidden && state.profile && state.view !== 'assignments') load({ silent: true });
});
window.addEventListener('focus', () => {
  if (state.profile && state.view !== 'assignments') load({ silent: true });
});
function logoutLocally(message = '') {
  epoch++; activeQuery?.abort(); clearInterval(pollTimer); clearTimeout(searchTimer); clearTimeout(slowTimer);
  state.profile = null; state.data = null; state.detail = null; state.selected.clear(); state.pending = null;
  state.rules = null; state.users = null; state.events = null; state.draft = '';
  state.assignmentUserId = null; state.assignmentTests = []; state.assignmentSearch = ''; state.assignmentTestSearch = ''; state.assignmentTab = 'assigned';
  state.view = 'programming'; state.dataKey = ''; state.page = 1; state.teamOptions = null;
  state.filters = { technicianId: '', state: '', search: '' };
  state.error = ''; state.busy = false; state.loading = false; state.manualRefreshing = false; state.slowLoading = false; state.stale = false; queryInFlight = false;
  dialog.close(); showLogin(message);
}
function render() {
  if (!state.profile) return;
  const focus = document.activeElement;
  const id = focus?.id;
  const focusAttribute = !id && ['data-view', 'data-state-filter', 'data-action'].find(name => focus?.hasAttribute(name));
  const focusSelector = focusAttribute ? `button[${focusAttribute}="${CSS.escape(focus.getAttribute(focusAttribute))}"]` : null;
  const selectedRow = focus?.dataset.select;
  const selection = focus?.selectionStart;
  const tableScroll = document.querySelector('#table-scroll')?.scrollTop;
  const drawerScroll = document.querySelector('.drawer-content')?.scrollTop;
  const usersScroll = document.querySelector('.user-assignment-list')?.scrollTop;
  const assignmentsScroll = document.querySelector('.assignment-grid-scroll')?.scrollTop;
  const correctionOpen = document.querySelector('.correction-menu')?.open;
  const unassignedOpen = document.querySelector('.unassigned-details')?.open;
  root.innerHTML = shell({ ...state, data: state.dataKey === key() ? state.data : null });
  document.querySelector('.layout').inert = !!state.detail;
  if (correctionOpen && document.querySelector('.correction-menu')) document.querySelector('.correction-menu').open = true;
  if (unassignedOpen && document.querySelector('.unassigned-details')) document.querySelector('.unassigned-details').open = true;
  if (id) {
    const next = document.getElementById(id);
    if (next && !next.disabled) {
      next.focus({ preventScroll: true });
      if (typeof selection === 'number' && ['search', 'comment', 'rule-test', 'rule-reason', 'assignment-search', 'assignment-test-search'].includes(id)) next.setSelectionRange(selection, selection);
    }
  }
  if (selectedRow) document.querySelector(`[data-select="${CSS.escape(selectedRow)}"]`)?.focus({ preventScroll: true });
  if (focusSelector) {
    const next = document.querySelector(focusSelector);
    if (next && !next.disabled) next.focus({ preventScroll: true });
  }
  if (tableScroll !== undefined && document.querySelector('#table-scroll')) document.querySelector('#table-scroll').scrollTop = renderedKey === key() ? tableScroll : 0;
  renderedKey = key();
  const selectPage = document.querySelector('#select-page');
  if (selectPage && state.data) {
    const selectable = state.data.items.filter(r => r.canMark);
    selectPage.indeterminate = selectable.some(r => state.selected.has(r.id)) && !selectable.every(r => state.selected.has(r.id));
  }
  if (drawerScroll !== undefined && document.querySelector('.drawer-content')) document.querySelector('.drawer-content').scrollTop = drawerScroll;
  if (usersScroll !== undefined && document.querySelector('.user-assignment-list')) document.querySelector('.user-assignment-list').scrollTop = usersScroll;
  if (assignmentsScroll !== undefined && document.querySelector('.assignment-grid-scroll')) document.querySelector('.assignment-grid-scroll').scrollTop = assignmentsScroll;
  animateWorkspace({ ...state, data: state.dataKey === key() ? state.data : null }, key());
}
async function load({ silent = false, manual = false } = {}) {
  if (!state.profile || state.busy || state.pending || (silent && queryInFlight)) return;
  queryInFlight = true;
  activeQuery?.abort(); activeQuery = new AbortController();
  const seq = ++sequence, currentEpoch = epoch, queryKey = key(), view = state.view;
  const signal = activeQuery.signal;
  const feedbackUntil = manual ? performance.now() + 500 : 0;
  clearTimeout(slowTimer);
  if (!silent) {
    state.loading = true; state.manualRefreshing = manual; state.slowLoading = false; render();
    slowTimer = setTimeout(() => {
      if (seq === sequence && currentEpoch === epoch && state.loading) { state.slowLoading = true; render(); }
    }, 5000);
  }
  try {
    if (view === 'assignments') {
      if (!state.isAdministrator) throw new Error('Las asignaciones solo pueden ser administradas por un administrador del LIMS.');
      // Assignment administration does not need to synchronize the daily queue.
      const [rules, users, tests] = await Promise.all([api.request(`${base}/user-rules`, { signal }), api.request(`${base}/users`, { signal }), api.request(`${base}/assignment-tests`, { signal })]);
      if (seq !== sequence || currentEpoch !== epoch || !state.profile) return;
      const physicalUsers = physicalAssignmentUsers(users);
      state.rules = rules; state.users = physicalUsers; state.assignmentTests = tests;
      if (!physicalUsers.some(u => u.id === state.assignmentUserId)) state.assignmentUserId = physicalUsers[0]?.id || null;
      state.stale = false; state.error = ''; state.correlationId = null;
      return;
    }
    const q = new URLSearchParams({ Day: state.day, Page: String(state.page), PageSize: '50', Search: state.filters.search, State: state.filters.state });
    if (state.filters.technicianId) q.set('TechnicianId', state.filters.technicianId);
    const data = await api.request(`${base}?${q}`, { signal });
    if (seq !== sequence || currentEpoch !== epoch || !state.profile) return;
    state.data = data; state.dataKey = queryKey; state.stale = false; state.error = ''; state.correlationId = null;
    if (!state.filters.technicianId) state.teamOptions = data.team;
    state.selected = new Set([...state.selected].filter(id => data.items.some(r => r.id === id && r.canMark)));
    if (state.detail) {
      const updated = data.items.find(r => r.id === state.detail.id);
      if (updated) { state.detail = updated; state.detailOutOfView = false; }
      else if (state.draft.trim()) state.detailOutOfView = true;
      else { state.detail = null; state.detailEvents = null; state.detailOutOfView = false; }
    }
    if (view === 'history') {
      const events = await api.request(`${base}/events?day=${state.day}`, { signal });
      if (seq !== sequence || currentEpoch !== epoch) return;
      state.events = events; state.historyError = '';
    }
  } catch (e) {
    if (signal.aborted || seq !== sequence || currentEpoch !== epoch) return;
    if (e.status === 403) { logoutLocally(e.message); return; }
    state.stale = true; state.error = e.message; state.correlationId = e.correlationId;
    if (state.view === 'history') state.historyError = e.message;
  } finally {
    if (manual && feedbackUntil > performance.now()) await new Promise(resolve => setTimeout(resolve, feedbackUntil - performance.now()));
    if (seq === sequence && currentEpoch === epoch) { clearTimeout(slowTimer); queryInFlight = false; state.loading = false; state.manualRefreshing = false; state.slowLoading = false; render(); }
  }
}
function navigate(update) {
  // Only the immediate UI update belongs to a visual transition. Fetching data
  // continues independently so browser snapshots never freeze on the network.
  return transitionContent('.work-card', () => { update(); if (state.busy || state.pending) render(); else void load(); });
}
function toast(message, error = false) {
  const el = document.createElement('div');
  el.className = `toast ${error ? 'error' : ''}`;
  el.innerHTML = `${icon(error ? 'alert' : 'check')}<span>${esc(message)}</span>`;
  const container = document.querySelector('#toasts');
  container.append(el);
  while (container.children.length > 3) container.firstElementChild.remove();
  setTimeout(async () => {
    if (!matchMedia('(prefers-reduced-motion: reduce)').matches) await el.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateY(6px)' }], { duration: 160, fill: 'forwards' }).finished.catch(() => {});
    el.remove();
  }, error ? 6500 : 3500);
}
function modal(title, content, confirmLabel, onConfirm, danger = false) {
  delete dialog.dataset.purpose;
  const origin = document.activeElement;
  const attribute = ['data-action', 'data-add-test', 'data-toggle-rule'].find(name => origin?.hasAttribute(name));
  dialogOrigin = { selector: origin?.id ? `#${CSS.escape(origin.id)}` : attribute ? `button[${attribute}="${CSS.escape(origin.getAttribute(attribute))}"]` : '', detailId: state.detail?.id };
  dialog.innerHTML = `<form id="dialog-form"><div class="dialog-header"><h2 id="dialog-title">${esc(title)}</h2><button type="button" class="icon-btn" data-dialog-close aria-label="Cerrar">${icon('close')}</button></div><div class="dialog-body">${content}<div class="dialog-error" role="alert" id="dialog-error"></div></div><div class="dialog-footer"><button type="button" class="btn" data-dialog-close>Cancelar</button><button type="submit" class="btn ${danger ? 'danger' : 'primary'}" id="dialog-confirm">${esc(confirmLabel)}</button></div></form>`;
  dialog.querySelectorAll('[data-dialog-close]').forEach(b => b.addEventListener('click', () => dismissDialog(dialog)));
  dialog.querySelector('form').addEventListener('submit', async e => {
    e.preventDefault();
    const button = dialog.querySelector('#dialog-confirm');
    button.disabled = true;
    try { if (await onConfirm() !== false) await dismissDialog(dialog); }
    catch (error) { dialog.querySelector('#dialog-error').textContent = error.message; }
    finally { button.disabled = false; }
  });
  dialog.showModal();
  showDialog(dialog);
}
function toggleQuickSearch() {
  if (!state.profile) return;
  if (dialog.open) {
    if (dialog.dataset.purpose !== 'quick-search') return;
    if (dialog.dataset.closing) { showDialog(dialog); dialog.querySelector('#quick-search')?.focus(); }
    else void dismissDialog(dialog);
    return;
  }
  modal('Buscar en programación', `<label class="field quick-search-field" for="quick-search">JOB, prueba o responsable<div class="search-field">${icon('search')}<input id="quick-search" type="search" placeholder="Escribe un JOB, prueba o responsable…" value="${esc(state.filters.search)}" maxlength="200" autocomplete="off"></div></label><p class="quick-search-help"><kbd>Enter</kbd> Buscar <span>·</span> <kbd>Esc</kbd> Cerrar <span>·</span> <kbd>Ctrl K</kbd> Abrir o cerrar</p>`, 'Buscar', async () => {
    if (state.detail && state.draft.trim()) throw new Error('Guarda o descarta la nota de la ficha antes de buscar otro trabajo.');
    const search = dialog.querySelector('#quick-search').value.trim();
    clearTimeout(searchTimer);
    await navigate(() => { state.view = 'programming'; state.detail = null; state.selected.clear(); state.page = 1; state.filters = { technicianId: '', state: '', search }; });
    return true;
  });
  dialog.dataset.purpose = 'quick-search';
  dialog.querySelector('#quick-search').focus(); dialog.querySelector('#quick-search').select();
}
async function mutate(operation) {
  if (state.busy) return false;
  const currentEpoch = epoch;
  activeQuery?.abort(); sequence++;
  clearTimeout(slowTimer); queryInFlight = false; state.loading = false; state.manualRefreshing = false; state.slowLoading = false;
  state.busy = true; state.pending = operation; state.error = ''; render();
  try {
    await api.request(operation.path, { method: operation.method || 'POST', body: operation.body });
    if (currentEpoch !== epoch) return false;
    state.pending = null; state.busy = false; state.selected.clear(); state.draft = ''; state.error = '';
    const confirmation = operation.success || 'Cambio guardado.';
    toast(confirmation);
    await load();
    if (state.detail) await detailEvents();
    return true;
  } catch (e) {
    if (currentEpoch !== epoch) return false;
    state.error = e.message; state.correlationId = e.correlationId; state.busy = false; state.stale = true;
    if ([400, 403, 404, 409].includes(e.status)) state.pending = null;
    render(); toast(e.message, true); return false;
  }
}
async function mark(rows, action, bulk = false) {
  if (state.busy || state.pending || state.stale || state.loading || !rows.length) return;
  const usable = rows.filter(r => r.canMark && (action === 'Prepare' ? !r.prepared && !r.completed : action === 'Complete' ? !r.completed : true));
  if (!usable.length) { toast('Las pruebas seleccionadas ya tienen esa marca.'); return; }
  if (usable.length > 100) { toast('Selecciona hasta 100 pruebas por operación.', true); return; }
  const save = reason => mutate({ path: `${base}/marks`, body: { requestId: requestId(), items: usable.map(r => ({ id: r.id, version: r.version })), action, reason }, success: `${number(usable.length)} ${usable.length === 1 ? 'prueba actualizada' : 'pruebas actualizadas'}.` });
  const undo = action.startsWith('Undo');
  if (!bulk && !undo) {
    await save();
    const focusTarget = state.detail ? '#close-detail' : `#mark-${CSS.escape(usable[0].id)}`;
    document.querySelector(focusTarget)?.focus({ preventScroll: true });
    return;
  }
  modal(undo ? 'Retirar marca del trabajo' : action === 'Prepare' ? 'Preparar pruebas seleccionadas' : 'Completar pruebas seleccionadas',
    `<p>${undo ? 'Se conservará la marca anterior en el historial. Indica por qué necesitas corregirla.' : `Vas a registrar ${number(usable.length)} pruebas. ${action === 'Complete' ? 'La preparación también quedará registrada si estaba pendiente.' : ''}`}</p><ul>${usable.map(r => `<li><b>${esc(r.job)}</b> · ${esc(r.test)}</li>`).join('')}</ul>${undo ? '<label class="field" for="mark-reason">Motivo de la corrección<textarea id="mark-reason" required minlength="3" maxlength="2000"></textarea></label>' : ''}`,
    undo ? 'Retirar marca' : 'Confirmar registro', async () => { await save(undo ? dialog.querySelector('#mark-reason').value : undefined); return true; }, undo);
}
async function openDetail(id) {
  const row = state.data?.items.find(r => r.id === id);
  if (!row) return;
  state.detail = row; state.detailEvents = null; state.detailOutOfView = false; state.detailError = ''; state.draft = ''; render();
  document.querySelector('#close-detail')?.focus();
  await detailEvents();
}
async function detailEvents() {
  const id = state.detail?.id, currentEpoch = epoch;
  if (!id) return;
  try {
    const events = await api.request(`${base}/events?day=${state.day}&itemId=${id}`);
    if (state.detail?.id !== id || currentEpoch !== epoch) return;
    state.detailEvents = events; state.detailError = '';
  } catch (e) { if (state.detail?.id === id && currentEpoch === epoch) state.detailError = e.message; }
  if (currentEpoch === epoch) render();
}

function addAssignment(test) {
  if (!state.isAdministrator || state.busy || state.pending || state.stale || !state.assignmentTests.includes(test)) return;
  const user = state.users.find(u => u.id === state.assignmentUserId);
  if (!user) return;
  const previous = state.rules.find(r => r.technicianId === user.id && r.test === test);
  if (previous?.active) return;
  modal('Agregar prueba', `<div class="assignment-confirm"><span class="avatar">${esc(user.name.split(/\s+/).slice(0, 2).map(n => n[0]).join(''))}</span><div><b>${esc(user.name)}</b><p>${esc(test)}</p></div></div><p>Las pruebas pendientes de este tipo aparecerán automáticamente en la programación de este usuario.</p><label class="field" for="rule-reason">Motivo<input id="rule-reason" required minlength="3" maxlength="2000" placeholder="Motivo de la asignación"></label>`, 'Agregar prueba', async () => {
    await mutate({ path: `${base}/user-rules`, method: 'PUT', body: { requestId: requestId(), id: previous?.id || null, version: previous?.version || 0, test, technicianId: user.id, active: true, reason: dialog.querySelector('#rule-reason').value }, success: `Prueba agregada a ${user.name}.` });
    return true;
  });
}
root.addEventListener('submit', async e => {
  e.preventDefault();
  if (e.target.id === 'login-form') {
    const button = document.querySelector('#login-button');
    if (button.disabled) return;
    button.disabled = true; button.textContent = 'Verificando acceso…';
    try {
      const profile = await api.login(document.querySelector('#identifier').value.trim(), document.querySelector('#password').value);
      document.querySelector('#password').value = '';
      await transitionSession(root, () => start(profile));
    } catch (error) {
      const user = document.querySelector('#identifier')?.value;
      showLogin(error.message);
      if (user) document.querySelector('#identifier').value = user;
      updateLoginDomain();
    }
  } else if (e.target.id === 'comment-form') {
    const row = state.detail;
    if (!row?.canMark || state.stale || state.pending || state.detailOutOfView) return;
    await mutate({ path: `${base}/items/${row.id}/comments`, body: { requestId: requestId(), version: row.version, text: state.draft }, success: 'Nota guardada en el historial del trabajo.' });
  }
});
root.addEventListener('input', e => {
  if (e.target.id === 'identifier') updateLoginDomain();
  if (e.target.id === 'search') {
    state.filters.search = e.target.value; state.page = 1; state.selected.clear();
    clearTimeout(searchTimer); searchTimer = setTimeout(() => load(), 300);
  }
  if (e.target.id === 'comment') state.draft = e.target.value;
  if (e.target.id === 'assignment-search') { state.assignmentSearch = e.target.value; render(); }
  if (e.target.id === 'assignment-test-search') { state.assignmentTestSearch = e.target.value; render(); }
});
root.addEventListener('change', async e => {
  const target = e.target;
  if (target.id === 'day') { if (!target.value) return; state.day = target.value; state.page = 1; state.detail = null; state.events = null; state.selected.clear(); await load(); }
  if (target.id === 'technician' || target.id === 'state') { state.filters[target.id === 'technician' ? 'technicianId' : 'state'] = target.value; state.page = 1; state.selected.clear(); await load(); }
  if (target.dataset.select) { if (target.checked) state.selected.add(target.dataset.select); else state.selected.delete(target.dataset.select); render(); }
  if (target.id === 'select-page') { for (const r of state.data?.items || []) if (r.canMark) { if (target.checked) state.selected.add(r.id); else state.selected.delete(r.id); } render(); }
});
root.addEventListener('click', async e => {
  const target = e.target.closest('button,[data-action]');
  if (!target || target.disabled) return;
  if (target.id === 'show-password') {
    const p = document.querySelector('#password'); p.type = p.type === 'password' ? 'text' : 'password'; target.innerHTML = icon(p.type === 'password' ? 'eye' : 'eye-off'); target.setAttribute('aria-label', p.type === 'password' ? 'Mostrar contraseña' : 'Ocultar contraseña'); return;
  }
  if (target.dataset.view) { if (target.dataset.view === 'assignments' && !state.isAdministrator) return; await navigate(() => { state.view = target.dataset.view; state.detail = null; state.selected.clear(); state.page = 1; state.filters = { technicianId: '', state: '', search: '' }; state.events = null; }); return; }
  if (target.hasAttribute('data-state-filter')) { await navigate(() => { state.view = 'programming'; state.filters.state = target.dataset.stateFilter; state.page = 1; state.selected.clear(); state.detail = null; }); return; }
  if (target.dataset.detail) { await openDetail(target.dataset.detail); return; }
  if (target.dataset.mark) { const row = state.data?.items.find(r => r.id === target.dataset.mark); if (row) await mark([row], target.dataset.markAction); return; }
  if (target.dataset.technician) { state.view = 'programming'; state.filters.technicianId = target.dataset.technician; state.page = 1; await load(); return; }
  if (target.dataset.assignmentUser && state.isAdministrator) { await transitionContent('.user-assignment-panel', () => { state.assignmentUserId = Number(target.dataset.assignmentUser); state.assignmentTestSearch = ''; state.assignmentTab = 'assigned'; render(); }); return; }
  if (target.dataset.assignmentTab && state.isAdministrator) { await transitionContent('.assignment-grid-scroll', () => { state.assignmentTab = target.dataset.assignmentTab; state.assignmentTestSearch = ''; render(); }); return; }
  if (target.dataset.addTest) { addAssignment(target.dataset.addTest); return; }
  if (target.dataset.toggleRule) {
    if (!state.isAdministrator || state.busy || state.pending || state.stale) return;
    const rule = state.rules.find(r => r.id === target.dataset.toggleRule);
    if (!rule) return;
    modal(rule.active ? `Quitar prueba de ${rule.technician}` : `Restaurar prueba a ${rule.technician}`, `<div class="assignment-confirm"><span class="login-emblem">${icon('flask')}</span><div><b>${esc(rule.test)}</b></div></div><p>El cambio se reflejará automáticamente en la programación. Las marcas y el historial de los trabajos existentes se conservan.</p><label class="field" for="rule-change-reason">Motivo<input id="rule-change-reason" required minlength="3" maxlength="2000" placeholder="Motivo del cambio"></label>`, rule.active ? 'Quitar prueba' : 'Restaurar prueba', async () => { await mutate({ path: `${base}/user-rules`, method: 'PUT', body: { ...rule, requestId: requestId(), active: !rule.active, reason: dialog.querySelector('#rule-change-reason').value }, success: 'Asignación actualizada.' }); return true; }, rule.active); return;
  }
  switch (target.dataset.action) {
    case 'reload': location.reload(); break;
    case 'quick-search': toggleQuickSearch(); break;
    case 'open-assignments': if (state.isAdministrator) await navigate(() => { state.view = 'assignments'; state.detail = null; state.selected.clear(); }); break;
    case 'refresh': await load({ manual: true }); break;
    case 'retry': if (state.pending) await mutate(state.pending); else await load({ manual: true }); break;
    case 'show-available': await transitionContent('.assignment-grid-scroll', () => { state.assignmentTab = 'available'; state.assignmentTestSearch = ''; render(); }); document.querySelector('#assignment-test-search')?.focus(); break;
    case 'clear-filters': state.filters = { technicianId: '', state: '', search: '' }; state.page = 1; state.selected.clear(); await load(); break;
    case 'clear-selection': state.selected.clear(); render(); break;
    case 'bulk-prepare': await mark((state.data?.items || []).filter(r => state.selected.has(r.id)), 'Prepare', true); break;
    case 'bulk-complete': await mark((state.data?.items || []).filter(r => state.selected.has(r.id)), 'Complete', true); break;
    case 'prev': state.page = Math.max(1, state.page - 1); state.selected.clear(); await load(); break;
    case 'next': state.page++; state.selected.clear(); await load(); break;
    case 'close-detail': {
      const rowId = state.detail?.id;
      const close = async () => { await dismissDrawer(); state.detail = null; state.draft = ''; render(); document.getElementById(`job-${rowId}`)?.focus({ preventScroll: true }); return true; };
      if (state.draft.trim()) modal('Cerrar detalle', '<p>Hay una nota sin guardar. ¿Quieres descartarla?</p>', 'Descartar nota', close);
      else await close();
      break;
    }
    case 'theme': document.documentElement.dataset.theme = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark'; try { localStorage.setItem('lims-programming-theme', document.documentElement.dataset.theme); } catch { /* Optional. */ } render(); break;
    case 'density': document.documentElement.dataset.density = document.documentElement.dataset.density === 'comfortable' ? 'compact' : 'comfortable'; try { localStorage.setItem('lims-programming-density', document.documentElement.dataset.density); } catch { /* Optional. */ } render(); break;
    case 'logout': modal('Cerrar sesión', `<p>${state.pending ? 'Hay un guardado sin confirmar. Conviene reintentar esa operación antes de salir para conocer su resultado.' : 'Tu programación y las marcas confirmadas permanecerán guardadas.'}</p>`, 'Cerrar sesión', async () => { await api.logout(); logoutLocally(); return true; }); break;
  }
});
dialog.addEventListener('cancel', e => { e.preventDefault(); dismissDialog(dialog); });
dialog.addEventListener('click', e => { if (e.target === dialog && dialog.dataset.purpose === 'quick-search') void dismissDialog(dialog); });
dialog.addEventListener('close', () => {
  if (dialog.open) return;
  delete dialog.dataset.purpose;
  const preferred = dialogOrigin?.selector ? document.querySelector(dialogOrigin.selector) : null;
  const fallback = state.detail ? document.querySelector('#close-detail')
    : dialogOrigin?.detailId ? document.getElementById(`job-${dialogOrigin.detailId}`)
    : state.view === 'assignments' ? document.getElementById(`assignment-user-${state.assignmentUserId}`) : document.querySelector('#search');
  (preferred && !preferred.disabled ? preferred : fallback)?.focus({ preventScroll: true });
  dialogOrigin = null;
});
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && dialog.open && dialog.dataset.purpose === 'quick-search') { e.preventDefault(); void dismissDialog(dialog); return; }
  if (e.key === 'Escape' && state.detail && !dialog.open) document.querySelector('.drawer-head [data-action="close-detail"]')?.click();
  if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 'k' && state.profile) { e.preventDefault(); if (!e.repeat) toggleQuickSearch(); }
  if (e.key === 'Tab' && state.detail && !dialog.open) {
    const focusable = [...document.querySelectorAll('.drawer button:not(:disabled),.drawer textarea:not(:disabled),.drawer summary')].filter(el => el.getClientRects().length);
    const first = focusable[0], last = focusable.at(-1);
    if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last?.focus(); }
    else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first?.focus(); }
  }
});
window.addEventListener('online', () => { if (state.profile && !state.pending) load(); });
window.addEventListener('beforeunload', e => { if (state.pending || state.draft.trim()) { e.preventDefault(); e.returnValue = ''; } });
