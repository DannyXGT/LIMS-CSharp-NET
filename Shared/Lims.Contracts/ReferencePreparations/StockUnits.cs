namespace Lims.Contracts.ReferencePreparations;

/// <summary>Explicit mass/volume conversions. ppm is not a mass concentration unit.</summary>
public static class StockUnits
{
    public static bool IsVolumeInventory(string unit) => unit is "mL" or "L";
    public static decimal MilligramsPerMassUnit(string unit) => unit switch
    {
        "g" => 1000m, "mg" => 1m, "µg" or "μg" or "ug" => 0.001m,
        _ => throw new ArgumentException("Seleccione una unidad de peso: g, mg o µg.", nameof(unit)),
    };
    public static decimal LitersPerVolumeUnit(string unit) => unit switch
    {
        "L" => 1m, "mL" => 0.001m,
        _ => throw new ArgumentException("Seleccione volumen en L o mL.", nameof(unit)),
    };
    public static decimal MilligramsPerLiter(string unit) => unit switch
    {
        "g/L" => 1000m, "mg/L" or "µg/mL" => 1m, "µg/L" => 0.001m,
        _ => throw new ArgumentException("Seleccione una unidad de concentración de masa admitida.", nameof(unit)),
    };
    public static decimal ConvertMass(decimal value, string from, string to) => value * MilligramsPerMassUnit(from) / MilligramsPerMassUnit(to);
    public static decimal ConvertVolume(decimal value, string from, string to) => value * LitersPerVolumeUnit(from) / LitersPerVolumeUnit(to);
    public static StockCalculation Calculate(decimal purity, decimal available, string sourceUnit, StockCalculationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.TargetConcentration, "concentración objetivo");
        Validate(request.FinalVolume, "volumen final");
        if (purity is <= 0 or > 100) throw new ArgumentException("La pureza debe estar entre 0 y 100 %.", nameof(purity));
        var liters = request.FinalVolume * LitersPerVolumeUnit(request.FinalVolumeUnit);
        var concentrationFactor = MilligramsPerLiter(request.ConcentrationUnit);
        var volumeInventory = IsVolumeInventory(sourceUnit);
        var weightUnit = volumeInventory ? "mg" : sourceUnit;
        if (!volumeInventory && request.SourceVolumeTaken is not null)
            throw new ArgumentException("El volumen utilizado solo corresponde a inventario en mL o L.");
        if (request.SourceVolumeTaken is { } sourceVolume) Validate(sourceVolume, "volumen utilizado del frasco");
        var massFactor = MilligramsPerMassUnit(weightUnit);
        var calculated = request.TargetConcentration * concentrationFactor * liters / (purity / 100m) / massFactor;
        decimal? actual = null;
        decimal? real = null;
        if (request.ActualWeight is { } weight)
        {
            Validate(weight, "peso tomado");
            actual = ConvertMass(weight, request.ActualWeightUnit ?? weightUnit, weightUnit);
            // Reject unrepresentable debits at the existing balance/ledger precision. Never silently round a physical measurement.
            Validate(actual.Value, "peso tomado convertido a la unidad del estándar");
            real = actual * massFactor * (purity / 100m) / liters / concentrationFactor;
            if (real is <= 0 or >= 1000000000000m) throw new ArgumentException("La concentración real queda fuera del rango admitido.");
        }
        if (calculated is <= 0 or >= 1000000000000m) throw new ArgumentException("El peso a tomar queda fuera del rango admitido.");
        // Mass determines concentration; a separately measured volume determines the
        // debit of a volume-based bottle. Never assume a density or equate mg with mL.
        var needed = volumeInventory ? request.SourceVolumeTaken : actual ?? calculated;
        return new(calculated, actual, weightUnit, available, actual is null || needed is null ? null : Math.Max(0, available - needed.Value),
            needed is null ? 0 : Math.Max(0, needed.Value - available), needed is not null && needed <= available, purity, request.TargetConcentration, real,
            request.ConcentrationUnit, request.FinalVolume, request.FinalVolumeUnit,
            "Peso a tomar = C × V ÷ pureza; concentración real = peso tomado × pureza ÷ V (unidades convertidas)",
            volumeInventory ? sourceUnit : null, request.SourceVolumeTaken);
    }
    private static void Validate(decimal value, string name)
    {
        if (value <= 0 || value >= 1000000000000m || decimal.Round(value, 6) != value)
            throw new ArgumentException($"El valor de {name} debe ser positivo, menor que un billón y tener hasta seis decimales.");
    }
}
