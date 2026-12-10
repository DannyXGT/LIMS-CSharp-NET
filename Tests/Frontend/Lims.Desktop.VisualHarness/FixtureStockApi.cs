extern alias StockEngine;
using StockCalculator = StockEngine::Lims.Application.ReferencePreparations.StockCalculator;
using Lims.Contracts.ReferencePreparations;
using Lims.Desktop.Http;
using Lims.Contracts.Errors;
using Lims.Domain.ReferenceMaterials;

namespace Lims.Desktop.VisualHarness;

/// <summary>Fictitious UI data; calculations use the production application engine.</summary>
internal sealed class FixtureStockApi : IStockApiClient
{
    private static readonly string[] SearchTestCasNumbers = ["62-53-2", "95-53-4", "1146-65-2"];
    private ReferenceMaterial _source = new(Guid.NewGuid(), "4-Aminobiphenyl · validación", "92-67-1", "CRM-VALIDACIÓN",
        new ReferenceMethod(1, "Aminas aromáticas", true), 99.11m, "G1151231", "Marca de prueba", new DateOnly(2026, 1, 1),
        new DateOnly(2027, 6, 24), 250m, new ReferenceUnit(3, "Miligramo", "mg", true), 1, "Ambiente",
        new ReferenceLocation(1, "Laboratorio", true), 1, DateTimeOffset.UtcNow);
    public ReferenceMaterial Source => _source;
    public void UseVolumeBottle()
    {
        _source = new(Guid.NewGuid(), "O-Toluidine · prueba aislada", "95-53-4", "DRE-C17594800",
            new ReferenceMethod(1, "Azodyes", true), 99.29m, "G1475840", "Marca de prueba", new(2026, 1, 1),
            new(2030, 6, 5), 1, new ReferenceUnit(4, "Mililitro", "mL", true), 1, "20",
            new ReferenceLocation(1, "Laboratorio", true), 1, DateTimeOffset.UtcNow);
        Scene = "VolumeBottle";
    }
    private readonly List<StockDetail> _prepared = [];
    public Func<IEnumerable<StockSummary>>? CommercialRows { get; set; }
    public string Scene { get; set; } = "Default";
    public int CreateCalls { get; private set; }
    private IReadOnlyList<StockSource>? _pagedSources;
    public Task<ApiCallResult<IReadOnlyList<SolventOption>>> SolventsAsync(string? search, CancellationToken cancellationToken) => PersistentPreparationValidation.Enabled ? PersistentPreparationValidation.CatalogAsync(search, cancellationToken) : Task.FromResult(Ok<IReadOnlyList<SolventOption>>(
        [new(4, "Metanol", "MeOH", true, 3), new(3, "Acetonitrilo", "ACN", true, 2), new(8, "Agua", "H2O", true, 7)]));
    public Task<ApiCallResult<StockOptions>> OptionsAsync(CancellationToken cancellationToken) => Task.FromResult(Ok(new StockOptions(["mg/L", "g/L", "µg/L", "µg/mL"], ["mL", "L"])));
    public async Task<ApiCallResult<StockSourcePage>> SourcesAsync(string? search, int page, CancellationToken cancellationToken)
    {
        if (Scene == "VolumeSourceSearch") return Ok(new StockSourcePage([], page, 25, 0,
            [new("volume_inventory", 1), new("archived", 1)]));
        if (Scene != "PagedSourceSearch") return Ok(new StockSourcePage([Snapshot()], page, 25, 1, []));
        _pagedSources ??= Enumerable.Range(1, 30).Select(i => Snapshot() with
        {
            Id = Guid.NewGuid(), Name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Estándar de prueba {i:D2}"),
            CasNumber = null, CatalogNumber = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"TEST-{i:D2}")
        }).Concat(SearchTestCasNumbers.Select(cas => Snapshot() with
        {
            Id = Guid.NewGuid(), Name = "Patrón de prueba CAS " + cas, CasNumber = cas, Lot = "LOTE-ACTIVO-PRUEBA"
        })).ToArray();
        IEnumerable<StockSource> matching = _pagedSources;
        if (!string.IsNullOrWhiteSpace(search))
        {
            await Task.Delay(600, cancellationToken);
            matching = matching.Where(s => s.SearchDisplay.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        var rows = matching.ToArray();
        return Ok(new StockSourcePage(rows.Skip((page - 1) * 25).Take(25).ToArray(), page, 25, rows.Length, []));
    }
    public Task<ApiCallResult<StockCalculation>> PreviewAsync(StockCalculationRequest request, CancellationToken cancellationToken) => Task.FromResult(Ok(StockCalculator.Calculate(Source, request)));
    public Task<ApiCallResult<StockDetail>> CreateAsync(CreateStockRequest request, CancellationToken cancellationToken)
    {
        CreateCalls++;
        if (Scene == "DiagnosticSaveError") return Task.FromResult(new ApiCallResult<StockDetail>(false, null,
            new(ErrorCodes.UnexpectedError, "No se pudo guardar el Stock preparado. El servidor encontró un fallo interno.", "stock-diagnostic-fixture-123",
                Detail: "Paso: Leer el Stock guardado y sus movimientos para construir la respuesta\nInvalidOperationException: Sequence contains no elements\nMétodo: Lims.Infrastructure.Persistence.StockRepository.GetAsync"), 500));
        if (Scene == "NumericSaveError") return Task.FromResult(new ApiCallResult<StockDetail>(false, null,
            new(ErrorCodes.NumericValueOutOfRange, "No se pudo guardar el Stock preparado. El servidor no pudo leer o calcular un valor numérico con la precisión requerida. Si las cantidades y unidades son correctas, el administrador debe revisar la configuración de decimales de la API y la base de datos.", "stock-numeric-fixture-123"), 500));
        if (_prepared.Find(item => item.Preparation.Id == request.RequestId) is { } previous) return Task.FromResult(Ok(previous));
        var source = Snapshot();
        var calculation = StockCalculator.Calculate(Source, request.Calculation);
        var consumed = calculation.SourceVolumeTaken ?? calculation.ActualWeight!.Value;
        Source.Consume(consumed, 1, DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime));
        var code = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"STK-{request.PreparationDate:yyyyMMdd}-{_prepared.Count + 1:D3}");
        var summary = new StockSummary(request.RequestId, code, request.Name, source.Name, source.Lot,
            calculation.TargetConcentration, calculation.ActualConcentration!.Value, calculation.ConcentrationUnit,
            calculation.FinalVolume, calculation.FinalVolumeUnit, request.PreparationDate, "Usuario de prueba", "Active", calculation.ActualWeight!.Value, calculation.ActualWeightUnit, request.ExpirationDate, calculation.FinalVolume);
        var detail = new StockDetail(summary, source, calculation, new(Guid.NewGuid(), consumed, source.Unit,
            source.AvailableQuantity, Source.AvailableQuantity, "Usuario de prueba", DateTimeOffset.UtcNow), request.Notes,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Guid.NewGuid(), request.StorageTemperature, [], request.Compound,
            request.Solvents?.Select((s, i) => { var solvent = SolventsAsync(null, cancellationToken).Result.Value!.Single(c => c.Id == s.SolventId); return new StockSolventDetail(s.SolventId, solvent.Name, solvent.Abbreviation, s.Percent, i); }).ToArray(), request.CompositionBasis);
        _prepared.Add(detail);
        return Task.FromResult(Ok(detail));
    }
    public async Task<ApiCallResult<StockPage>> ListAsync(string? search, int page, CancellationToken cancellationToken, PreparationListFilter? filter = null)
    {
        if (Scene == "Loading") await Task.Delay(1800, cancellationToken);
        if (Scene == "Error") throw new HttpRequestException("Fixture: server unavailable");
        IEnumerable<StockSummary> rows = Scene == "Empty" ? [] : _prepared.Select(d => ForScene(d.Preparation));
        if (Scene != "Empty" && CommercialRows is not null) rows = rows.Concat(CommercialRows());
        if (!string.IsNullOrWhiteSpace(search)) rows = rows.Where(p => p.Code.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || p.SourceName.Contains(search, StringComparison.OrdinalIgnoreCase) || p.SourceLot.Contains(search, StringComparison.OrdinalIgnoreCase));
        if (filter?.Status is { Length: > 0 } status) rows = rows.Where(p => status == "Active" ? p.Status is "Active" or "Depleted" : p.Status == status);
        if (filter?.Availability is { Length: > 0 } availability) rows = rows.Where(p => availability switch { "Positive" => p.Availability.AvailableVolume > 0, "Low" => p.Availability.RemainingPercent is > 0 and <= 60, "Depleted" => p.Availability.IsDepleted, _ => true });
        if (!string.IsNullOrWhiteSpace(filter?.Method)) rows = rows.Where(p => "Aminas aromáticas".Contains(filter.Method, StringComparison.OrdinalIgnoreCase));
        var all = rows.ToArray();
        return Ok(new StockPage(all.Skip((page - 1) * 25).Take(25).ToArray(), page, 25, all.Length, true));
    }

    public Task<ApiCallResult<StockDetail>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var detail = _prepared.Single(item => item.Preparation.Id == id);
        return Task.FromResult(Ok(detail with { Preparation = ForScene(detail.Preparation), UsageHistory = [] }));
    }
    private StockSummary ForScene(StockSummary row) => Scene switch
    {
        "Low" => row with { AvailableVolume = row.FinalVolume * 0.5m },
        "Depleted" => row with { AvailableVolume = 0 },
        "Expired" => row with { Status = "Expired", ExpirationDate = new(2026, 1, 1), AvailableVolume = row.FinalVolume * 0.75m },
        "Unknown" => row with { AvailableVolume = null },
        _ => row
    };
    private StockSource Snapshot() => new(Source.Id, Source.Name, Source.CasNumber, Source.CatalogNumber, Source.Lot, Source.Brand,
        Source.Method.Name, Source.PurityPercent!.Value, Source.AvailableQuantity, Source.TotalQuantity, Source.Unit.Symbol, Source.ExpirationDate,
        Source.Location.Name, Source.Version);
    private static ApiCallResult<T> Ok<T>(T value) => new(true, value, null, 200);
}
