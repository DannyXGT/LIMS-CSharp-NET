import { test } from 'node:test';
import assert from 'node:assert/strict';
import { shell } from '../views.js';
import { createDailyApiFixture } from './fixtures/daily-api.js';

test('The last unchecked trial keeps both closing and overdue labels after the laboratory completes its work', async () => {
  const previousDocument = globalThis.document;
  globalThis.document = { documentElement: { dataset: { theme: 'light', density: 'compact' } } };
  try {
    const api = createDailyApiFixture('2026-12-15');
    const data = await api.request('/api/planning/daily?Day=2026-12-15');
    const row = data.items[0];
    row.completed = true; row.prepared = true; row.closingCandidate = true; row.overdue = true;
    const html = shell({ profile: api.profile, view: 'programming', day: '2026-12-15',
      data, filters: { technicianId: '', state: '', search: '' }, selected: new Set(),
      isAdministrator: true, canManage: true, canSupervise: true, canMark: true });
    const trial = html.split(`data-row="${row.id}"`)[1].split('</tr>')[0];
    assert.match(trial, /Cierre · Última pendiente/);
    assert.match(trial, /due-warning">Vencida/);
    assert.match(trial, /Pendiente de check en Report List/);
    assert.doesNotMatch(trial, /data-mark-action=/);
  } finally { globalThis.document = previousDocument; }
});

test('Assignments renders only Physical users even when a former API returns the full directory', () => {
  const previousDocument = globalThis.document;
  globalThis.document = { documentElement: { dataset: { theme: 'light', density: 'compact' } } };
  try {
    const api = createDailyApiFixture('2026-12-15');
    const html = shell({ profile: api.profile, view: 'assignments', day: '2026-12-15', data: null,
      filters: { technicianId: '', state: '', search: '' }, selected: new Set(),
      isAdministrator: true, canManage: true, canSupervise: true, canMark: true,
      users: [{ id: 1, name: 'Técnico Físico', department: 'Laboratorio Físico', canView: true, canMark: true },
        { id: 2, name: 'Administrador General', department: 'Administración' },
        { id: 3, name: 'Analista Químico', department: 'Laboratorio Químico' }],
      rules: [], assignmentUserId: 2, assignmentSearch: '', assignmentTestSearch: '', assignmentTests: [], assignmentTab: 'assigned' });
    assert.match(html, /Técnico Físico/);
    assert.doesNotMatch(html, /Administrador General|Analista Químico|data-assignment-user="2"|data-assignment-user="3"/);
    assert.match(html, /result-count">1<\/span>/);
  } finally { globalThis.document = previousDocument; }
});
