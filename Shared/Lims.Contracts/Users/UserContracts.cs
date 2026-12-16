using Lims.Contracts.Permissions;
using Lims.Contracts.Planning;
using Lims.Contracts.Physical;
using Lims.Contracts.DailyProgramming;

namespace Lims.Contracts.Users;

public sealed record UserOption(int Id, string Name);
public sealed record UserAdministrationOptions(IReadOnlyList<UserOption> Roles, IReadOnlyList<UserOption> Departments,
    IReadOnlyList<PermissionDefinition> Permissions);
public sealed record ManagedUser(int Id, string Name, string Email, int? RoleId, string Role, int? DepartmentId,
    string Department, bool IsActive, DateTime CreatedAt, IReadOnlyList<string> Permissions, string Version);
public sealed record ManagedUserPage(IReadOnlyList<ManagedUser> Items, int Page, int Total);
public sealed record SaveUserRequest(string Name, string Email, int RoleId, int DepartmentId, bool IsActive,
    IReadOnlyList<string> Permissions, string? Password = null, string? Version = null);
public sealed record ArchiveUserRequest(string Version);
public sealed record UserAdministrationHistory(Guid Id, string Action, string Actor, DateTimeOffset At, string? Before, string After, bool PasswordChanged);
public sealed record UserAdministrationHistoryPage(IReadOnlyList<UserAdministrationHistory> Items, int Page, int Total);

// React module keys stay in usuarios_permisos. Native individual supply permissions keep their own matrix.
public static class UserModuleCatalog
{
    public static IReadOnlyList<PermissionDefinition> All { get; } = Array.AsReadOnly<PermissionDefinition>([
        new("home", "LIMS React", "Inicio"), new("planificacion", "LIMS React", "Planificación"),
        new("programacion", "LIMS React", "Programación"),
        new("dashboard_laboratorio_analitico", "LIMS React", "Dashboard Laboratorio Analítico"),
        new("programacion_analitica", "LIMS React", "Programación Laboratorio Analítico"),
        new("programacion_analitica_legacy", "LIMS React", "Programación Laboratorio Analítico legacy"),
        new("worksheet_import", "LIMS React", "Importar worksheet"),
        new("dashboard_laboratorio_quimico", "LIMS React", "Dashboard Laboratorio Químico"),
        new("programacion_quimica", "LIMS React", "Programación Laboratorio Químico"),
        new("programacion_dashboard", "LIMS React", "Dashboard Planificación"),
        new("search_multiple", "LIMS React", "Búsqueda múltiple"), new("emergencias", "LIMS React", "Emergencias"),
        new("report_list", "LIMS React", "Report List"), new("jobs_cierres", "LIMS React", "Jobs de cierres"),
        new("analytical_closures", "LIMS React", "Cierres analíticos"), new("pendiente_muestras", "LIMS React", "Pendiente Muestras"),
        new("rechazos_registro", "LIMS React", "Rechazos Registro"), new("rechazos_dashboard", "LIMS React", "Rechazos Dashboard"),
        new("rechazos_consulta", "LIMS React", "Rechazos Consulta"), new("rechazos_seguimiento", "LIMS React", "Rechazos Seguimiento"),
        new("rechazos_area_tecnica", "LIMS React", "Rechazos Área Técnica"), new("rechazos_confirmacion", "LIMS React", "Rechazos Confirmación"),
        new("inward_form", "LIMS React", "Inward Form"), new("inward_reception_form", "LIMS React", "Inward Recepción"),
        new("inward_reception_table", "LIMS React", "Tabla Inward Recepción"), new("users", "LIMS React", "Usuarios"),
        new("rechazos", "Compatibilidad React", "Rechazos (legacy)"),
        new("rechazos_consulta_dashboard", "Compatibilidad React", "Dashboard de Rechazos (alias consulta)"),
        new("dashboard_rechazos", "Compatibilidad React", "Dashboard de Rechazos (alias)"),
        new("dashboard_rechazos_consulta", "Compatibilidad React", "Dashboard de Rechazos (alias de consulta)"),
        new("dashboard_rechazos_kpi", "Compatibilidad React", "Dashboard de Rechazos (alias KPI)"),
        new(PlanningPermissions.View, "Planificación", "Consultar Jobs y Planificación"),
        new(PlanningPermissions.Import, "Planificación", "Importar datos"),
        new(PlanningPermissions.EditWip, "Planificación", "Editar WIP y gestiones"),
        new(PlanningPermissions.ManualTests, "Planificación", "Agregar pruebas manuales"),
        new(PlanningPermissions.Equivalences, "Planificación", "Gestionar equivalencias"),
        new(PlanningPermissions.ReportMark, "Planificación", "Digitar Report List"),
        new(PlanningPermissions.ReportReview, "Planificación", "Revisar Report List y cierres"),
        .. PhysicalPermissions.All.Select(code => new PermissionDefinition(code, "Laboratorio Físico", PhysicalPermissions.Label(code))),
        .. DailyProgrammingPermissions.All.Select(code => new PermissionDefinition(code, "Programación diaria", DailyProgrammingPermissions.Label(code)))
    ]);
}
