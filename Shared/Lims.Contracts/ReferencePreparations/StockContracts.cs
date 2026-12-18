using System.Text.Json.Serialization;
using Lims.Contracts.ReferenceMaterials;

namespace Lims.Contracts.ReferencePreparations;

public sealed record StockSource(
    Guid Id, string Name, string? CasNumber, string? CatalogNumber, string Lot, string Brand,
    string Method, decimal PurityPercent, decimal AvailableQuantity, decimal TotalQuantity,
    string Unit, DateOnly ExpirationDate, string Location, Guid Version, DateOnly? ReceivedDate = null)
{
    [JsonIgnore] public string SearchDisplay => $"{Name} · CAS {ReferenceMaterialPresentation.Optional(CasNumber)} · {Lot} · {ReferenceMaterialPresentation.Optional(CatalogNumber)}";
    [JsonIgnore] public string SelectionContext => $"CAS {ReferenceMaterialPresentation.Optional(CasNumber)} · Lote {Lot} · Disponible {AvailableDisplay}";
    [JsonIgnore] public string AvailableDisplay => StockPresentation.Quantity(AvailableQuantity, Unit);
    [JsonIgnore] public string PurityDisplay => ReferenceMaterialPresentation.Purity(PurityPercent);
    [JsonIgnore] public string ExpirationDisplay => ReferenceMaterialPresentation.Date(ExpirationDate);
    [JsonIgnore] public string AvailabilityPercentDisplay => ReferenceMaterialPresentation.Purity(AvailableQuantity / TotalQuantity * 100m);
    [JsonIgnore] public double AvailabilityPercent => (double)(AvailableQuantity / TotalQuantity * 100m);
    public override string ToString() => SearchDisplay;
}

public sealed record StockSourceExclusion(string Reason, int Count);
public sealed record StockSourcePage(IReadOnlyList<StockSource> Items, int Page, int PageSize, int TotalCount,
    IReadOnlyList<StockSourceExclusion>? Exclusions = null);
public sealed record StockOptions(IReadOnlyList<string> ConcentrationUnits, IReadOnlyList<string> FinalVolumeUnits);
public sealed record StockCalculationRequest(Guid SourceMaterialId, Guid SourceVersion,
    decimal TargetConcentration, string ConcentrationUnit, decimal FinalVolume, string FinalVolumeUnit,
    decimal? ActualWeight = null, string? ActualWeightUnit = null, decimal? SourceVolumeTaken = null);
public sealed record CreateStockRequest(Guid RequestId, string Name, StockCalculationRequest Calculation,
    DateOnly PreparationDate, string? Notes, DateOnly? ExpirationDate = null, string? StorageTemperature = null,
    string? Compound = null, IReadOnlyList<StockSolventInput>? Solvents = null, string? CompositionBasis = null);
public sealed record StockCalculation(
    decimal CalculatedWeight, decimal? ActualWeight, string SourceUnit, decimal AvailableQuantity,
    decimal? RemainingQuantity, decimal ShortfallQuantity, bool HasSufficientMaterial,
    decimal PurityPercent, decimal TargetConcentration, decimal? ActualConcentration, string ConcentrationUnit,
    decimal FinalVolume, string FinalVolumeUnit, string Formula, string? InventoryUnit = null, decimal? SourceVolumeTaken = null)
{
    [JsonIgnore] public decimal? DifferencePercent => (ActualConcentration - TargetConcentration) / TargetConcentration * 100m;
    [JsonIgnore] public string DifferenceDisplay => StockPresentation.Difference(DifferencePercent);
    [JsonIgnore] public string TargetDisplay => StockPresentation.Quantity(TargetConcentration, ConcentrationUnit);
    [JsonIgnore] public string CalculatedWeightUnit => SourceUnit;
    [JsonIgnore] public string ActualWeightUnit => SourceUnit;
    [JsonIgnore] public string ActualConcentrationUnit => ConcentrationUnit;
    [JsonIgnore] public string RequiredDisplay => StockPresentation.Quantity(CalculatedWeight, SourceUnit);
    [JsonIgnore] public string ConsumedDisplay => StockPresentation.Quantity(ActualWeight, SourceUnit);
    [JsonIgnore] public string AvailableDisplay => StockPresentation.Quantity(AvailableQuantity, InventoryUnit ?? SourceUnit);
    [JsonIgnore] public string RemainingDisplay => StockPresentation.Quantity(RemainingQuantity, InventoryUnit ?? SourceUnit);
    [JsonIgnore] public string ShortfallDisplay => StockPresentation.Quantity(ShortfallQuantity, InventoryUnit ?? SourceUnit);
    [JsonIgnore] public string FinalDisplay => StockPresentation.Quantity(FinalVolume, FinalVolumeUnit);
    [JsonIgnore] public string ConcentrationDisplay => StockPresentation.Quantity(ActualConcentration, ConcentrationUnit);
    [JsonIgnore] public string PurityDisplay => ReferenceMaterialPresentation.Purity(PurityPercent);
}

public sealed record StockSummary(Guid Id, string Code, string Name, string SourceName, string SourceLot,
    decimal? TargetConcentration, decimal ActualConcentration, string ConcentrationUnit,
    decimal FinalVolume, string FinalVolumeUnit, DateOnly PreparationDate, string PreparedBy, string Status,
    decimal? ActualWeight = 0, string ActualWeightUnit = "mg", DateOnly? ExpirationDate = null, decimal? AvailableVolume = null, bool IsCommercial = false)
{
    [JsonIgnore] public StockAvailability Availability => new(FinalVolume, FinalVolumeUnit, AvailableVolume);
    [JsonIgnore] public string OriginLabel => IsCommercial ? "Comercial" : "Interna";
    [JsonIgnore] public string EntryCodeDisplay => $"{Code} · {OriginLabel}";
    [JsonIgnore] public string WeightDisplay => StockPresentation.Quantity(ActualWeight, ActualWeightUnit);
    [JsonIgnore] public string ExpirationDisplay => ExpirationDate is { } date ? ReferenceMaterialPresentation.Date(date) : "No informada";
    [JsonIgnore] public string ConcentrationDisplay => StockPresentation.Quantity(ActualConcentration, ConcentrationUnit);
    [JsonIgnore] public string FinalDisplay => StockPresentation.Quantity(FinalVolume, FinalVolumeUnit);
    [JsonIgnore] public string DateDisplay => ReferenceMaterialPresentation.Date(PreparationDate);
    [JsonIgnore] public string StatusLabel => Status switch { "Active" or "Depleted" => "Vigente", "Expired" => "Vencido", "Archived" => "Archivado", _ => "No disponible" };
    [JsonIgnore] public string StatusTone => Status switch { "Active" or "Depleted" => "Success", "Expired" => "Danger", _ => "Neutral" };
    [JsonIgnore] public string InventoryLabel => !Availability.IsCalculated ? "Saldo no informado" : Availability.IsDepleted ? "Agotado" : Availability.RemainingPercent <= 60 ? "Disponibilidad baja" : "Con volumen";
    public override string ToString() => $"{Code} · {Name}";
}
public sealed record StockPage(IReadOnlyList<StockSummary> Items, int Page, int PageSize, int TotalCount, bool FiltersApplied = false);
public sealed record StockMovement(Guid Id, decimal Quantity, string Unit, decimal BalanceBefore,
    decimal BalanceAfter, string Actor, DateTimeOffset OccurredAt)
{
    [JsonIgnore] public string QuantityDisplay => StockPresentation.Quantity(Quantity, Unit);
    [JsonIgnore] public string BeforeDisplay => StockPresentation.Quantity(BalanceBefore, Unit);
    [JsonIgnore] public string AfterDisplay => StockPresentation.Quantity(BalanceAfter, Unit);
    [JsonIgnore] public string OccurredDisplay => ReferenceMaterialPresentation.LocalTimestamp(OccurredAt);
}
public sealed record StockDetail(StockSummary Preparation, StockSource Source, StockCalculation Calculation,
    StockMovement Consumption, string? Notes, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid Version,
    string? StorageTemperature = null, IReadOnlyList<PreparationUsage>? UsageHistory = null,
    string? Compound = null, IReadOnlyList<StockSolventDetail>? Solvents = null, string? CompositionBasis = null)
{
    [JsonIgnore] public string CompoundDisplay => ReferenceMaterialPresentation.Optional(Compound);
    [JsonIgnore] public string CompositionDisplay => StockSolventComposition.Summary(Solvents);
    [JsonIgnore] public string CreatedDisplay => ReferenceMaterialPresentation.LocalTimestamp(CreatedAt);
    [JsonIgnore] public string UpdatedDisplay => ReferenceMaterialPresentation.LocalTimestamp(UpdatedAt);
    [JsonIgnore] public string NotesDisplay => ReferenceMaterialPresentation.Optional(Notes);
}
