import { test } from 'node:test';
import assert from 'node:assert/strict';
import { isPhysicalDepartment, canAccessProgramming, physicalAssignmentUsers } from '../access.js';

test('Physical department accepts catalog spelling, accents and surrounding spaces only', () => {
  for (const name of ['Laboratorio Físico', 'Laboratorio fisico', ' LABORATORIO FÍSICO ']) assert.equal(isPhysicalDepartment(name), true);
  for (const name of [null, '', 'Laboratorio Químico', 'Administración', 'Físico', 'Laboratorio Físico Externo']) assert.equal(isPhysicalDepartment(name), false);
});
test('Ordinary physical users still need explicit view permission', () => {
  const user = { role: 'Usuario', department: 'Laboratorio Físico', permissions: ['planning.daily.view'] };
  assert.equal(canAccessProgramming(user), true);
  assert.equal(canAccessProgramming({ ...user, permissions: ['planning.daily.mark'] }), false);
  assert.equal(canAccessProgramming({ ...user, department: 'Laboratorio Analítico' }), false);
  assert.equal(canAccessProgramming({ ...user, department: null }), false);
});
test('Administrator retains complete entry regardless of department or explicit assignments', () => {
  assert.equal(canAccessProgramming({ role: 'Administrador', department: 'Administración', permissions: [] }), true);
  assert.equal(canAccessProgramming({ role: 'Administrador', department: null }), true);
});
test('Assignment candidates contain only physical department users, including physical administrators', () => {
  const candidates = [
    { id: 1, department: 'Laboratorio Físico', role: 'Usuario' },
    { id: 2, department: 'Administración', role: 'Administrador' },
    { id: 3, department: null },
    { id: 4, department: 'Laboratorio Fisico', role: 'Administrador' }
  ];
  assert.deepEqual(physicalAssignmentUsers(candidates).map(u => u.id), [1, 4]);
});
