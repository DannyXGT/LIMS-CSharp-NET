namespace Lims.Contracts.ChemicalSupplies;

public sealed record ChemicalSupplyData(
    string MethodName, string ReagentName, string? CasNumber, string Manufacturer,
    string? ProductCode, string LotNumber, string? PurityGrade, string? Concentration,
    DateOnly ReceivedDate, DateOnly? OpenedDate, DateOnly? ManufacturerExpiryDate,
    DateOnly? AfterOpeningExpiryDate, decimal ReceivedQuantity, decimal AvailableQuantity,
    string Unit, string? StorageConditions, string? StorageLocation, string Status,
    string Responsible, string? Notes, string? Laboratory = null);

public static class ChemicalSupplyLaboratories
{
    public const string OrganicAnalytical = "Organic Analytical";
    public const string InorganicAnalytical = "Inorganic Analytical";
    public const string Chemical = "Chemical";
    public const string Microbiology = "Microbiology";
    public const string Wastewater = "Wastewater";
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly<string>(
        [OrganicAnalytical, InorganicAnalytical, Chemical, Microbiology, Wastewater]);
}

public static class ChemicalSupplyStatuses
{
    public const string Available = "Disponible";
    public const string Quarantine = "Cuarentena";
    public const string Depleted = "Agotado";
    public const string Expired = "Vencido";
    public const string Discarded = "Descartado";
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly<string>(
        [Available, Quarantine, Depleted, Expired, Discarded]);

    public static string Effective(ChemicalSupplyData data, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Status is Discarded or Quarantine) return data.Status;
        if (data.Status == Expired || data.ManufacturerExpiryDate < today || data.AfterOpeningExpiryDate < today) return Expired;
        return data.AvailableQuantity == 0 ? Depleted : data.Status;
    }
}

public sealed record ChemicalSupply(Guid Id, Guid Version, ChemicalSupplyData Data, string EffectiveStatus,
    Guid? ReplacedById, bool IsDeleted, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record ChemicalSupplyFilter(string? Method = null, string? Location = null, string? Expiry = null, string? Sort = null, string? Laboratory = null);
public sealed record ChemicalSupplyOverview(int Total, int Available, int ExpiringSoon, int Expired, int Quarantine, int Depleted);
public sealed record ChemicalSupplyPage(IReadOnlyList<ChemicalSupply> Items, int Page, int PageSize, int Total)
{
    public ChemicalSupplyOverview? Overview { get; init; }
    public IReadOnlyList<string> Methods { get; init; } = [];
    public IReadOnlyList<string> Locations { get; init; } = [];
    public DateOnly? AsOfDate { get; init; }
}
public sealed record SaveChemicalSupplyRequest(Guid Id, Guid Version, ChemicalSupplyData Data, string? Reason = null);
public sealed record ReplaceChemicalSupplyRequest(Guid Version, Guid ReplacementId, ChemicalSupplyData Data, string Reason);
public sealed record DeleteChemicalSupplyRequest(Guid Version, string Reason);
public sealed record ChemicalSupplyHistory(Guid Id, string Action, int ActorUserId, string ActorName,
    DateTimeOffset At, string? Reason, ChemicalSupplyData? Before, ChemicalSupplyData After);
