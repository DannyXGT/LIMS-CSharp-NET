// Test fixture only. Excluded from API publishing and operational packages.
import { ApiError, createRequestId } from '../../api.js';
export function createDailyApiFixture(day) {
  const technicians = ['Ana García', 'Diego Morales', 'Elena López', 'Mateo Pérez', 'Sofía Rivera', 'Tomás Castro'];
  const tests = ['CROCKING', 'TENSION & ELONGATION', 'SEAM STRENGTH', 'WASHING', 'ABRASION', 'PILLING MARTINDALE', 'PERSPIRATION', 'COLOR FASTNESS TO WATER'];
  const now = () => new Date().toISOString();
  const offsetDate = offset => { const d = new Date(`${day}T12:00:00Z`); d.setUTCDate(d.getUTCDate() + offset); return d.toISOString().slice(0, 10); };
  const rows = Array.from({ length: 42 }, (_, i) => {
    const completed = i > 33, prepared = completed || i % 3 === 0;
    const assignments = [{ technicianId: i % 6 + 1, name: technicians[i % 6], category: ['WASHING', 'PERSPIRATION', 'CROCKING', 'ABRASION', 'PILLING MARTINDALE', 'COLOR FASTNESS TO WATER'].includes(tests[i % 8]) ? 'Color' : 'Group', active: true }];
    if (i === 4 || i === 11) assignments.push({ technicianId: 2, name: technicians[1], category: assignments[0].category, active: true });
    return { id: `00000000-0000-4000-8000-${String(i + 1).padStart(12, '0')}`, executionId: `10000000-0000-4000-8000-${String(i + 1).padStart(12, '0')}`,
      job: `GUAT26${String(28041 + i).padStart(6, '0')}`, test: tests[i % 8], inDate: offsetDate(-1),
      executionType: i === 6 ? 'Reprocess:v1' : i === 9 ? 'Reanalysis:v1' : null,
      dueDate: offsetDate(i % 7 === 0 ? -2 : i % 5 === 0 ? -1 : i % 3),
      service: i % 9 === 0 ? 'EXPRESS' : 'REGULAR', closingCandidate: i % 11 === 0, overdue: i % 7 === 0 || i % 5 === 0,
      prepared, completed, retired: false, version: 0, preparedBy: prepared ? assignments[0].name : null, preparedAt: prepared ? now() : null,
      completedBy: completed ? assignments[0].name : null, completedAt: completed ? now() : null, assignments, canMark: true, comments: i === 3 ? 1 : 0 };
  });
  const events = rows.map(r => ({ id: createRequestId(), itemId: r.id, action: r.completed ? 'Complete' : r.prepared ? 'Prepare' : 'Scheduled', actor: r.preparedBy || 'Planificación · Demostración', at: now(), reason: r.completed ? 'Trabajo completado' : r.prepared ? 'Preparación registrada' : 'Programación del día publicada', before: '{}', after: '{}' }));
  events.unshift({ id: createRequestId(), itemId: rows[3].id, action: 'Comment', actor: 'Mateo Pérez', at: now(), reason: 'Muestras preparadas. Se continúa con la evaluación del ensayo durante el turno.', before: '{}', after: '{}' });
  let revision = 1;
  const requests = new Map();
  const rules = tests.map((test, i) => ({ id: createRequestId(), test, technicianId: i % 6 + 1, technician: technicians[i % 6], category: rows[i].assignments[0].category, active: true, version: 0 }));
  const profile = { id: 1, name: 'Alex · Demostración', email: 'demo@example.invalid', role: 'Administrador', permissions: ['planning.daily.view', 'planning.daily.mark', 'planning.daily.manage', 'planning.daily.supervise'] };
  return {
    profile,
    async logout() {},
    async request(path, { body } = {}) {
      const url = new URL(path, 'https://demo.invalid');
      const route = url.pathname.replace('/api/planning/daily', '');
      if (body?.requestId && requests.has(body.requestId)) return structuredClone(requests.get(body.requestId));
      let result;
      if ((route === '/rules' || route === '/user-rules') && body) {
        const index = rules.findIndex(r => r.id === body.id);
        const rule = { ...(index >= 0 ? rules[index] : {}), ...body, id: body.id || createRequestId(), version: (index >= 0 ? rules[index].version : -1) + 1, technician: technicians[body.technicianId - 1] };
        if (index >= 0) rules[index] = rule; else rules.push(rule);
        for (const row of rows.filter(r => r.test === rule.test)) {
          const assignment = row.assignments.find(a => a.technicianId === rule.technicianId);
          if (assignment) assignment.active = rule.active;
          else if (rule.active) row.assignments.push({ technicianId: rule.technicianId, name: rule.technician, active: true });
          row.retired = !row.assignments.some(a => a.active);
        }
        result = rule;
      } else if (route === '/rules') result = rules;
      else if (route === '/user-rules') result = rules.map(({ id, test, technicianId, technician, active, version }) => ({ id, test, technicianId, technician, active, version }));
      else if (route === '/assignment-tests') result = tests;
      else if (route === '/users') result = technicians.map((name, i) => ({ id: i + 1, name, department: 'Laboratorio físico', canView: true, canMark: true }));
      else if (route === '/legacy-assignments') result = rules.map(r => ({ test: r.test, technician: r.technician.toUpperCase(), category: r.category }));
      else if (route === '/events') result = events.filter(e => !url.searchParams.get('itemId') || e.itemId === url.searchParams.get('itemId'));
      else if (route === '/marks') {
        const selected = body.items.map(i => { const row = rows.find(r => r.id === i.id); if (!row || row.version !== i.version) throw new ApiError('La prueba cambió. Actualiza antes de registrar.', 409); return row; });
        for (const row of selected) {
          if (body.action === 'Prepare') { row.prepared = true; row.preparedBy = profile.name; row.preparedAt = now(); }
          if (body.action === 'Complete') { if (!row.prepared) { row.preparedBy = profile.name; row.preparedAt = now(); } row.prepared = true; row.completed = true; row.completedBy = profile.name; row.completedAt = now(); }
          if (body.action === 'UndoPrepare') { row.prepared = false; row.preparedBy = null; row.preparedAt = null; }
          if (body.action === 'UndoComplete') { row.completed = false; row.completedBy = null; row.completedAt = null; }
          row.version++; events.unshift({ id: createRequestId(), itemId: row.id, action: body.action, actor: profile.name, at: now(), reason: body.reason || (body.action === 'Complete' ? 'Trabajo completado' : 'Preparación registrada'), before: '{}', after: '{}' });
        }
        result = { ids: selected.map(r => r.id) };
      } else if (route.includes('/comments')) {
        const row = rows.find(r => r.id === route.split('/')[2]);
        if (row.version !== body.version) throw new ApiError('La prueba cambió. Actualiza antes de guardar la nota.', 409);
        row.version++; row.comments++;
        events.unshift({ id: createRequestId(), itemId: row.id, action: 'Comment', actor: profile.name, at: now(), reason: body.text, before: '{}', after: '{}' });
        result = { ids: [row.id] };
      } else if (route === '') {
        const q = url.searchParams;
        const currentDay = q.get('Day') || day;
        const scope = rows.filter(r => !r.retired && (r.inDate < currentDay || r.executionType) &&
          (!q.get('TechnicianId') || r.assignments.some(a => a.active && a.technicianId === Number(q.get('TechnicianId')))));
        const state = q.get('State'), search = (q.get('Search') || '').toLowerCase();
        const filtered = scope.filter(r => (state === 'Pending' ? !r.completed : state === 'Prepared' ? r.prepared && !r.completed : state === 'Completed' ? r.completed : state === 'Overdue' ? r.overdue && !r.completed : state === 'Retired' ? r.retired : true) && `${r.job} ${r.test} ${r.assignments.map(a => a.name).join(' ')}`.toLowerCase().includes(search));
        const page = Number(q.get('Page') || 1), pageSize = Number(q.get('PageSize') || 50);
        const team = technicians.map((name, i) => { const own = scope.filter(r => r.assignments.some(a => a.technicianId === i + 1)); return { technicianId: i + 1, name, total: own.length, prepared: own.filter(r => r.prepared && !r.completed).length, completed: own.filter(r => r.completed).length, overdue: own.filter(r => r.overdue && !r.completed).length }; }).filter(t => t.total);
        result = { items: filtered.slice((page - 1) * pageSize, page * pageSize), total: filtered.length, page, pageSize, summary: { total: scope.length, pending: scope.filter(r => !r.completed).length, prepared: scope.filter(r => r.prepared && !r.completed).length, completed: scope.filter(r => r.completed).length, overdue: scope.filter(r => r.overdue && !r.completed).length, retired: 0 }, team, publishedAt: now(), publishedBy: 'Sincronización · Demostración', revision, serverTime: now(), canManage: true, canSupervise: true };
      } else throw new ApiError('Operación no disponible en la demostración.', 400);
      if (body?.requestId) requests.set(body.requestId, structuredClone(result));
      return structuredClone(result);
    }
  };
}
