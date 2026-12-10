using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lims.Contracts.ReferenceMaterials;
using Lims.Contracts.Permissions;
using Lims.Contracts.ReferencePreparations;
using Lims.Desktop.Http;
using Lims.Desktop.Presentation;
using Lims.Desktop.Services;
using Lims.Desktop.Validation;

namespace Lims.Desktop.ViewModels;

public sealed partial class StockViewModel(IStockApiClient api, ISessionService session) : ObservableObject
{
    private int _inputRevision;
    private int _sourceRevision;
    private int _listRevision;
    private Guid _requestId = Guid.NewGuid();
    private CreateStockRequest? _pendingRequest;
    private SolventCompositionViewModel? _composition;
    public SolventCompositionViewModel Composition => _composition ??= CreateComposition();
    private SolventCompositionViewModel CreateComposition()
    {
        var draft = new SolventCompositionViewModel();
        draft.PropertyChanged += (_, _) =>
        {
            _pendingRequest = null; _requestId = Guid.NewGuid();
            foreach (var property in new[] { nameof(IsSolventCatalogReady), nameof(SolventCatalogMessage), nameof(CompositionError), nameof(CompositionTotalDisplay), nameof(CompositionSummary), nameof(CompositionDetails) }) OnPropertyChanged(property);
            NotifyActions();
        };
        return draft;
    }
    public ObservableCollection<SolventOption> SolventCatalog => Composition.Catalog;
    public ObservableCollection<StockSolventRow> SolventRows => Composition.Rows;
    [ObservableProperty] public partial string Compound { get; set; } = string.Empty;
    public bool IsSolventCatalogReady => Composition.IsReady;
    public string SolventCatalogMessage => Composition.CatalogMessage;
    public StockSolventRow AddSolvent() => Composition.Add();
    public void RemoveSolvent(StockSolventRow row) => Composition.Remove(row);
    public IReadOnlyList<StockSolventInput> CompositionInputs => Composition.Inputs;
    public IReadOnlyList<StockSolventDetail> CompositionDetails => Composition.Details;
    public string? CompositionError => Composition.Error;
    public decimal CompositionTotal => Composition.Total;
    public string CompositionTotalDisplay => Composition.TotalDisplay;
    public string CompositionSummary => Composition.Summary;
    public async Task LoadSolventsAsync(CancellationToken cancellationToken)
    {
        if (!CanCreate) return;
        Composition.Loading();
        try
        {
            var result = await api.SolventsAsync(null, cancellationToken).ConfigureAwait(true);
            if (!result.IsSuccess) { Composition.Fail("No se pudo cargar el catálogo persistente de solventes. Reintente o verifique la API."); return; }
            Composition.SetCatalog(result.Value);
        }
        catch (HttpRequestException) { Composition.Fail("No se pudo conectar para consultar los solventes. Reintente."); }
        catch (OperationCanceledException) { Composition.Fail("La consulta de solventes se canceló. Reintente."); }
    }
    public ObservableCollection<StockSource> Sources { get; } = [];
    public ObservableCollection<StockSummary> Items { get; } = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedPreparationCommand))]
    public partial StockSummary? SelectedPreparation { get; set; }
    [ObservableProperty] public partial bool HasLoadedList { get; set; }
    [ObservableProperty] public partial bool HasSearchCriteria { get; set; }
    public event Func<Guid, Task>? CommercialOpened;
    public event Func<StockDetail, Task>? PreparationOpened;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance property retained for XAML bindings.")]
    [ObservableProperty] public partial bool IsLoadingList { get; set; }
    private int _pageSize = 25;
    public PreparationListFilter ListFilter { get; set; } = new();
    public bool ShowSelectionAction => CanOpenSelectedPreparation && !IsLoadingList;
    public bool ShowFooter => HasLoadedList && !IsLoadingList && !HasListMessage && HasResults;
    partial void OnSelectedPreparationChanged(StockSummary? value) => OnPropertyChanged(nameof(ShowSelectionAction));
    partial void OnIsLoadingListChanged(bool value) => NotifyListState();
    public bool HasResults => Items.Count > 0 && !IsLoadingList && !HasListMessage;
    public bool HasListMessage => ListMessage.Length > 0 && !IsLoadingList;
    public bool IsEmpty => HasLoadedList && !IsLoadingList && Items.Count == 0 && !HasListMessage;
    public string EmptyTitle => HasSearchCriteria ? "No encontramos preparaciones con estos criterios." : "No hay preparaciones Stock";
    public string EmptyDescription => HasSearchCriteria ? "Cambie los criterios de búsqueda o limpie la búsqueda." : "Registra tu primera preparación a partir de un estándar disponible";
    public bool CanOpenSelectedPreparation => CanView && !IsLoadingList && !HasListMessage && SelectedPreparation is { } item && Items.Contains(item);
    public void ClearSelection()
    {
        ++_listRevision;
        IsLoadingList = false;
        SelectedPreparation = null;
        Detail = null;
    }
    [RelayCommand(CanExecute = nameof(CanOpenSelectedPreparation))]
    private async Task OpenSelectedPreparationAsync(CancellationToken cancellationToken)
    {
        if (!CanOpenSelectedPreparation || SelectedPreparation is not { } selected) return;
        if (selected.IsCommercial) { if (CommercialOpened is { } commercial) await commercial(selected.Id); return; }
        if (!await OpenDetailAsync(selected.Id, cancellationToken) || SelectedPreparation?.Id != selected.Id) return;
        if (Detail is { } detail && detail.Preparation.Id == selected.Id && PreparationOpened is { } show)
            await show(detail);
    }
    private void NotifyListState()
    {
        foreach (var property in new[] { nameof(ShowSelectionAction), nameof(ShowFooter), nameof(HasResults), nameof(IsEmpty), nameof(HasListMessage), nameof(EmptyTitle), nameof(EmptyDescription), nameof(PageDisplay) }) OnPropertyChanged(property);
        OpenSelectedPreparationCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasMultiplePages)); OnPropertyChanged(nameof(HasNextPage));
    }
    partial void OnListMessageChanged(string value) => NotifyListState();

    public ObservableCollection<string> ConcentrationUnits { get; } = [];
    public ObservableCollection<string> FinalVolumeUnits { get; } = [];
    [ObservableProperty] public partial StockSource? SelectedSource { get; set; }
    [ObservableProperty] public partial StockCalculation? Calculation { get; set; }
    [ObservableProperty] public partial StockDetail? Created { get; set; }
    [ObservableProperty] public partial StockDetail? Detail { get; set; }
    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial string Concentration { get; set; } = string.Empty;
    [ObservableProperty] public partial string ConcentrationUnit { get; set; } = "mg/L";
    [ObservableProperty] public partial string FinalVolume { get; set; } = string.Empty;
    [ObservableProperty] public partial string FinalVolumeUnit { get; set; } = "mL";
    [ObservableProperty] public partial string ActualQuantity { get; set; } = string.Empty;
    [ObservableProperty] public partial string SourceVolumeTaken { get; set; } = string.Empty;
    public bool RequiresSourceVolume => SelectedSource is { } source && StockUnits.IsVolumeInventory(source.Unit);
    public string SourceVolumeLabel => $"Volumen utilizado del frasco ({SelectedSource?.Unit ?? "mL"})";
    [ObservableProperty] public partial string ActualWeightUnit { get; set; } = "mg";
    public IReadOnlyList<string> WeightUnits { get; } = ["g", "mg", "µg"];
    [ObservableProperty] public partial DateTimeOffset? ExpirationDate { get; set; }
    [ObservableProperty] public partial string StorageTemperature { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;
    [ObservableProperty] public partial DateTimeOffset PreparationDate { get; set; } = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6));
    [ObservableProperty] public partial string Message { get; set; } = string.Empty;
    [ObservableProperty] public partial string ListMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsCalculating { get; set; }
    [ObservableProperty] public partial int Page { get; set; } = 1;
    [ObservableProperty] public partial int TotalCount { get; set; }
    [ObservableProperty] public partial int SourcePage { get; set; } = 1;
    [ObservableProperty] public partial int SourceCount { get; set; }
    [ObservableProperty] public partial string SourceSearchSummary { get; set; } = string.Empty;
    public string PreparedBy => session.Profile?.Name ?? "Usuario no informado";
    public bool CanView => HasPermission(PermissionCatalog.StockView);
    public void RefreshPermissions()
    {
        OnPropertyChanged(nameof(CanView)); OnPropertyChanged(nameof(CanCreate)); OnPropertyChanged(nameof(CanSave));
        if (!CanView) { Items.Clear(); ClearSelection(); }
    }
    public bool CanCreate => CanView && HasPermission(PermissionCatalog.StockCreate);
    public bool CanSave => CanCreate && Created is null && !IsBusy && !IsCalculating &&
        Calculation is { HasSufficientMaterial: true, ActualWeight: > 0, ActualConcentration: > 0 } &&
        IsSolventCatalogReady && Compound.Trim().Length is > 0 and <= 200 && CompositionError is null &&
        SolventRows.All(r => r.SelectedSolvent is { IsActive: true } selected && SolventCatalog.Any(s => s.Id == selected.Id)) &&
        Name.Trim().Length is > 0 and <= 200 && Notes.Trim().Length <= 2000 && StorageTemperature.Trim().Length <= 200 &&
        SelectedSource is { } source &&
        (!RequiresSourceVolume || Calculation is { SourceVolumeTaken: > 0 } && Calculation.InventoryUnit == source.Unit) &&
        (!HistoricalEntryPolicy.EnforceCurrentExpiration || source.ExpirationDate >= DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime)) &&
        ExpirationDate is not null &&
        (!HistoricalEntryPolicy.EnforceStockPreparationDates ||
            (PreparationDate.Date <= DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).Date &&
             (source.ReceivedDate is null || DateOnly.FromDateTime(PreparationDate.Date) >= source.ReceivedDate) &&
             DateOnly.FromDateTime(PreparationDate.Date) <= source.ExpirationDate && ExpirationDate.Value.Date >= PreparationDate.Date));
    public bool HasMultiplePages => TotalCount > _pageSize;
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page * _pageSize < TotalCount;
    public bool HasMoreSources => Sources.Count < SourceCount;
    public string PageDisplay => TotalCount == 0 ? "0 preparaciones" : $"{(Page - 1) * _pageSize + 1}–{Math.Min(Page * _pageSize, TotalCount)} de {TotalCount} · Página {Page} de {(TotalCount + _pageSize - 1) / _pageSize}";
    public string SourcePageDisplay => $"Página {SourcePage} · {SourceCount} estándares";

    public void BeginNew()
    {
        Created = null;
        SelectedSource = null;
        foreach (var row in SolventRows.ToArray()) RemoveSolvent(row);
        Compound = string.Empty;
        Name = Concentration = FinalVolume = ActualQuantity = SourceVolumeTaken = Notes = Message = string.Empty;
        PreparationDate = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6));
        ExpirationDate = null;
        StorageTemperature = string.Empty;
        SourceSearchSummary = string.Empty;
        _requestId = Guid.NewGuid();
        _pendingRequest = null;
    }

    public async Task LoadOptionsAsync(CancellationToken cancellationToken)
    {
        if (!CanCreate) return;
        try
        {
            var response = await api.OptionsAsync(cancellationToken).ConfigureAwait(true);
            if (!response.IsSuccess || response.Value is null) { Message = ReferenceMaterialErrors.PreparationMessage(response.Error); return; }
            Replace(ConcentrationUnits, response.Value.ConcentrationUnits);
            Replace(FinalVolumeUnits, response.Value.FinalVolumeUnits);
        }
        catch (HttpRequestException) { Message = "No se pudo conectar con el servidor."; }
        catch (OperationCanceledException) { Message = "La consulta se canceló. Intente nuevamente."; }
    }

    public async Task SearchSourcesAsync(string? search, int page, CancellationToken cancellationToken)
    {
        if (!CanCreate || Created is not null) return;
        var revision = ++_sourceRevision;
        try
        {
            var response = await api.SourcesAsync(search, page, cancellationToken).ConfigureAwait(true);
            if (revision != _sourceRevision) return;
            if (!response.IsSuccess || response.Value is null) { Message = ReferenceMaterialErrors.PreparationMessage(response.Error); return; }
            if (page == 1) Replace(Sources, response.Value.Items);
            else foreach (var item in response.Value.Items) if (!Sources.Any(existing => existing.Id == item.Id)) Sources.Add(item);
            SourcePage = response.Value.Page;
            SourceCount = response.Value.TotalCount;
            SourceSearchSummary = StockSourceSearchPresentation.Summary(response.Value, Sources.Count);
            Message = Sources.Count == 0 ? response.Value.Exclusions is { Count: > 0 }
                ? "Los registros encontrados no pueden usarse por pesada; revise el motivo indicado bajo el selector."
                : "No se encontraron estándares utilizables por pesada para esta búsqueda." : string.Empty;
        }
        catch (HttpRequestException) { if (revision == _sourceRevision) Message = "No se pudo conectar con el servidor."; }
        catch (OperationCanceledException) { }
    }

    public async Task LoadAsync(string? search, int page, CancellationToken cancellationToken)
    {
        if (!CanView) { Items.Clear(); ClearSelection(); ListMessage = "No tiene permiso para consultar preparaciones."; return; }
        var revision = ++_listRevision;
        IsLoadingList = true;
        ListMessage = string.Empty;
        HasSearchCriteria = !string.IsNullOrWhiteSpace(search) || ListFilter.HasCriteria;
        try
        {
            var response = await api.ListAsync(search, page, cancellationToken, ListFilter).ConfigureAwait(true);
            if (revision != _listRevision) return;
            if (!response.IsSuccess || response.Value is null) { if (response.StatusCode == 403) { Items.Clear(); ClearSelection(); } ListMessage = ReferenceMaterialErrors.PreparationMessage(response.Error); return; }
            if (ListFilter.HasCriteria && !response.Value.FiltersApplied) { ListMessage = "El servidor requiere una actualización para consultar estos filtros. Puede restablecerlos y continuar con la búsqueda."; return; }
            var selectedId = SelectedPreparation?.Id;
            SelectedPreparation = null;
            Replace(Items, response.Value.Items);
            SelectedPreparation = Items.FirstOrDefault(item => item.Id == selectedId);
            _pageSize = Math.Max(1, response.Value.PageSize);
            Page = response.Value.Page;
            TotalCount = response.Value.TotalCount;
            HasLoadedList = true;
            HasSearchCriteria = !string.IsNullOrWhiteSpace(search) || ListFilter.HasCriteria;
            ListMessage = string.Empty;
            NotifyListState();
        }
        catch (HttpRequestException) { if (revision == _listRevision) ListMessage = "No se pudo conectar con el servidor."; }
        catch (OperationCanceledException) { if (revision == _listRevision) ListMessage = "La consulta se canceló. Intente nuevamente."; }
        finally { if (revision == _listRevision) { IsLoadingList = false; NotifyListState(); } }
    }

    public async Task PreviewAsync(CancellationToken cancellationToken)
    {
        if (!CanCreate || IsBusy || Created is not null) return;
        var revision = ++_inputRevision;
        Calculation = null;
        if (!TryRequest(out var request)) { Message = "Ingrese concentración y volumen positivos con hasta seis decimales."; return; }
        IsCalculating = true;
        try
        {
            var response = await api.PreviewAsync(request!, cancellationToken).ConfigureAwait(true);
            if (revision != _inputRevision) return;
            Calculation = response.IsSuccess ? response.Value : null;
            Message = !response.IsSuccess ? ReferenceMaterialErrors.PreparationMessage(response.Error) : RequiresSourceVolume && request!.SourceVolumeTaken is null
                ? "Registre el volumen utilizado del frasco para descontar el inventario." : Calculation?.HasSufficientMaterial == false
                ? "No hay suficiente material disponible." : string.Empty;
        }
        catch (HttpRequestException) { if (revision == _inputRevision) Message = "No se pudo conectar con el servidor."; }
        catch (OperationCanceledException) { }
        finally { if (revision == _inputRevision) IsCalculating = false; }
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        if (!CanSave || !TryRequest(out var calculation)) return false;
        IsBusy = true;
        Message = string.Empty;
        _pendingRequest ??= new CreateStockRequest(_requestId, Name.Trim(), calculation!, DateOnly.FromDateTime(PreparationDate.DateTime), Notes,
            DateOnly.FromDateTime(ExpirationDate!.Value.DateTime), StorageTemperature, Compound.Trim(), CompositionInputs, StockSolventComposition.Basis);
        try
        {
            var response = await api.CreateAsync(_pendingRequest, cancellationToken).ConfigureAwait(true);
            if (!response.IsSuccess || response.Value is null)
            {
                var message = ReferenceMaterialErrors.PreparationMessage(response.Error);
                if (response.Error?.Code is Lims.Contracts.Errors.ErrorCodes.Conflict or Lims.Contracts.Errors.ErrorCodes.InvalidState)
                {
                    SelectedSource = null;
                    await SearchSourcesAsync(null, 1, cancellationToken).ConfigureAwait(true);
                }
                Message = message;
                return false;
            }
            Created = response.Value;
            // Reflect the committed source balance immediately; a fresh selector query follows reopening.
            if (SelectedSource is { } source)
            {
                var updated = source with { AvailableQuantity = response.Value.Consumption.BalanceAfter };
                var index = Sources.IndexOf(source);
                if (index >= 0) Sources[index] = updated;
            }
            await LoadAsync(null, 1, cancellationToken).ConfigureAwait(true);
            return true;
        }
        catch (HttpRequestException) { Message = "No se pudo confirmar la respuesta. Reintente para consultar esta misma solicitud sin duplicar el consumo."; return false; }
        catch (OperationCanceledException) { Message = "No se pudo confirmar la respuesta. Reintente esta misma solicitud."; return false; }
        finally { IsBusy = false; }
    }

    public async Task<bool> OpenDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!CanView) return false;
        try
        {
            var response = await api.GetAsync(id, cancellationToken).ConfigureAwait(true);
            if (!response.IsSuccess || response.Value is null) { if (response.StatusCode == 403) { Items.Clear(); ClearSelection(); } ListMessage = ReferenceMaterialErrors.PreparationMessage(response.Error); return false; }
            Detail = response.Value;
            return true;
        }
        catch (HttpRequestException) { ListMessage = "No se pudo conectar con el servidor."; return false; }
        catch (OperationCanceledException) { return false; }
    }

    private bool TryRequest(out StockCalculationRequest? request)
    {
        request = null;
        if (SelectedSource is null || !ReferenceMaterialInput.TryParseDecimal(Concentration, 6, out var concentration) || concentration <= 0 ||
            !ReferenceMaterialInput.TryParseDecimal(FinalVolume, 6, out var volume) || volume <= 0) return false;
        decimal? actual = null;
        if (!string.IsNullOrWhiteSpace(ActualQuantity))
        {
            if (!ReferenceMaterialInput.TryParseDecimal(ActualQuantity, 6, out var parsed) || parsed <= 0) return false;
            actual = parsed;
        }
        decimal? sourceVolume = null;
        if (RequiresSourceVolume && !string.IsNullOrWhiteSpace(SourceVolumeTaken))
        {
            if (!ReferenceMaterialInput.TryParseDecimal(SourceVolumeTaken, 6, out var parsedVolume) || parsedVolume <= 0) return false;
            sourceVolume = parsedVolume;
        }
        request = new(SelectedSource.Id, SelectedSource.Version, concentration, ConcentrationUnit, volume, FinalVolumeUnit, actual, ActualWeightUnit, sourceVolume);
        return true;
    }
    private bool HasPermission(string permission) => string.Equals(session.Profile?.Role, "Administrador", StringComparison.OrdinalIgnoreCase) || session.Profile?.Permissions.Contains(permission, StringComparer.Ordinal) == true;
    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values) { target.Clear(); foreach (var value in values) target.Add(value); }
    private void Invalidate()
    {
        if (Created is not null) return;
        _inputRevision++;
        Calculation = null;
        IsCalculating = false;
        _pendingRequest = null;
        _requestId = Guid.NewGuid();
        if (TryRequest(out var request))
        {
            try
            {
                Calculation = StockUnits.Calculate(SelectedSource!.PurityPercent, SelectedSource.AvailableQuantity, SelectedSource.Unit, request!);
                Message = RequiresSourceVolume && request!.SourceVolumeTaken is null ? "Registre el volumen utilizado del frasco para descontar el inventario." :
                    Calculation.HasSufficientMaterial ? string.Empty : "No hay suficiente material disponible.";
            }
            catch (ArgumentException exception) { Message = exception.Message; }
            catch (OverflowException) { Message = "Las cantidades exceden el rango admitido."; }
        }
        else Message = string.Empty;
        NotifyActions();
    }
    private void NotifyActions() => OnPropertyChanged(nameof(CanSave));
    partial void OnSelectedSourceChanged(StockSource? oldValue, StockSource? newValue)
    {
        // Refreshing the committed bottle balance reselects its updated row in the UI.
        // That is not a new preparation and must not clear the recorded mass/volume.
        if (Created is not null) return;
        if (string.IsNullOrWhiteSpace(Compound) || Compound == oldValue?.Name) Compound = newValue?.Name ?? string.Empty;
        ActualQuantity = string.Empty;
        SourceVolumeTaken = string.Empty;
        OnPropertyChanged(nameof(RequiresSourceVolume));
        OnPropertyChanged(nameof(SourceVolumeLabel));
        if (newValue is not null) ActualWeightUnit = RequiresSourceVolume ? "mg" : newValue.Unit;
        Invalidate();
        var previousName = oldValue is null ? string.Empty : $"Stock de {oldValue.Name}";
        if (newValue is not null && (string.IsNullOrWhiteSpace(Name) || Name == previousName[..Math.Min(200, previousName.Length)]))
        {
            var name = $"Stock de {newValue.Name}";
            Name = name[..Math.Min(200, name.Length)];
        }
    }
    partial void OnCreatedChanged(StockDetail? value)
    {
        if (value is not null)
        {
            _inputRevision++;
            _sourceRevision++;
            IsCalculating = false;
            Message = string.Empty;
        }
        NotifyActions();
    }
    partial void OnConcentrationChanged(string value) => Invalidate();
    partial void OnConcentrationUnitChanged(string value) => Invalidate();
    partial void OnFinalVolumeChanged(string value) => Invalidate();
    partial void OnFinalVolumeUnitChanged(string value) => Invalidate();
    partial void OnActualQuantityChanged(string value) => Invalidate();
    partial void OnSourceVolumeTakenChanged(string value) => Invalidate();
    partial void OnActualWeightUnitChanged(string value) => Invalidate();
    partial void OnExpirationDateChanged(DateTimeOffset? value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnStorageTemperatureChanged(string value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnCompoundChanged(string value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnNameChanged(string value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnNotesChanged(string value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnPreparationDateChanged(DateTimeOffset value) { _pendingRequest = null; _requestId = Guid.NewGuid(); NotifyActions(); }
    partial void OnCalculationChanged(StockCalculation? value) => NotifyActions();
    partial void OnIsBusyChanged(bool value) => NotifyActions();
    partial void OnIsCalculatingChanged(bool value) => NotifyActions();
    partial void OnPageChanged(int value) { OnPropertyChanged(nameof(PageDisplay)); OnPropertyChanged(nameof(HasPreviousPage)); OnPropertyChanged(nameof(HasNextPage)); }
    partial void OnTotalCountChanged(int value) { OnPropertyChanged(nameof(PageDisplay)); OnPropertyChanged(nameof(HasMultiplePages)); OnPropertyChanged(nameof(HasNextPage)); }
    partial void OnSourcePageChanged(int value) => OnPropertyChanged(nameof(SourcePageDisplay));
    partial void OnSourceCountChanged(int value) { OnPropertyChanged(nameof(SourcePageDisplay)); OnPropertyChanged(nameof(HasMoreSources)); }
}
