using System.Globalization;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Permissions;
using Lims.Desktop.Http;
using Lims.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Views;

public sealed partial class ChemicalSuppliesPage : Page
{
    private readonly IChemicalSuppliesApiClient _api;
    private readonly ISessionService _session;
    private readonly AutoSuggestBox _search = new() { PlaceholderText = "Buscar por reactivo, método, CAS, fabricante, código, lote o ubicación", MinWidth = 200 };
    private readonly ComboBox _status = new() { MinWidth = 130 };
    private readonly CheckBox _deleted = new() { Content = "Incluir eliminados", VerticalAlignment = VerticalAlignment.Bottom };
    private readonly ListView _table = new() { SelectionMode = ListViewSelectionMode.Single, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly InfoBar _message = new() { IsClosable = true };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed };
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { Text = "No hay suministros para los filtros seleccionados.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private Button _create = null!, _view = null!, _edit = null!, _history = null!, _previous = null!, _next = null!;
    private MenuFlyoutItem _replace = null!, _delete = null!;
    private readonly List<Button> _buttons = [];
    private int _page = 1, _total, _revision;
    private bool _busy, _access = true;
    private string? _authorization;
    private ChemicalSupply? Selected => (_table.SelectedItem as ChemicalSupplyTableRow)?.Supply;

    public ChemicalSuppliesPage(IChemicalSuppliesApiClient api, ISessionService session)
    {
        _api = api; _session = session;
        BuildLayout();
        UpdateActions();
    }

    public void RefreshAccess(bool allowed)
    {
        _access = allowed;
        var authorization = $"{_session.Profile?.Id}|{_session.Profile?.Role}|{string.Join(',', _session.Profile?.Permissions ?? [])}";
        if (!allowed || (_authorization is not null && _authorization != authorization))
        { ++_revision; _table.ItemsSource = null; _summary.Text = string.Empty; _total = 0; _page = 1; ResetOverview(); SetBusy(false); }
        _authorization = authorization; UpdateActions();
    }

    public async Task LoadAsync()
    {
        if (!_access || !Has(PermissionCatalog.ChemicalSuppliesView)) return;
        var revision = ++_revision;
        SetBusy(true); _message.IsOpen = false; _message.Margin = new Thickness(0);
        try
        {
            var result = await _api.ListAsync(_search.Text, _status.SelectedIndex > 0 ? _status.SelectedItem as string : null, _deleted.IsChecked == true, _page, CancellationToken.None, CurrentFilter());
            if (revision != _revision || !_access) return;
            if (!result.IsSuccess || result.Value is null) { _table.ItemsSource = null; SetEmpty(false); ResetOverview(); _total = 0; _filteredCount.Text = "La consulta no pudo completarse."; _summary.Text = "No se pudo cargar la tabla."; Message(Failure(result)); return; }
            _total = result.Value.Total;
            if (_page > 1 && (_page - 1) * 25 >= _total) { _page = Math.Max(1, (_total + 24) / 25); await LoadAsync(); return; }
            _assessmentDate = result.Value.AsOfDate ?? ChemicalSupplyPresentation.Today;
            UpdateOverview(result.Value);
            UpdateFacets(result.Value);
            _table.ItemsSource = result.Value.Items.Select(x => new ChemicalSupplyTableRow(x, _assessmentDate)).ToArray();
            SetEmpty(_total == 0);
            _filteredCount.Text = $"{_total} lotes encontrados";
            _summary.Text = $"{_total} registros · Página {_page} de {Math.Max(1, (_total + 24) / 25)}";
        }
        finally { if (revision == _revision) SetBusy(false); }
    }

    private async Task OpenEditorAsync(string mode)
    {
        if (_busy || XamlRoot is null) return;
        var selected = mode == "new" ? null : Selected;
        if (mode != "new" && selected is null) return;
        var revision = _revision;
        SetBusy(true);
        try
        {
            if (selected is not null)
            {
                var detail = await _api.GetAsync(selected.Id, CancellationToken.None);
                if (revision != _revision || !_access) return;
                if (!detail.IsSuccess || detail.Value is null) { Message(Failure(detail)); return; }
                selected = detail.Value;
            }
            var today = DateOnly.FromDateTime(DateTime.Today);
            var blank = new ChemicalSupplyData("", "", null, "", null, "", null, null, today, null, null, null, 0, 0, "", null, null, ChemicalSupplyStatuses.Available, _session.Profile?.Name ?? "", null);
            if (mode == "view") { await new ChemicalSupplyDetailDialog(selected!, XamlRoot, _assessmentDate).ShowAsync(); return; }
            var data = mode == "new" ? blank : selected!.Data;
            if (mode == "replace") data = data with { LotNumber = "", ReceivedDate = today, OpenedDate = null, ManufacturerExpiryDate = null, AfterOpeningExpiryDate = null, ReceivedQuantity = 0, AvailableQuantity = 0, Status = ChemicalSupplyStatuses.Available, Notes = null };
            var id = mode is "new" or "replace" ? Guid.NewGuid() : selected!.Id;
            var editor = new ChemicalSupplyEditor(data, mode switch { "new" => "Nuevo suministro químico", "replace" => "Reemplazar suministro · Nuevo lote", "edit" => "Editar suministro químico", _ => "Ficha del suministro químico" }, mode is "edit" or "replace", mode == "view", XamlRoot);
            var saved = false;
            editor.PrimaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                if (!editor.ReadValue()) return;
                var deferral = args.GetDeferral(); editor.SetSaving(true);
                try
                {
                    if (!_access || !Has(mode switch { "new" => PermissionCatalog.ChemicalSuppliesCreate, "replace" => PermissionCatalog.ChemicalSuppliesReplace, _ => PermissionCatalog.ChemicalSuppliesEdit }))
                    { editor.Error("Sus permisos han cambiado. Cierre el formulario y actualice el acceso."); return; }
                    var response = mode switch
                    {
                        "new" => await _api.CreateAsync(new(id, Guid.Empty, editor.Value!), CancellationToken.None),
                        "replace" => await _api.ReplaceAsync(selected!.Id, new(selected.Version, id, editor.Value!, editor.Reason), CancellationToken.None),
                        _ => await _api.UpdateAsync(id, new(id, selected!.Version, editor.Value!, editor.Reason), CancellationToken.None),
                    };
                    if (response.IsSuccess) { saved = true; args.Cancel = false; }
                    else editor.Error(Failure(response));
                }
                finally { editor.SetSaving(false); deferral.Complete(); }
            };
            await editor.ShowAsync();
            if (saved) { await LoadAsync(); Message("Suministro guardado correctamente.", false); }
        }
        finally { SetBusy(false); }
    }

    private async Task DeleteAsync()
    {
        if (_busy || Selected is not { } selected || XamlRoot is null) return;
        var reason = new TextBox { Header = "Motivo de eliminación *", MaxLength = 1000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = $"Se eliminará de la lista activa: {selected.Data.ReagentName}, lote {selected.Data.LotNumber}. El historial se conservará.", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(reason);
        var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error }; content.Children.Add(error);
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Eliminar suministro químico", Content = content, PrimaryButtonText = "Eliminar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Close, Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"] };
        SetBusy(true); var saved = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (string.IsNullOrWhiteSpace(reason.Text)) { error.Message = "Indique el motivo de eliminación."; error.IsOpen = true; return; }
            var deferral = args.GetDeferral(); dialog.IsPrimaryButtonEnabled = false;
            try
            {
                if (!_access || !Has(PermissionCatalog.ChemicalSuppliesDelete)) { error.Message = "Ya no tiene permiso para eliminar suministros."; error.IsOpen = true; return; }
                var response = await _api.DeleteAsync(selected.Id, new(selected.Version, reason.Text.Trim()), CancellationToken.None);
                if (response.IsSuccess) { saved = true; args.Cancel = false; } else { error.Message = Failure(response); error.IsOpen = true; }
            }
            finally { dialog.IsPrimaryButtonEnabled = true; deferral.Complete(); }
        };
        try { await dialog.ShowAsync(); if (saved) { await LoadAsync(); Message("Suministro eliminado. Su historial permanece disponible.", false); } }
        finally { SetBusy(false); }
    }

    private async Task HistoryAsync()
    {
        if (_busy || Selected is not { } selected || XamlRoot is null) return;
        var revision = _revision; SetBusy(true);
        try
        {
            var response = await _api.HistoryAsync(selected.Id, CancellationToken.None);
            if (revision != _revision || !_access) return;
            if (!response.IsSuccess || response.Value is null) { Message(Failure(response)); return; }
            await CreateHistoryDialog(selected, response.Value).ShowAsync();
        }
        finally { SetBusy(false); }
    }

    private bool Has(string permission) => _access && (_session.Profile?.Role == "Administrador" || _session.Profile?.Permissions.Contains(permission, StringComparer.Ordinal) == true);
    private void SetBusy(bool busy) { _busy = busy; _progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed; _progress.Margin = new Thickness(0, 0, 0, busy ? 8 : 0); _table.IsEnabled = !busy && _access; UpdateActions(); }
    private void UpdateActions()
    {
        foreach (var button in _buttons) button.IsEnabled = !_busy && Has(PermissionCatalog.ChemicalSuppliesView);
        if (_create is null) return;
        var active = Selected is { IsDeleted: false, ReplacedById: null };
        _create.IsEnabled = !_busy && Has(PermissionCatalog.ChemicalSuppliesCreate);
        _view.IsEnabled = _history.IsEnabled = !_busy && Selected is not null && Has(PermissionCatalog.ChemicalSuppliesView);
        _edit.IsEnabled = !_busy && active && Has(PermissionCatalog.ChemicalSuppliesEdit);
        _replace.IsEnabled = !_busy && active && Has(PermissionCatalog.ChemicalSuppliesReplace);
        _delete.IsEnabled = !_busy && active && Has(PermissionCatalog.ChemicalSuppliesDelete);
        _more.IsEnabled = !_busy && Selected is not null;
        _previous.IsEnabled = !_busy && _page > 1; _next.IsEnabled = !_busy && _page * 25 < _total;
    }
    private Button Button(string text, Func<Task> action, bool primary = false)
    {
        var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Bottom };
        button.Style = (Style)Application.Current.Resources[primary ? "LimsPrimaryButtonStyle" : "LimsSecondaryButtonStyle"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        button.Click += async (_, _) => await action(); _buttons.Add(button); return button;
    }
    private void Message(string text, bool error = true) { _message.Message = text; _message.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Success; _message.Margin = new Thickness(0, 0, 0, 10); _message.IsOpen = true; }
    private static string Failure<T>(ApiCallResult<T> response) => response.Error?.ValidationErrors is { Count: > 0 } fields
        ? string.Join("\n", fields.Values.SelectMany(x => x).Distinct())
        : response.Error?.Message ?? "No se pudo completar la operación. Actualice la tabla e intente nuevamente.";
}

internal static class ChemicalSupplyFields
{
    public static Dictionary<string, string> Values(ChemicalSupplyData d) => new(StringComparer.Ordinal)
    {
        ["Laboratorio"] = d.Laboratory ?? "Sin asignar", ["Nombre del método"] = d.MethodName, ["Nombre del reactivo"] = d.ReagentName, ["Número CAS"] = d.CasNumber ?? "—",
        ["Fabricante"] = d.Manufacturer, ["Código de producto"] = d.ProductCode ?? "—", ["Número de lote"] = d.LotNumber,
        ["Grado de pureza"] = d.PurityGrade ?? "—", ["Concentración"] = d.Concentration ?? "—",
        ["Fecha de recepción"] = Date(d.ReceivedDate), ["Fecha de apertura"] = Date(d.OpenedDate),
        ["Vencimiento del fabricante"] = Date(d.ManufacturerExpiryDate), ["Vencimiento después de apertura"] = Date(d.AfterOpeningExpiryDate),
        ["Cantidad recibida"] = d.ReceivedQuantity.ToString("0.######", CultureInfo.CurrentCulture),
        ["Cantidad disponible"] = d.AvailableQuantity.ToString("0.######", CultureInfo.CurrentCulture), ["Unidad"] = d.Unit,
        ["Condiciones de almacenamiento"] = d.StorageConditions ?? "—", ["Ubicación de almacenamiento"] = d.StorageLocation ?? "—",
        ["Estado registrado"] = d.Status, ["Responsable"] = d.Responsible, ["Observaciones"] = d.Notes ?? "—",
    };
    private static string Date(DateOnly? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
}
