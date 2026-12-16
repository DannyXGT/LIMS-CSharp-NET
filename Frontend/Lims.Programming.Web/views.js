import { icon } from './icons.js';
import { physicalAssignmentUsers } from './access.js';

export const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
export const initials = name => String(name || '').split(/\s+/).filter(Boolean).slice(0, 2).map(n => n[0]).join('').toUpperCase();
export const number = n => Number(n || 0).toLocaleString('es-GT');
export const date = value => value ? new Intl.DateTimeFormat('es-GT', { day: '2-digit', month: 'short', timeZone: 'UTC' }).format(new Date(`${String(value).slice(0, 10)}T12:00:00Z`)) : 'Sin fecha';
export const time = value => value ? new Intl.DateTimeFormat('es-GT', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', timeZone: 'America/Guatemala' }).format(new Date(value)) : '—';
export const actionName = key => ({ Prepare: 'Preparación registrada', Complete: 'Trabajo completado', UndoPrepare: 'Preparación retirada', UndoComplete: 'Completado retirado', Comment: 'Nota agregada', Published: 'Programación aplicada', Scheduled: 'Prueba programada', Reconciled: 'Asignación actualizada', Retired: 'Retirado del plan', AssignmentChanged: 'Asignación modificada' })[key] || key;
const option = (value, label, selected) => `<option value="${esc(value)}" ${String(selected) === String(value) ? 'selected' : ''}>${esc(label)}</option>`;
const button = (action, label, symbol, cls = '', disabled = false) => `<button type="button" class="btn ${cls}" data-action="${action}" ${disabled ? 'disabled' : ''}>${symbol ? icon(symbol) : ''}<span>${esc(label)}</span></button>`;
const brand = () => `<div class="brand"><img class="brand-logo" src="./favicon.svg" alt=""><b>LIMS<span>Laboratorio físico</span></b></div>`;
const status = r => r.retired ? ['retired', 'Fuera de la cola', 'Registro conservado'] : r.completed ? ['completed', 'Completada', 'Pendiente de check en Report List'] : r.prepared ? ['prepared', 'Preparada', 'Lista para evaluar'] : ['pending', 'Pendiente', 'Sin preparación registrada'];
const stateLabel = r => { const [key, label] = status(r); return `<span class="work-state ${key}"><i></i>${label}</span>`; };

export function loginView(error = '') {
  const domain = globalThis.window?.LIMS_PROGRAMMING_CONFIG?.corporateDomain || 'intertek.com';
  return `<div class="login-page native-login">
    <aside class="login-aside" aria-label="Laboratorio LIMS">
      <div class="native-brand"><b>intertek</b><span>Gestión de laboratorio</span></div>
      <div class="native-hero-footer"><b>LIMS <i></i></b><span>LABORATORY INFORMATION<br>MANAGEMENT SYSTEM</span></div>
    </aside>
    <main class="login-main" id="main">
      <form class="login-form" id="login-form">
        <span class="login-emblem">${icon('flask')}</span><div class="login-accent"></div>
        <h2>Bienvenido a LIMS</h2><p>Inicia sesión para continuar.</p>
        ${error ? `<div class="notice error" role="alert">${icon('alert')}<p>${esc(error)}</p></div>` : ''}
        <label class="field" for="identifier">Usuario
          <div class="native-user-field">${icon('user')}<input id="identifier" name="username" autocomplete="username" placeholder="nombre.apellido" required maxlength="254" autofocus><span id="login-domain">@${esc(domain)}</span></div>
        </label>
        <label class="field" for="password">Contraseña
          <div class="password-field">${icon('shield')}<input id="password" name="password" type="password" autocomplete="current-password" placeholder="Ingrese su contraseña" required maxlength="512"><button type="button" class="icon-btn" id="show-password" aria-label="Mostrar contraseña">${icon('eye')}</button></div>
        </label>
        <button class="btn primary" id="login-button" type="submit">Iniciar sesión ${icon('chevron')}</button>
      </form>
      <div class="login-main-footer">LIMS <span>·</span> Laboratorio físico</div>
    </main>
  </div>`;
}

export function restoringView() {
  return `<main class="boot session-restore" id="main">${brand()}<span class="loading-orbit" aria-hidden="true">${icon('shield')}</span><h1>Recuperando tu sesión</h1><p role="status">Verificando tu acceso con el LIMS…</p></main>`;
}

export function shell(s) {
  const d = s.data;
  const titles = {
    programming: ['Programación física', 'Ingresados hasta ayer y pendientes de Report List. Actualización automática.'],
    team: ['Equipo de laboratorio', 'Carga asignada y avance de cada responsable.'],
    history: ['Historial de actividad', 'Cada cambio, con su responsable y momento de registro.'],
    assignments: ['Asignaciones', 'Selecciona un usuario para agregar o retirar sus pruebas.']
  };
  const nav = (key, label, symbol) => `<button type="button" class="nav-item ${s.view === key ? 'active' : ''}" data-view="${key}" ${s.view === key ? 'aria-current="page"' : ''}>${icon(symbol)}<span>${label}</span></button>`;
  return `<div class="layout" data-manual-refresh="${!!s.manualRefreshing}"><header class="app-header">${brand()}<nav aria-label="Navegación principal">${nav('programming', 'Programación', 'list')}${nav('team', 'Equipo', 'team')}${nav('history', 'Actividad', 'history')}${s.isAdministrator ? nav('assignments', 'Asignaciones', 'settings') : ''}<span class="tab-indicator nav-indicator" aria-hidden="true"></span></nav><div class="header-tools"><button class="icon-btn" data-action="theme" aria-label="Cambiar tema" title="Cambiar tema">${icon(document.documentElement.dataset.theme === 'dark' ? 'sun' : 'moon')}</button><div class="user"><span class="avatar">${esc(initials(s.profile.name))}</span><div><b>${esc(s.profile.name)}</b><small>${s.isAdministrator ? 'Administrador' : s.canSupervise ? 'Supervisión' : 'Técnico de laboratorio'}</small></div></div><button class="icon-btn" data-action="logout" aria-label="Cerrar sesión" title="Cerrar sesión">${icon('logout')}</button></div></header><main class="workspace" id="main"><div class="page-heading"><div><h1>${titles[s.view][0]}</h1><p class="page-description">${titles[s.view][1]}</p></div><div class="heading-actions">${s.view !== 'assignments' ? `<div class="day-picker"><label for="day">Fecha de programación</label><input type="date" id="day" value="${esc(s.day)}"></div>` : ''}<button class="icon-btn refresh-button" data-action="refresh" title="${s.manualRefreshing ? 'Actualizando programación' : 'Actualizar programación'}" aria-label="${s.manualRefreshing ? 'Actualizando programación' : 'Actualizar programación'}" ${s.loading || s.busy ? 'disabled' : ''}>${icon('refresh')}</button></div></div>${s.error ? `<div class="notice error" role="alert">${icon('alert')}<p>${esc(s.error)}${s.correlationId ? `<br><small>Referencia: ${esc(s.correlationId)}</small>` : ''}</p>${button(s.pending ? 'retry' : 'refresh', s.pending ? 'Reintentar guardado' : 'Reintentar', 'refresh', 'small', s.busy)}</div>` : ''}${s.view !== 'assignments' ? stats(s) : ''}<section class="work-card view-${s.view}" aria-label="${titles[s.view][0]}" ${s.loading ? 'aria-busy="true"' : ''}>${s.view === 'programming' ? programming(s) : s.view === 'team' ? team(s) : s.view === 'history' ? history(s) : assignments(s)}</section><footer class="workspace-footer"><div class="sync ${s.stale || (s.pending && !s.busy) ? 'stale' : ''}" role="status"><span class="sync-dot"></span>${s.busy && s.pending ? 'Guardando cambios…' : s.pending ? 'Guardado sin confirmar' : s.loading ? 'Actualizando…' : s.stale ? 'Datos pendientes de actualizar' : d ? `Actualizado ${new Intl.DateTimeFormat('es-GT', { hour: '2-digit', minute: '2-digit', timeZone: 'America/Guatemala' }).format(new Date(d.serverTime))}` : 'Esperando conexión'}</div><span>Actualización automática cada 2 s · El check de Report List retira la prueba de la cola.</span><button type="button" class="keyboard-hint" data-action="quick-search" aria-label="Abrir búsqueda rápida" aria-keyshortcuts="Control+K Meta+K"><kbd>Ctrl</kbd> <kbd>K</kbd> Buscar</button></footer></main></div>${s.detail ? drawer(s) : ''}`;
}

function stats(s) {
  const sum = s.data?.summary;
  const pct = sum?.total ? Math.round(sum.completed / sum.total * 100) : 0;
  const tiles = [['', 'Programadas', sum?.total, 'list'], ['Pending', 'Pendientes', sum?.pending, 'clock'], ['Prepared', 'Preparadas', sum?.prepared, 'prepared'], ['Completed', 'Completadas', sum?.completed, 'check'], ['Overdue', 'Vencidas pendientes', sum?.overdue, 'alert']];
  return `<div class="stats" aria-label="Resumen del plan de trabajo">${tiles.map(([key, label, value, symbol]) => `<button type="button" class="stat ${key.toLowerCase()} ${s.filters.state === key && s.view === 'programming' ? 'active' : ''}" data-state-filter="${key}" aria-pressed="${s.filters.state === key && s.view === 'programming'}" title="${key ? `Ver ${label.toLowerCase()}` : 'Ver todos los estados'}"><span class="stat-label">${icon(symbol)}${label}</span><strong class="stat-value">${value === undefined ? s.loading ? '<span class="skeleton" aria-label="Consultando"></span>' : '—' : number(value)}</strong></button>`).join('')}<div class="plan-progress"><div><span>Avance del plan</span><b>${sum ? `${pct}%` : '—'}</b></div><div class="progress-track"><span style="width:${pct}%"></span></div><small>${sum ? `${number(sum.completed)} de ${number(sum.total)} completadas` : 'Esperando programación'}</small></div></div>`;
}

function empty(title, text, symbol = 'empty', action = '') {
  return `<div class="empty-state"><span class="empty-icon">${icon(symbol)}</span><h3>${esc(title)}</h3><p>${esc(text)}</p>${action}</div>`;
}

function loading(s, title, text, kind = 'table') {
  const blocks = Array.from({ length: 6 }, () => '<div class="skeleton-row"><span class="skeleton skeleton-avatar"></span><span class="skeleton skeleton-wide"></span><span class="skeleton"></span><span class="skeleton skeleton-short"></span></div>').join('');
  return `<div class="loading-state loading-${kind}" role="status" aria-live="polite"><div class="loading-heading"><span class="loading-orbit" aria-hidden="true">${icon(kind === 'assignments' ? 'team' : 'flask')}</span><div><h3>${esc(title)}</h3><p>${esc(s.slowLoading ? 'La consulta está tardando más de lo habitual. Puedes cambiar de pestaña mientras termina.' : text)}</p></div></div><div class="loading-preview" aria-hidden="true">${kind === 'assignments' ? `<aside class="skeleton-users">${blocks}</aside>` : ''}<div class="skeleton-content">${blocks}</div></div></div>`;
}

function programming(s) {
  const d = s.data, blocked = s.stale || s.busy || !!s.pending || s.loading;
  const technicians = s.teamOptions || d?.team || [];
  const filtered = s.filters.search || s.filters.state || s.filters.technicianId;
  return `<div class="queue-heading">${s.selected.size ? `<div class="selection-summary">${icon('check')}<b>${number(s.selected.size)} seleccionadas</b>${button('bulk-prepare', 'Preparar', 'prepared', 'small', blocked)}${button('bulk-complete', 'Completar', 'check', 'small primary', blocked)}${button('clear-selection', 'Cancelar', '', 'subtle small', s.busy)}</div>` : `<div class="queue-title"><h2>Cola de trabajo</h2><span class="result-count">${d ? number(d.total) : '—'}</span><span class="queue-caption">${s.canSupervise ? 'Vista del laboratorio' : 'Mis pruebas asignadas'}</span></div>`}</div><div class="toolbar"><div class="search-field">${icon('search')}<input id="search" type="search" aria-label="Buscar JOB, prueba o técnico" placeholder="Buscar JOB, prueba o responsable…" value="${esc(s.filters.search)}" maxlength="200"><kbd>Ctrl K</kbd></div>${s.canSupervise ? `<div class="select-field">${icon('team')}<select id="technician" aria-label="Filtrar por responsable">${option('', 'Todos los responsables', s.filters.technicianId)}${technicians.map(t => option(t.technicianId, t.name, s.filters.technicianId)).join('')}</select></div>` : ''}<div class="select-field">${icon('settings')}<select id="state" aria-label="Filtrar por estado">${[['', 'Todos los estados'], ['Pending', 'Pendientes'], ['Prepared', 'Preparadas'], ['Completed', 'Completadas'], ['Overdue', 'Vencidas pendientes'], ['Retired', 'Fuera del plan']].map(([key, label]) => option(key, label, s.filters.state)).join('')}</select></div><button type="button" class="icon-btn density-button" data-action="density" aria-pressed="${document.documentElement.dataset.density !== 'comfortable'}" aria-label="Alternar filas compactas y cómodas" title="Filas ${document.documentElement.dataset.density === 'comfortable' ? 'cómodas · cambiar a compactas' : 'compactas · cambiar a cómodas'}">${icon('list')}</button>${filtered ? `<button class="icon-btn clear-filter" data-action="clear-filters" title="Limpiar filtros" aria-label="Limpiar filtros">${icon('close')}</button>` : ''}</div>${d?.unassigned ? `<aside class="notice queue-notice" aria-label="Pruebas pendientes de asignación">${icon('alert')}<details class="unassigned-details"><summary><b>${number(d.unassigned)} pruebas pendientes sin responsable</b><span>Ver pruebas ${icon('down')}</span></summary><div class="unassigned-list">${(d.unassignedTests || []).map(test => `<span>${esc(test)}</span>`).join('')}</div></details>${s.isAdministrator ? button('open-assignments', 'Asignar pruebas', 'team', 'small') : ''}</aside>` : ''}${!d ? (s.loading ? loading(s, 'Cargando programación', 'Consultando el plan de trabajo del laboratorio…') : empty('Programación no disponible', 'Usa Actualizar para volver a consultar. Los conteos se mostrarán cuando recibamos la programación.')) : !d.items.length ? empty('Sin pruebas en esta vista', 'La cola se actualiza automáticamente: ingresados hasta ayer y pendientes de Report List. Revisa los filtros o las asignaciones.', 'search', button('clear-filters', 'Limpiar filtros', '', 'small')) : `<div class="table-scroll" id="table-scroll"><table class="work-table" aria-label="Pruebas de la programación diaria"><colgroup><col class="col-select"><col class="col-job"><col class="col-test"><col class="col-due"><col class="col-person"><col class="col-status"><col class="col-action"></colgroup><thead><tr><th class="check-cell"><input type="checkbox" id="select-page" aria-label="Seleccionar pruebas disponibles de esta página" ${blocked ? 'disabled' : ''} ${d.items.filter(r => r.canMark).length && d.items.filter(r => r.canMark).every(r => s.selected.has(r.id)) ? 'checked' : ''}></th><th>JOB / Servicio</th><th>Prueba</th><th>Vencimiento</th><th>Responsable</th><th>Estado del trabajo</th><th class="action-header">Siguiente acción</th></tr></thead><tbody>${d.items.map(r => row(r, s, blocked)).join('')}</tbody></table></div>`}${d ? `<div class="table-footer"><span>${d.total ? `${number((d.page - 1) * d.pageSize + 1)}–${number(Math.min(d.page * d.pageSize, d.total))} de ${number(d.total)} pruebas` : 'Sin coincidencias'}<span class="publication">Sincronización automática · Consulta de Jobs / Report List</span></span><div class="pagination"><span>${number(d.page)} / ${number(Math.max(1, Math.ceil(d.total / d.pageSize)))}</span><button class="icon-btn" data-action="prev" aria-label="Página anterior" ${d.page <= 1 || s.loading ? 'disabled' : ''}>${icon('chevron', 'rotate-left')}</button><button class="icon-btn" data-action="next" aria-label="Página siguiente" ${d.page * d.pageSize >= d.total || s.loading ? 'disabled' : ''}>${icon('chevron')}</button></div></div>` : ''}`;
}

const repeatBadge = r => {
  const label = ({ 'Reprocess:v1': 'Reproceso', 'Reanalysis:v1': 'Reanálisis', 'Revalidation:v1': 'Revalidación' })[r.executionType];
  return label ? `<span class="badge repeat-badge">${esc(label)}</span>` : '';
};

function row(r, s, blocked) {
  const active = r.assignments.filter(a => a.active), first = active[0] || r.assignments[0];
  const disabled = blocked || !r.canMark;
  const [key, , hint] = status(r);
  const saving = s.busy && s.pending?.body?.items?.some(item => item.id === r.id);
  return `<tr class="${s.selected.has(r.id) || s.detail?.id === r.id ? 'selected' : ''} ${r.completed ? 'row-completed' : ''}" data-row="${r.id}"><td class="check-cell"><input type="checkbox" data-select="${r.id}" aria-label="Seleccionar ${esc(r.job)} · ${esc(r.test)}" ${s.selected.has(r.id) ? 'checked' : ''} ${disabled ? 'disabled' : ''}></td><td><button class="job-button" data-detail="${r.id}" id="job-${r.id}">${esc(r.job)}</button><span class="cell-sub service-line">${esc(r.service || 'Sin servicio')}${r.closingCandidate ? '<span class="closing-flag" title="Última prueba pendiente del JOB en la consulta. No confirma el cierre.">Cierre · Última pendiente</span>' : ''}</span></td><td><div class="test-name" title="${esc(r.test)}">${esc(r.test)}</div>${repeatBadge(r)}</td><td><span class="due-text ${r.overdue && !r.retired ? 'overdue' : ''}">${esc(date(r.dueDate))}</span>${r.overdue && !r.retired ? '<span class="cell-sub due-warning">Vencida</span>' : ''}</td><td><div class="person-cell" title="${esc(active.map(a => a.name).join(' / '))}"><span class="avatar">${esc(initials(first?.name))}</span><span class="person-name">${esc(first?.name || 'Sin asignación')}${active.length > 1 ? `<span class="shared-count">+${active.length - 1}</span>` : ''}</span></div></td><td>${stateLabel(r)}<span class="cell-sub state-hint">${hint}</span></td><td><div class="row-actions">${r.completed || r.retired ? `<button type="button" id="mark-${r.id}" class="next-action inspect" data-detail="${r.id}">Ver registro ${icon('chevron')}</button>` : `<button type="button" id="mark-${r.id}" class="next-action ${key} ${saving ? 'saving' : ''}" data-mark="${r.id}" data-mark-action="${r.prepared ? 'Complete' : 'Prepare'}" ${disabled ? 'disabled' : ''}>${icon(saving ? 'refresh' : r.prepared ? 'check' : 'prepared', saving ? 'spinning' : '')}${saving ? 'Guardando…' : r.prepared ? 'Completar' : 'Preparar'}</button>`}<button type="button" class="icon-btn notes-button ${r.comments ? 'has-notes' : ''}" data-detail="${r.id}" aria-label="Notas e historial de ${esc(r.job)} · ${esc(r.test)}" title="Notas e historial">${icon('note')}${r.comments ? `<span class="note-count">${r.comments}</span>` : ''}</button></div></td></tr>`;
}

function team(s) {
  const team = s.data?.team;
  return `<div class="card-title"><div><h2>Distribución del trabajo</h2><p>Las pruebas compartidas cuentan para cada responsable. El resumen del plan cuenta cada ensayo una sola vez.</p></div><span class="badge neutral">${team ? number(team.length) : '—'} responsables</span></div>${!team ? empty('Esperando programación', 'Actualiza para consultar el avance del equipo.') : !team.length ? empty('Sin asignaciones para esta fecha', 'El equipo aparece automáticamente según sus pruebas asignadas y los pendientes de Report List.', 'team') : `<div class="table-scroll"><table class="team-table"><thead><tr><th>Responsable</th><th>Asignadas</th><th>Preparadas pendientes</th><th>Completadas</th><th>Vencidas pendientes</th><th>Avance del trabajo</th><th></th></tr></thead><tbody>${team.map(t => { const pct = t.total ? Math.round(t.completed / t.total * 100) : 0; return `<tr><td><div class="person-cell"><span class="avatar">${esc(initials(t.name))}</span><span class="person-name">${esc(t.name)}</span></div></td><td class="numeric">${number(t.total)}</td><td class="numeric">${number(t.prepared)}</td><td class="numeric">${number(t.completed)}</td><td>${t.overdue ? `<span class="due-warning">${number(t.overdue)} vencidas</span>` : '<span class="muted">Al día</span>'}</td><td><div class="team-progress"><div class="progress-track"><span style="width:${pct}%"></span></div><span>${pct}%</span></div></td><td><button class="btn small subtle" data-technician="${t.technicianId}">Ver pruebas ${icon('chevron')}</button></td></tr>`; }).join('')}</tbody></table></div>`}`;
}

export function timeline(events) {
  return `<div class="timeline">${events.map(e => `<article class="timeline-item"><div class="timeline-icon ${e.action === 'Complete' ? 'completed' : ''}">${icon(e.action === 'Comment' ? 'note' : e.action.includes('Undo') ? 'undo' : e.action === 'Complete' ? 'check' : 'history')}</div><div><b>${esc(actionName(e.action))}</b><p>${esc(e.reason)}</p><span class="timeline-time">${esc(e.actor)} · ${esc(time(e.at))}</span></div></article>`).join('')}</div>`;
}

function history(s) {
  return `<div class="card-title"><div><h2>Registro del día</h2><p>Cambios de la cola, marcas y notas. Se muestran hasta 500 eventos recientes de las asignaciones que puedes consultar.</p></div>${button('refresh', 'Actualizar', 'refresh', 'small', s.loading)}</div>${s.historyError ? `<div class="notice error"><p>${esc(s.historyError)}</p></div>` : s.events === null ? loading(s, 'Cargando actividad', 'Consultando el historial del laboratorio…') : !s.events.length ? empty('Aún no hay actividad registrada', 'Los cambios de la cola, marcas y notas aparecerán aquí.', 'history') : `<div class="history-list">${timeline(s.events)}</div>`}`;
}

function assignments(s) {
  if (!s.isAdministrator) return empty('Acceso reservado a administradores', 'El administrador gestiona las pruebas de cada usuario.', 'shield');
  if (!s.rules || !s.users) return s.loading ? loading(s, 'Cargando asignaciones', 'Consultando usuarios y sus pruebas asignadas…', 'assignments') : empty('Asignaciones no disponibles', 'Usa Actualizar para volver a consultar.', 'team');
  const candidates = physicalAssignmentUsers(s.users);
  const selected = candidates.find(u => u.id === s.assignmentUserId);
  const search = s.assignmentSearch.toLocaleLowerCase('es');
  const testSearch = s.assignmentTestSearch.toLocaleLowerCase('es');
  const users = candidates.filter(u => u.name.toLocaleLowerCase('es').includes(search));
  const own = s.rules.filter(r => r.technicianId === selected?.id && r.active);
  const ownTests = new Set(own.map(r => r.test));
  const shownRules = own.filter(r => r.test.toLocaleLowerCase('es').includes(testSearch));
  const shownTests = s.assignmentTests.filter(test => !ownTests.has(test) && test.toLocaleLowerCase('es').includes(testSearch));
  const blocked = s.busy || !!s.pending || s.loading || s.stale;
  return `
    <div class="assignment-workspace">
      <aside class="assignment-users" aria-label="Usuarios">
        <div class="assignment-users-heading"><h2>Usuarios</h2><span class="result-count">${number(candidates.length)}</span><span class="admin-only">${icon('shield')}Administración</span></div>
        <div class="assignment-search search-field">${icon('search')}<input id="assignment-search" type="search" value="${esc(s.assignmentSearch)}" placeholder="Buscar usuario…" aria-label="Buscar usuario" maxlength="200"></div>
        <div class="user-assignment-list">
          ${users.map(u => {
            const count = new Set(s.rules.filter(r => r.technicianId === u.id && r.active).map(r => r.test)).size;
            return `<button type="button" class="assignment-user ${u.id === selected?.id ? 'active' : ''}" id="assignment-user-${u.id}" data-assignment-user="${u.id}" aria-pressed="${u.id === selected?.id}"><span class="avatar">${esc(initials(u.name))}</span><span><b>${esc(u.name)}</b><small>${count ? `${number(count)} ${count === 1 ? 'prueba asignada' : 'pruebas asignadas'}` : 'Sin pruebas asignadas'}</small></span>${icon('chevron')}</button>`;
          }).join('') || '<p class="assignment-no-users">No hay usuarios que coincidan con la búsqueda.</p>'}
        </div>
        <div class="assignment-users-foot">${icon('shield')}Solo los administradores pueden cambiar estas asignaciones.</div>
      </aside>
      ${selected ? `
        <section class="user-assignment-panel" aria-label="Pruebas de ${esc(selected.name)}">
          <header class="assigned-user-heading">
            <span class="avatar">${esc(initials(selected.name))}</span>
            <div><h2>${esc(selected.name)}</h2><p>${esc(selected.department || 'Usuario')}<span>·</span>${number(ownTests.size)} pruebas asignadas</p></div>
            ${button('show-available', 'Agregar prueba', 'plus', 'primary', blocked)}
          </header>
          ${!selected.canView || !selected.canMark ? `<div class="notice assignment-permission-note">${icon('alert')}<p>No figuran permisos explícitos ${!selected.canView ? 'de consulta' : ''}${!selected.canView && !selected.canMark ? ' y ' : ''}${!selected.canMark ? 'de marcado' : ''}. Confirma su acceso efectivo en Accesos .</p></div>` : ''}
          <div class="assignment-tools">
            <div class="assignment-tabs" role="tablist" aria-label="Pruebas del usuario">
              <button type="button" role="tab" aria-selected="${s.assignmentTab === 'assigned'}" class="${s.assignmentTab === 'assigned' ? 'active' : ''}" id="assignment-tab-assigned" data-assignment-tab="assigned">Asignadas<span>${number(ownTests.size)}</span></button>
              <button type="button" role="tab" aria-selected="${s.assignmentTab === 'available'}" class="${s.assignmentTab === 'available' ? 'active' : ''}" id="assignment-tab-available" data-assignment-tab="available">Agregar prueba</button><span class="tab-indicator assignment-indicator" aria-hidden="true"></span>
            </div>
            <div class="search-field">${icon('search')}<input type="search" id="assignment-test-search" value="${esc(s.assignmentTestSearch)}" placeholder="Buscar prueba…" aria-label="Buscar prueba para este usuario" maxlength="250"></div>
          </div>
          <div class="assignment-grid-scroll">
            ${s.assignmentTab === 'assigned' ? shownRules.length ? `
              <div class="assignment-test-grid">${shownRules.map(rule => `
                <article class="assignment-test-card" data-assignment-rule="${rule.id}">
                  <div class="test-card-symbol">${icon('flask')}</div>
                  <div class="test-card-content"><h3>${esc(rule.test)}</h3></div>
                  <button type="button" class="remove-assignment" data-toggle-rule="${rule.id}" aria-label="Quitar ${esc(rule.test)} de ${esc(selected.name)}" ${blocked ? 'disabled' : ''}>${icon('close')}<span>Quitar</span></button>
                </article>`).join('')}</div>` : empty(own.length ? 'Sin coincidencias' : 'Todavía no tiene pruebas asignadas', own.length ? 'Prueba con otro nombre de prueba.' : 'Agrega las pruebas que realizará este usuario en la programación diaria.', 'flask', !own.length ? button('show-available', 'Agregar prueba', 'plus', 'primary', blocked) : '') : `
              <div class="catalogue-caption">${icon('flask')}Selecciona la prueba que quieres asignar a ${esc(selected.name)}.</div>
              ${shownTests.length ? `<div class="assignment-test-grid">${shownTests.map(test => {
                const assigned = own.filter(rule => rule.test === test);
                const complete = assigned.length > 0;
                return `<article class="assignment-test-card catalogue-card"><div class="test-card-symbol">${icon('flask')}</div><div class="test-card-content"><h3>${esc(test)}</h3><p>${assigned.length ? 'Asignada a este usuario' : 'Disponible para asignar'}</p></div><button type="button" class="btn small ${complete ? 'subtle' : ''}" data-add-test="${esc(test)}" ${blocked || complete ? 'disabled' : ''}>${icon(complete ? 'check' : 'plus')}${complete ? 'Asignada' : 'Agregar'}</button></article>`;
              }).join('')}</div>` : empty('Sin pruebas para mostrar', 'No hay coincidencias en los pendientes  ni en las asignaciones existentes.', 'search')}`}
          </div>
          <footer class="assignment-context-note">${icon('history')}Los cambios se reflejan automáticamente en la programación. Las marcas y el historial se conservan.</footer>
        </section>` : empty('Sin usuarios disponibles', 'Consulta el directorio de accesos  antes de crear asignaciones.', 'team')}
    </div>`;
}

function drawer(s) {
  const r = s.detail, blocked = s.busy || !!s.pending || s.stale || s.loading || s.detailOutOfView;
  const markButton = (action, label, symbol, cls = '') => `<button type="button" class="btn ${cls}" data-mark="${r.id}" data-mark-action="${action}" ${blocked ? 'disabled' : ''}>${icon(symbol)}${label}</button>`;
  return `<div class="drawer-backdrop" data-action="close-detail"></div><aside class="drawer" role="dialog" aria-modal="true" aria-labelledby="detail-title"><div class="drawer-head"><div class="eyebrow">FICHA DE TRABAJO</div><button class="icon-btn" id="close-detail" data-action="close-detail" aria-label="Cerrar detalle">${icon('close')}</button><h2 id="detail-title">${esc(r.job)}</h2><p>${esc(r.test)}</p>${repeatBadge(r)}<div class="detail-status">${stateLabel(r)}<span class="muted">${esc(date(s.day))}</span></div></div><div class="drawer-content">${s.detailOutOfView ? '<div class="notice error" role="alert"><p>Este ensayo dejó de aparecer en la consulta actual. La información de esta ficha puede haber cambiado. Conservamos tu nota sin guardar: cópiala antes de cerrar y busca el JOB en todos los estados.</p></div>' : ''}${r.canMark && !r.retired ? `<div class="detail-actions">${!r.completed ? `${!r.prepared ? markButton('Prepare', 'Preparar', 'prepared') : ''}${markButton('Complete', 'Completar trabajo', 'check', 'primary')}` : '<p>Trabajo completado por el laboratorio. Sigue en la cola hasta el check de Report List.</p>'}<details class="correction-menu"><summary>Corregir una marca</summary><p>Se solicitará el motivo y se conservará el historial.</p>${r.completed ? markButton('UndoComplete', 'Retirar completado', 'undo', 'small') : r.prepared ? markButton('UndoPrepare', 'Retirar preparación', 'undo', 'small') : '<span class="muted">Sin marcas para corregir.</span>'}</details></div>` : ''}<h3 class="section-label">INFORMACIÓN DEL ENSAYO</h3><dl class="detail-grid"><div><dt>Responsables</dt><dd>${r.assignments.map(a => `${esc(a.name)}${a.active ? '' : ' (anterior)'}`).join('<br>')}</dd></div><div><dt>Vencimiento</dt><dd class="${r.overdue && !r.retired ? 'due-warning' : ''}">${esc(date(r.dueDate))}${r.overdue && !r.retired ? ' · Vencida' : ''}</dd></div><div><dt>Servicio</dt><dd>${esc(r.service || 'No informado')}</dd></div><div><dt>Preparación</dt><dd>${r.prepared ? `${esc(r.preparedBy)}<span class="cell-sub">${esc(time(r.preparedAt))}</span>` : 'Pendiente'}</dd></div><div><dt>Completado</dt><dd>${r.completed ? `${esc(r.completedBy)}<span class="cell-sub">${esc(time(r.completedAt))}</span>` : 'Pendiente'}</dd></div></dl>${r.closingCandidate ? `<div class="notice">${icon('alert')}<p>Era la última prueba pendiente del JOB en la consulta. Esta marca no confirma el cierre del JOB.</p></div>` : ''}<h3 class="section-label">NOTAS E HISTORIAL</h3>${s.detailError ? `<div class="notice error"><p>${esc(s.detailError)}</p></div>` : s.detailEvents === null ? '<p class="muted">Cargando historial…</p>' : !s.detailEvents.length ? '<p class="muted">Sin eventos registrados.</p>' : timeline(s.detailEvents)}</div>${r.canMark ? `<form class="drawer-compose" id="comment-form"><label for="comment">Nota para el equipo</label><textarea id="comment" placeholder="Agrega una observación sobre este ensayo…" minlength="3" maxlength="2000" required ${blocked ? 'disabled' : ''}>${esc(s.draft)}</textarea><div><span>Queda registrada con tu usuario.</span><button class="btn primary small" type="submit" ${blocked ? 'disabled' : ''}>Guardar nota ${icon('chevron')}</button></div></form>` : ''}</aside>`;
}
