namespace Lims.Contracts.Physical;

public static class PhysicalDepartmentAccess
{
    public static bool IsPhysicalDepartment(string? department) =>
        string.Equals(department?.Trim(), "Laboratorio Físico", StringComparison.OrdinalIgnoreCase)
        || string.Equals(department?.Trim(), "Laboratorio Fisico", StringComparison.OrdinalIgnoreCase);

    public static bool CanEnter(string role, string? department) => role == "Administrador" || IsPhysicalDepartment(department);

    public static bool IsScopedPermission(string code) => code.StartsWith("physical.", StringComparison.Ordinal)
        || code.StartsWith("planning.daily.", StringComparison.Ordinal);

    public static bool AllowsPermission(string code, string role, string? department) =>
        !IsScopedPermission(code) || CanEnter(role, department);
}
