using System.Text.Json;
using Lims.Contracts.ChemicalSupplies;
using Lims.Desktop.Http;
using Lims.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private ChemicalSuppliesPage? _chemicalPage;
    private readonly ChemicalFixtureApi _chemicalApi = new();
    private async Task ShowChemicalSuppliesAsync(JsonElement data)
    {
        var width = data.TryGetProperty("width", out var w) ? w.GetInt32() : 1280;
        var height = data.TryGetProperty("height", out var h) ? h.GetInt32() : 800;
        _window!.AppWindow.Resize(new SizeInt32(width, height));
        _chemicalApi.Empty = data.TryGetProperty("empty", out var empty) && empty.GetBoolean();
        _chemicalApi.Fail = data.TryGetProperty("error", out var error) && error.GetBoolean();
        _shell!.SelectWorkspace("laboratory");
        ((NavigationView)_shell.FindName("MainNavigation")).SelectedItem = _shell.FindName("ChemicalSuppliesItem");
        await Task.Delay(700);
        _chemicalPage!.UpdateLayout();
        var list = VisualDescendants<ListView>(_chemicalPage).Single();
        list.SelectedIndex = list.Items.Count > 0 ? 0 : -1;
        await Task.Delay(150);
        await SaveClosureImage((FrameworkElement)_window.Content, $"chemical-supplies-{width}.png");
        if (data.TryGetProperty("editor", out var editor) && editor.GetBoolean())
        {
            var form = new ChemicalSupplyEditor(ChemicalFixtureApi.Data, "Nuevo suministro químico · DATOS FICTICIOS", false, false, _chemicalPage.XamlRoot);
            _ = form.ShowAsync();
            await Task.Delay(400);
            if (!form.ReadValue() || form.Value != ChemicalFixtureApi.Data) throw new InvalidOperationException("The chemical supply form did not preserve its fields and laboratory.");
            var laboratory = VisualDescendants<ComboBox>(form).Single(x => Equals(x.Header, "Laboratorio *"));
            if (!laboratory.Items.Cast<string>().SequenceEqual(ChemicalSupplyLaboratories.All)) throw new InvalidOperationException("Laboratory catalog mismatch.");
            laboratory.SelectedIndex = -1;
            if (form.ReadValue()) throw new InvalidOperationException("The form accepted a missing laboratory.");
            foreach (var option in ChemicalSupplyLaboratories.All)
            {
                laboratory.SelectedItem = option;
                if (!form.ReadValue() || form.Value != ChemicalFixtureApi.Data with { Laboratory = option })
                    throw new InvalidOperationException("The form did not preserve the selected laboratory.");
            }
            laboratory.SelectedItem = ChemicalFixtureApi.Data.Laboratory;
            foreach (var message in VisualDescendants<InfoBar>(form)) message.IsOpen = false;
            await Task.Delay(150);
            await SaveClosureImage(form, $"chemical-supply-form-{width}.png");
        }
        File.WriteAllText(Path.Combine(_directory, $"chemical-supplies-{width}.json"), JsonSerializer.Serialize(new
        {
            Boundary = "Real WinUI module inside existing Shell; fixture data and synthetic session, no production server",
            Width = _chemicalPage.ActualWidth, Height = _chemicalPage.ActualHeight, Scale = _chemicalPage.XamlRoot.RasterizationScale,
            Rows = list.Items.Count, Visible = _chemicalPage.ActualHeight > 0,
            Buttons = VisualDescendants<Button>(_chemicalPage).Where(x => x.Content is string).Select(x => new { Text = (string)x.Content, x.IsEnabled })
        }, ReportOptions));
    }

    private sealed class ChemicalFixtureApi : IChemicalSuppliesApiClient
    {
        public bool Empty { get; set; }
        public bool Fail { get; set; }
        public static readonly ChemicalSupplyData Data = new("Análisis de prueba", "Metanol · Datos de prueba", "67-56-1", "Fabricante de prueba", "MET-001", "PRUEBA-001", "HPLC", "99.9 %", new(2026, 11, 25), null, new(2027, 11, 25), null, 1000, 750.125m, "mL", "Protegido de la luz", "Gabinete de inflamables", ChemicalSupplyStatuses.Available, "Usuario de prueba", "Solo validación visual", ChemicalSupplyLaboratories.OrganicAnalytical);
        private readonly List<ChemicalSupply> _rows = CreateRows();
        private readonly Dictionary<Guid, List<ChemicalSupplyHistory>> _events = [];
        public ChemicalFixtureApi()
        {
            foreach (var row in _rows) Record(row, "Registro", null, "Ingreso de prueba");
        }
        private static List<ChemicalSupply> CreateRows()
        {
            var today = ChemicalSupplyPresentation.Today;
            var variants = new[]
            {
                Data,
                Data with { ReagentName = "Acetonitrilo · Prueba", CasNumber = null, LotNumber = "PRUEBA-002", MethodName = "Cromatografía · Prueba", ReceivedDate = today.AddDays(-100), OpenedDate = today.AddDays(-60), AfterOpeningExpiryDate = today.AddDays(12), AvailableQuantity = 180 },
                Data with { ReagentName = "Ácido nítrico · Prueba", CasNumber = null, LotNumber = "PRUEBA-003", MethodName = "Metales · Prueba", PurityGrade = "Trace Analysis", Status = ChemicalSupplyStatuses.Quarantine, StorageLocation = "Gabinete de ácidos", AvailableQuantity = 950 },
                Data with { ReagentName = "Etanol · Prueba", CasNumber = null, LotNumber = "PRUEBA-004", ManufacturerExpiryDate = today.AddDays(-8), ReceivedDate = today.AddDays(-90), AvailableQuantity = 400 },
                Data with { ReagentName = "Hidróxido de sodio · Prueba", CasNumber = null, LotNumber = "PRUEBA-005", Unit = "g", PurityGrade = "ACS", StorageLocation = "Gabinete de bases", AvailableQuantity = 225 },
                Data with { ReagentName = "Tolueno · Prueba", CasNumber = null, LotNumber = "PRUEBA-006", AvailableQuantity = 0, Status = ChemicalSupplyStatuses.Depleted },
                Data with { ReagentName = "Solución de control · Prueba", CasNumber = null, LotNumber = "PRUEBA-007", PurityGrade = "LC-MS", ManufacturerExpiryDate = null, Concentration = "10 mg/L", StorageLocation = "Refrigerador de reactivos", StorageConditions = "Refrigerado" },
                Data with { ReagentName = "Reactivo descartado · Prueba", CasNumber = null, LotNumber = "PRUEBA-008", Status = ChemicalSupplyStatuses.Discarded, AvailableQuantity = 100 },
            };
            return variants.Select((d, i) => new ChemicalSupply(Guid.NewGuid(), Guid.NewGuid(), d, ChemicalSupplyStatuses.Effective(d, today), null, false, DateTimeOffset.UtcNow.AddMinutes(-i), DateTimeOffset.UtcNow)).ToList();
        }
        public Task<ApiCallResult<ChemicalSupplyPage>> ListAsync(string? search, string? status, bool includeDeleted, int page, CancellationToken ct, ChemicalSupplyFilter? filter = null)
        {
            if (Fail) return Task.FromResult(new ApiCallResult<ChemicalSupplyPage>(false, null, new("UnexpectedError", "No se pudo conectar con el servidor de prueba. Reintenta la consulta.", "fixture"), 503));
            var today = ChemicalSupplyPresentation.Today;
            var query = (Empty ? [] : _rows).Where(x => includeDeleted || !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => ChemicalSupplyFields.Values(x.Data).Values.Any(v => v.Contains(search, StringComparison.OrdinalIgnoreCase)));
            if (!string.IsNullOrWhiteSpace(filter?.Laboratory)) query = query.Where(x => x.Data.Laboratory == filter.Laboratory);
            var methods = query.Select(x => x.Data.MethodName).Distinct().Order().ToArray();
            var locations = query.Select(x => x.Data.StorageLocation).OfType<string>().Distinct().Order().ToArray();
            if (!string.IsNullOrWhiteSpace(filter?.Method)) query = query.Where(x => x.Data.MethodName == filter.Method);
            if (!string.IsNullOrWhiteSpace(filter?.Location)) query = query.Where(x => x.Data.StorageLocation == filter.Location);
            var all = query.Where(x => !x.IsDeleted).ToArray();
            bool Soon(ChemicalSupply x) => x.EffectiveStatus == ChemicalSupplyStatuses.Available && ChemicalSupplyPresentation.EffectiveExpiry(x.Data) is { } date && date >= today && date <= today.AddDays(30);
            var summary = new ChemicalSupplyOverview(all.Length, all.Count(x => x.EffectiveStatus == ChemicalSupplyStatuses.Available), all.Count(Soon), all.Count(x => x.EffectiveStatus == ChemicalSupplyStatuses.Expired), all.Count(x => x.EffectiveStatus == ChemicalSupplyStatuses.Quarantine), all.Count(x => x.EffectiveStatus == ChemicalSupplyStatuses.Depleted));
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.EffectiveStatus == status);
            if (filter?.Expiry == "soon") query = query.Where(Soon);
            if (filter?.Expiry == "missing") query = query.Where(x => ChemicalSupplyPresentation.EffectiveExpiry(x.Data) is null);
            query = filter?.Sort switch { "name" => query.OrderBy(x => x.Data.ReagentName), "expiry" => query.OrderBy(x => ChemicalSupplyPresentation.EffectiveExpiry(x.Data) ?? DateOnly.MaxValue), _ => query.OrderByDescending(x => x.CreatedAt) };
            var rows = query.ToArray();
            return Task.FromResult(new ApiCallResult<ChemicalSupplyPage>(true, new(rows.Skip((page - 1) * 25).Take(25).ToArray(), page, 25, rows.Length) { Overview = summary, Methods = methods, Locations = locations, AsOfDate = today }, null, 200));
        }
        public Task<ApiCallResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(new ApiCallResult<ChemicalSupply>(true, _rows.Single(x => x.Id == id), null, 200));
        public Task<ApiCallResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct) => Task.FromResult(new ApiCallResult<IReadOnlyList<ChemicalSupplyHistory>>(true, _events.GetValueOrDefault(id, []).OrderByDescending(x => x.At).ToArray(), null, 200));
        public Task<ApiCallResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, CancellationToken ct)
        {
            var row = new ChemicalSupply(request.Id, Guid.NewGuid(), request.Data, ChemicalSupplyStatuses.Effective(request.Data, ChemicalSupplyPresentation.Today), null, false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            _rows.Add(row); Record(row, "Registro", null, null); return GetAsync(row.Id, ct);
        }
        public Task<ApiCallResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, CancellationToken ct)
        {
            var index = _rows.FindIndex(x => x.Id == id); var before = _rows[index];
            if (before.Version != request.Version) return Conflict();
            _rows[index] = before with { Data = request.Data, Version = Guid.NewGuid(), UpdatedAt = DateTimeOffset.UtcNow, EffectiveStatus = ChemicalSupplyStatuses.Effective(request.Data, ChemicalSupplyPresentation.Today) };
            Record(_rows[index], "Edición", before.Data, request.Reason); return GetAsync(id, ct);
        }
        public async Task<ApiCallResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, CancellationToken ct)
        {
            var index = _rows.FindIndex(x => x.Id == id); var before = _rows[index];
            if (before.Version != request.Version) return await Conflict();
            _rows[index] = before with { Data = before.Data with { Status = ChemicalSupplyStatuses.Discarded }, EffectiveStatus = ChemicalSupplyStatuses.Discarded, ReplacedById = request.ReplacementId, Version = Guid.NewGuid() };
            Record(_rows[index], "Reemplazo", before.Data, request.Reason);
            return await CreateAsync(new(request.ReplacementId, Guid.Empty, request.Data), ct);
        }
        public Task<ApiCallResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, CancellationToken ct)
        {
            var index = _rows.FindIndex(x => x.Id == id); var before = _rows[index];
            if (before.Version != request.Version) return Conflict();
            _rows[index] = before with { IsDeleted = true, Version = Guid.NewGuid(), UpdatedAt = DateTimeOffset.UtcNow };
            Record(_rows[index], "Eliminación", before.Data, request.Reason); return GetAsync(id, ct);
        }
        private void Record(ChemicalSupply row, string action, ChemicalSupplyData? before, string? reason)
        {
            if (!_events.TryGetValue(row.Id, out var history)) { history = []; _events[row.Id] = history; }
            history.Add(new(Guid.NewGuid(), action, 1, "Usuario de prueba", DateTimeOffset.UtcNow, reason, before, row.Data));
        }
        private static Task<ApiCallResult<ChemicalSupply>> Conflict() => Task.FromResult(new ApiCallResult<ChemicalSupply>(false, null, new("Conflict", "El registro cambió; actualiza la tabla.", "fixture"), 409));
    }
}
