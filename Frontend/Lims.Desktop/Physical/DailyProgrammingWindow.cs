using System.Globalization;
using Lims.Contracts.DailyProgramming;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

public sealed class DailyProgrammingWindow : Window, IDisposable
{
    private readonly PlanningApiClient _api;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly PlanningSheetGrid _sheet = new(true, "Programación diaria del laboratorio", 37, 42, 13) { ShowHeaderFilters = false, ShowHeaderSort = false };
    private readonly LimsDatePicker _day = new() { Date = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)), Width = 180 };
    private readonly InfoBar _notice = new() { IsClosable = false };
    private readonly TextBlock _summary = PlanningUi.Text("Consultando programación…", 13, true);
    private readonly Button _refresh, _previous, _next;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private IReadOnlyList<DailyRow> _rows = [];
    private bool _disposed, _loaded, _busy, _stale;
    private int _page = 1, _total;
    private DateOnly Day => DateOnly.FromDateTime((_day.Date ?? DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6))).DateTime);

    public DailyProgrammingWindow(PlanningApiClient api, Func<IReadOnlyList<string>> permissions)
    {
        _api = api; Title = "Programación diaria · LIMS";
        ConsultationVisuals.FitWindow(this, 1240, 790);
        var root = PlanningUi.Rows(GridLength.Auto, GridLength.Auto, GridLength.Auto, new(1, GridUnitType.Star), GridLength.Auto);
        root.Padding = new Thickness(20); root.Background = PlanningUi.Brush("LimsBackgroundBrush"); root.RequestedTheme = ElementTheme.Dark;
        PlanningUi.Place(root, PlanningUi.Stack(PhysicalVisuals.Identity("Programación diaria del laboratorio", LimsIconKind.Calendar),
            PlanningUi.Text("Ingresados hasta ayer y pendientes de Report List. Los cambios en Consulta de Jobs se reflejan automáticamente.", 13, true)), 0);
        _refresh = PlanningUi.Button("Actualizar", Load, enabledAfter: () => !_busy);
        var portal = PlanningUi.Button("Abrir portal web", async () => { if (_api.ProgrammingPortalUri is { } uri) await Windows.System.Launcher.LaunchUriAsync(uri); });
        var tools = PlanningUi.Row(_day, _refresh, portal); tools.Spacing = 10;
        PlanningUi.Place(root, PlanningUi.Stack(tools, _summary), 1);
        PlanningUi.Place(root, _notice, 2);
        _sheet.Model.Columns.Clear(); _sheet.Model.Columns.AddRange([
            new("Job", "JOB", 175), new("Test", "Prueba", 240), new("Technician", "Responsables", 210),
            new("Type", "Tipo de ejecución", 145), new("Due", "Vencimiento", 115), new("Prepared", "Preparación", 180), new("Completed", "Completado", 180)]);
        _sheet.Model.DisplayValue = Value; _sheet.RebuildColumns(); _sheet.OpenRequested += History;
        PlanningUi.Place(root, PhysicalVisuals.Panel(_sheet, new Thickness(0)), 3);
        _previous = PlanningUi.Button("Anterior", async () => { if (_page > 1) { _page--; await Load(); } }, enabledAfter: () => !_busy && _page > 1);
        _next = PlanningUi.Button("Siguiente", async () => { if (_page * 200 < _total) { _page++; await Load(); } }, enabledAfter: () => !_busy && _page * 200 < _total);
        PlanningUi.Place(root, PlanningUi.Split(PlanningUi.Text("Doble clic o Enter: notas e historial. Completar trabajo no digita resultados ni confirma el cierre del JOB.", 12, true), PlanningUi.Row(_previous, _next)), 4);
        Content = root; root.Loaded += async (_, _) => { _loaded = true; await Load(); };
        _day.DateChanged += async (_, _) => { if (_loaded && !_busy) { _page = 1; await Load(); } };
        _refreshTimer.Tick += async (_, _) => await Load();
        _refreshTimer.Start();
        Closed += (_, _) => Dispose(); Update();
    }
    private void Update()
    {
        _day.IsEnabled = !_busy;
        _refresh.IsEnabled = !_busy;
        _previous.IsEnabled = !_busy && _page > 1;
        _next.IsEnabled = !_busy && _page * 200 < _total;
    }
    private void Error(string message)
    {
        _stale = true; _notice.Title = "No se pudo actualizar la programación"; _notice.Message = message;
        _notice.Severity = InfoBarSeverity.Error; _notice.IsOpen = true;
    }
    private static PlanningRow Shell(Guid execution, string job, string test) => new(Guid.Empty, execution, job, null, null, test, test, "PHYSICAL", null, null, null, "", null, null, "Native", null, null, false);
    private async Task Load()
    {
        if (_disposed || _busy) return;
        _busy = true; Update();
        try
        {
            var result = await _api.Daily<DailyPage>(HttpMethod.Get, $"?Day={Day:yyyy-MM-dd}&Page={_page}&PageSize=200", null, _lifetime.Token);
            if (_disposed) return;
            if (!result.IsSuccess || result.Value is not { } data) { Error(result.Error ?? "Compruebe la conexión con la API."); return; }
            _rows = data.Items; _total = data.Total; _stale = false; _notice.IsOpen = false;
            _sheet.Model.Rows.ReplaceWith(_rows.Select(r => Shell(r.ExecutionId, r.Job, r.Test)));
            _summary.Text = $"{data.Summary.Total:N0} ensayos · {data.Summary.Pending:N0} pendientes · {data.Summary.Prepared:N0} preparados pendientes · {data.Summary.Completed:N0} completados · Página {_page} de {Math.Max(1, (int)Math.Ceiling(data.Total / 200d))}";
        }
        catch (OperationCanceledException) when (_disposed) { }
        finally { _busy = false; if (!_disposed) Update(); }
    }
    private string Value(int index, string key)
    {
        if (index >= _rows.Count) return ""; var row = _rows[index];
        return key switch { "Job" => row.Job, "Test" => row.Test, "Technician" => string.Join(" / ", row.Assignments.Where(a => a.Active).Select(a => a.Name)),
            "Type" => row.ExecutionType switch { "Reprocess:v1" => "Reproceso", "Reanalysis:v1" => "Reanálisis", "Revalidation:v1" => "Revalidación", _ => "Original" },
            "Due" => row.DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—", "Prepared" => row.Retired ? "Fuera del plan" : row.Prepared ? "Preparado · " + row.PreparedBy : "Pendiente",
            "Completed" => row.Completed ? "Completado · " + row.CompletedBy : "Pendiente", _ => "" };
    }
    private async Task History()
    {
        var index = _sheet.Model.Active.Row;
        if (_stale || index < 0 || index >= _rows.Count) return;
        var row = _rows[index];
        var result = await _api.Daily<IReadOnlyList<DailyEvent>>(HttpMethod.Get, $"/events?day={Day:yyyy-MM-dd}&itemId={row.Id}", null, _lifetime.Token);
        if (_disposed) return;
        if (!result.IsSuccess || result.Value is not { } events) { Error(result.Error ?? "No se pudo consultar el historial."); return; }
        var list = PlanningUi.Stack(events.Select(e => (UIElement)PlanningUi.Surface(PlanningUi.Stack(PlanningUi.Text(e.Action + " · " + e.Actor, 13),
            PlanningUi.Text(e.At.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), 12, true), PlanningUi.Text(e.Reason, 13)))).ToArray());
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = row.Job + " · " + row.Test, Content = new ScrollViewer { Content = list, MaxHeight = 450 }, CloseButtonText = "Cerrar" };
        await dialog.ShowAsync();
    }
    public void Dispose() { if (_disposed) return; _disposed = true; _refreshTimer.Stop(); _lifetime.Cancel(); _lifetime.Dispose(); GC.SuppressFinalize(this); }
}
