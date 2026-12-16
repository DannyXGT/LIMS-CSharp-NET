export function isPhysicalDepartment(department) {
  return ['laboratorio físico', 'laboratorio fisico'].includes(String(department ?? '').trim().toLocaleLowerCase('es'));
}

export function canAccessProgramming(profile) {
  return profile?.role === 'Administrador'
    || isPhysicalDepartment(profile?.department) && profile?.permissions?.includes('planning.daily.view') === true;
}

export function physicalAssignmentUsers(users) {
  return users.filter(user => isPhysicalDepartment(user.department));
}
