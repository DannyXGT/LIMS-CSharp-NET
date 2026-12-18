namespace Lims.Contracts.Permissions;

public sealed record PermissionDefinition(string Code, string Module, string Name);
public static class PermissionCatalog
{
    public const string DepartmentName = "Laboratorio Analítico";
    public const string Replace = "reference_materials.replace";
    public const string ChemicalSuppliesView = "chemical_supplies.view";
    public const string ChemicalSuppliesCreate = "chemical_supplies.create";
    public const string ChemicalSuppliesEdit = "chemical_supplies.edit";
    public const string ChemicalSuppliesDelete = "chemical_supplies.delete";
    public const string ChemicalSuppliesReplace = "chemical_supplies.replace";
    public const string StockView = "stock.view";
    public const string StockCreate = "stock.create";
    public const string IntermediateView = "intermedia.view";
    public const string IntermediateCreate = "intermedia.create";
    public const string CurveView = "curva.view";
    public const string CurveCreate = "curva.create";
    public const string AqsView = "aqs.view";
    public const string AqsCreate = "aqs.create";
    public static string PreparationEdit(string kind) => kind switch
    {
        "Stock" => "stock.edit", "Intermedia" => "intermedia.edit", "Curva" => "curva.edit", "AQS" => "aqs.edit",
        _ => throw new ArgumentException("Tipo de preparación inválido.", nameof(kind))
    };
    public static string PreparationArchive(string kind) => kind switch
    {
        "Stock" => "stock.archive", "Intermedia" => "intermedia.archive", "Curva" => "curva.archive", "AQS" => "aqs.archive",
        _ => throw new ArgumentException("Tipo de preparación inválido.", nameof(kind))
    };
    public const string AlertsView = "alerts.view";
    public const string AlertsManage = "alerts.manage";
    public const string NotificationsConfigure = "notifications.configure";
    public const string DeliveryHistory = "notifications.history";
    public static IReadOnlyList<PermissionDefinition> All { get; } = Array.AsReadOnly<PermissionDefinition>([
        new(ChemicalSuppliesView, "Suministros químicos", "Consultar suministros químicos"),
        new(ChemicalSuppliesCreate, "Suministros químicos", "Registrar suministros químicos"),
        new(ChemicalSuppliesEdit, "Suministros químicos", "Editar suministros químicos"),
        new(ChemicalSuppliesDelete, "Suministros químicos", "Eliminar suministros químicos"),
        new(ChemicalSuppliesReplace, "Suministros químicos", "Reemplazar suministros químicos"),
        new("reference_materials.view", "Estándares", "Consultar estándares"),
        new("reference_materials.create", "Estándares", "Registrar estándares"),
        new("reference_materials.edit", "Estándares", "Editar estándares"),
        new("reference_materials.archive", "Estándares", "Archivar estándares"),
        new(Replace, "Estándares", "Reemplazar estándares"),
        new(StockView, "Stock", "Consultar Stock"), new(StockCreate, "Stock", "Registrar Stock"),
        new(IntermediateView, "Intermedia", "Consultar Intermedia"), new(IntermediateCreate, "Intermedia", "Registrar Intermedia"),
        new(CurveView, "Curva", "Consultar Curva"), new(CurveCreate, "Curva", "Registrar Curva"),
        new(AqsView, "AQS", "Consultar AQS"), new(AqsCreate, "AQS", "Registrar AQS"),
        new("stock.edit", "Stock", "Editar Stock"), new("stock.archive", "Stock", "Borrar Stock (archivar)"),
        new("intermedia.edit", "Intermedia", "Editar Intermedia"), new("intermedia.archive", "Intermedia", "Borrar Intermedia (archivar)"),
        new("curva.edit", "Curva", "Editar Curva"), new("curva.archive", "Curva", "Borrar Curva (archivar)"),
        new("aqs.edit", "AQS", "Editar AQS"), new("aqs.archive", "AQS", "Borrar AQS (archivar)"),
        new(AlertsView, "Alertas", "Consultar alertas"), new(AlertsManage, "Alertas", "Gestionar alertas"),
        new(NotificationsConfigure, "Alertas", "Configurar notificaciones"), new(DeliveryHistory, "Alertas", "Consultar historial de envíos")]);
}
public sealed record PermissionUser(int Id, string Name, string Email, string Role, string Department)
{
    // WinUI's default item automation peer uses ToString for the accessible row name.
    public override string ToString() => Name;
}
public sealed record PermissionUsers(IReadOnlyList<PermissionUser> Items, bool DepartmentExists);
public sealed record UserPermissionState(PermissionUser User, IReadOnlyList<string> Permissions, Guid Version, bool IsConfigured);
public sealed record SavePermissionsRequest(IReadOnlyList<string> Permissions, Guid Version);
public sealed record PermissionHistory(string Permission, string User, string Actor, string Action, bool Before, bool After, DateTimeOffset At);
public sealed record PermissionHistoryPage(IReadOnlyList<PermissionHistory> Items, int Page, int Total);
public sealed record EffectivePermissions(string Role, IReadOnlyList<string> Permissions, bool IndividualEnforcement)
{
    public string? Department { get; init; }
}
