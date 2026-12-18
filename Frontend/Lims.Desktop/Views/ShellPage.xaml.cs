using Lims.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Lims.DesignSystem.Presentation;
using Lims.Desktop.Presentation;

namespace Lims.Desktop.Views;

public sealed partial class ShellPage : Page
{
    private readonly ReferenceMaterialsPage _referenceMaterialsPage;
    private readonly PreparationsPage _preparationsPage;
    private readonly PermissionsPage? _permissionsPage;
    private readonly UsersPage? _usersPage;
    private readonly DashboardPage? _dashboard;
    private readonly AlertsWorkspace? _alerts;
    private readonly ChemicalSuppliesPage? _chemicalSupplies;
    private readonly object _moduleHeader;
    private readonly Lims.Desktop.Http.IReferenceMaterialsApiClient? _dashboardReferences;
    private readonly StockPage _stockPage;
    private readonly IntermediatePage _intermediatePage;
    private string? _dashboardAuthorization;
    private readonly DispatcherTimer _accessTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private Task? _accessRefresh;
    private int _navigationRevision;
    private bool _restoringNavigation;
    private string? _dashboardNavigationTag;
    internal DashboardRoute? LastDashboardRoute { get; private set; }
    internal string DashboardRouteStage { get; private set; } = string.Empty;

    public ShellPage(ShellViewModel viewModel, ReferenceMaterialsPage referenceMaterialsPage, StockPage stockPage, IntermediatePage intermediatePage, PermissionsPage? permissionsPage = null, DashboardPage? dashboard = null, Lims.Desktop.Http.IReferenceMaterialsApiClient? dashboardReferences = null, SolutionGroupWorkspace? solutionGroups = null, AlertsWorkspace? alerts = null, ChemicalSuppliesPage? chemicalSupplies = null, UsersPage? usersPage = null)
    {
        ViewModel = viewModel;
        _referenceMaterialsPage = referenceMaterialsPage;
        _permissionsPage = permissionsPage;
        _usersPage = usersPage;
        _dashboard = dashboard; _dashboardReferences = dashboardReferences; _stockPage = stockPage; _intermediatePage = intermediatePage;
        _alerts = alerts;
        _chemicalSupplies = chemicalSupplies;
        _preparationsPage = new PreparationsPage(stockPage, intermediatePage, solutionGroups?.Curve, solutionGroups?.Aqs);
        InitializeComponent();
        _navigationReady = true;
        UpdateNavigationGroups(MainNavigation.IsPaneOpen);
        _moduleHeader = MainNavigation.Header;
        MainNavigation.Header = null;
        MainNavigation.AlwaysShowHeader = false;
        _preparationsPage.SelectionChanged += (_, _) => UpdatePreparationAction();
        StandardsHost.Content = referenceMaterialsPage;
        PreparationsHost.Content = _preparationsPage;
        PermissionsHost.Content = permissionsPage;
        UsersHost.Content = usersPage;
        HomePanel.Content = dashboard;
        AlertsHost.Content = alerts?.Page;
        ChemicalSuppliesHost.Content = chemicalSupplies;
        if (alerts is not null) alerts.NavigateRequested += async (_, id) => await NavigateAlertsAsync(id);
        if (dashboard is not null) dashboard.Navigate += async (_, route) => await NavigateDashboardAsync(route);
        MainNavigation.SelectedItem = HomeItem;
        _accessTimer.Tick += async (_, _) => await RefreshAccessAsync();
        Loaded += async (_, _) => { await RefreshAccessAsync(); _accessTimer.Start(); if (_alerts is not null && SelectedWorkspace == "laboratory") await _alerts.StartAsync(); };
        Unloaded += (_, _) => { _accessTimer.Stop(); _alerts?.Stop(); };
    }

    public ShellViewModel ViewModel { get; }
    public void AttachNotifications(ContentControl host, Window window)
    {
        if (_alerts is null) return;
        host.Content = _alerts.Bell; _alerts.InitializeWindow(window);
    }
    public async Task NavigateAlertsAsync(Guid? id = null)
    {
        if (_alerts is null || !IsWorkspaceRouteAllowed("alerts")) return;
        if (_permissionsPage is not null && PermissionsHost.Visibility == Visibility.Visible && !await _permissionsPage.ConfirmDiscardAsync()) return;
        var navigationRevision = _navigationRevision;
        await RefreshAccessAsync(); if (!ViewModel.CanViewAlerts || !IsWorkspaceRouteAllowed("alerts") || navigationRevision != _navigationRevision) return;
        var revision = ++_navigationRevision;
        _restoringNavigation = true; MainNavigation.SelectedItem = AlertsItem; _workspaceSelection = AlertsItem; _restoringNavigation = false;
        HideAllSections(); StandardsNewButton.Visibility = PreparationsNewButton.Visibility = Visibility.Collapsed;
        Show(AlertsHost, "Alertas y Notificaciones", "Centro de control");
        await _alerts.Page.LoadAsync();
        if (revision != _navigationRevision || !IsWorkspaceRouteAllowed("alerts")) return;
        if (id is { } alertId) await _alerts.Page.OpenAsync(alertId);
    }
    public void AttachSystemSearch(AutoSuggestBox search)
    {
        search.TextChanged += OnSystemSearchChanged;
        search.QuerySubmitted += OnSystemSearchSubmitted;
    }

    private void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string) MainNavigation.IsPaneOpen = false;
    }

    private async void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_restoringNavigation) return;
        if (args.SelectedItemContainer?.Tag is not string tag)
        {
            return;
        }
        if (!IsWorkspaceRouteAllowed(tag)) { RestoreWorkspaceSelection(); return; }
        if (_usersPage is not null && UsersHost.Visibility == Visibility.Visible && tag != "users" && !_usersPage.CanLeave()) { RestoreWorkspaceSelection(); return; }
        if (tag is "planning" or "planning-section" && args.SelectedItemContainer is NavigationViewItem planningItem && !CanUsePlanningNavigationItem(planningItem))
        { RestoreWorkspaceSelection(); return; }
        // Planning owns its asynchronous routing in AttachPlanningWorkspace.
        if(tag is "planning" or "planning-section")return;
        _workspaceSelection = args.SelectedItemContainer as NavigationViewItem;
        if (_dashboardNavigationTag == tag) { _dashboardNavigationTag = null; return; }
        var revision = ++_navigationRevision;
        if (_permissionsPage is not null && PermissionsHost.Visibility == Visibility.Visible && tag != "permissions")
        {
            if (!await _permissionsPage.ConfirmDiscardAsync()) { _restoringNavigation = true; MainNavigation.SelectedItem = PermissionsItem; _restoringNavigation = false; return; }
            _permissionsPage.ViewModel.Clear();
        }
        await RefreshAccessAsync();
        if (revision != _navigationRevision) return;

        HideAllSections();
        StandardsNewButton.Visibility = Visibility.Collapsed;
        PreparationsNewButton.Visibility = Visibility.Collapsed;
        switch (tag)
        {
            case "users":
                if (!ViewModel.IsAdministrator || _usersPage is null) { Show(DeniedPanel, "Acceso denegado", "Usuarios"); break; }
                Show(UsersHost, "Usuarios", "Administración de cuentas y accesos");
                await _usersPage.LoadAsync();
                break;
            case "chemical-supplies":
                if (!ViewModel.CanViewChemicalSupplies || _chemicalSupplies is null) { Show(DeniedPanel, "Acceso denegado", "Suministros químicos"); break; }
                Show(ChemicalSuppliesHost, "Suministros químicos", "Suministros");
                await _chemicalSupplies.LoadAsync();
                break;
            case "alerts":
                if (!ViewModel.CanViewAlerts || _alerts is null) { Show(DeniedPanel, "Acceso denegado", "Alertas"); break; }
                Show(AlertsHost, "Alertas y Notificaciones", "Centro de control"); await _alerts.Page.LoadAsync(); break;
            case "home":
                StandardsNewButton.Visibility = Visibility.Collapsed;
                Show(HomePanel, "Inicio", "Panel principal");
                if (_dashboard is not null) await _dashboard.LoadAsync();
                break;
            case "standards":
                if (!ViewModel.CanViewReferenceMaterials) { Show(DeniedPanel, "Acceso denegado", "Estándares"); break; }
                Show(StandardsHost, "Estándares", "Suministros");
                StandardsNewButton.IsEnabled = _referenceMaterialsPage.ViewModel.CanCreate;
                StandardsNewButton.Visibility = Visibility.Visible;
                _ = _referenceMaterialsPage.LoadAsync();
                break;
            case "preparations":
                if (!ViewModel.CanViewPreparations) { Show(DeniedPanel, "Acceso denegado", "Preparaciones"); break; }
                Show(PreparationsHost, "Preparaciones", "Suministros");
                UpdatePreparationAction();
                PreparationsNewButton.Visibility = _preparationsPage.CanCreate ? Visibility.Visible : Visibility.Collapsed;
                _ = _preparationsPage.LoadAsync();
                break;
            case "permissions":
                if (!ViewModel.IsAdministrator || _permissionsPage is null) { Show(DeniedPanel, "Acceso denegado", "Administración"); break; }
                Show(PermissionsHost, "Gestión de permisos", "Administración");
                await _permissionsPage.LoadAsync();
                break;
        }
    }

    private void HideAllSections()
    {
        Lims.DesignSystem.Controls.LimsPopupField.CloseForRoot(XamlRoot);
        Motion.ConfigureVisibility(HomePanel);
        Motion.ConfigureVisibility(StandardsHost);
        Motion.ConfigureVisibility(PreparationsHost);
        HomePanel.Visibility = Visibility.Collapsed;
        StandardsHost.Visibility = Visibility.Collapsed;
        PreparationsHost.Visibility = Visibility.Collapsed;
        PermissionsHost.Visibility = Visibility.Collapsed;
        UsersHost.Visibility = Visibility.Collapsed;
        AlertsHost.Visibility = Visibility.Collapsed;
        ChemicalSuppliesHost.Visibility = Visibility.Collapsed;
        DeniedPanel.Visibility = Visibility.Collapsed;
    }

    public Task RefreshAccessAsync() => _accessRefresh is { IsCompleted: false } ? _accessRefresh : _accessRefresh = RefreshAccessCoreAsync();

    private async Task RefreshAccessCoreAsync()
    {
        var verified = await ViewModel.RefreshAccessAsync();
        var authorization = ViewModel.AuthorizationSignature;
        _alerts?.RefreshAuthorization(authorization, verified && ViewModel.CanViewAlerts && SelectedWorkspace == "laboratory");
        if (!verified || _dashboardAuthorization != authorization) _alerts?.Page.ViewModel.Clear();
        if (!verified) _dashboard?.ViewModel.Clear();
        else if (_dashboardAuthorization != authorization)
        {
            _dashboard?.ViewModel.Clear();
            _dashboardAuthorization = authorization;
            if (_dashboard is not null && SelectedWorkspace == "laboratory" && HomePanel.Visibility == Visibility.Visible) await _dashboard.LoadAsync();
        }
        PreparationsItem.IsEnabled = ViewModel.CanViewPreparations;
        if (!ViewModel.IsAdministrator) _permissionsPage?.ViewModel.RevokeAccess();
        if (!ViewModel.IsAdministrator) _usersPage?.RevokeAccess();
        UpdateNavigationGroups(MainNavigation.IsPaneOpen);
        _chemicalSupplies?.RefreshAccess(verified && ViewModel.CanViewChemicalSupplies);
        _preparationsPage.RefreshAccess(ViewModel.CanViewStock, ViewModel.CanViewIntermediate, ViewModel.CanViewCurve, ViewModel.CanViewAqs);
        _referenceMaterialsPage.ViewModel.RefreshPermissions();
        StandardsNewButton.IsEnabled = _referenceMaterialsPage.ViewModel.CanCreate;
        var tag = (MainNavigation.SelectedItem as NavigationViewItem)?.Tag as string;
        if (tag == "standards" && !ViewModel.CanViewReferenceMaterials || tag == "preparations" && !ViewModel.CanViewPreparations || tag is "permissions" or "users" && !ViewModel.IsAdministrator || tag == "alerts" && !ViewModel.CanViewAlerts || tag == "chemical-supplies" && !ViewModel.CanViewChemicalSupplies)
        { HideAllSections(); StandardsNewButton.Visibility = Visibility.Collapsed; PreparationsNewButton.Visibility = Visibility.Collapsed; Show(DeniedPanel, "Acceso denegado", "Sus permisos han cambiado."); }
    }

    private void Show(FrameworkElement element, string title, string subtitle)
    {
        var home = element == HomePanel;
        var commercialWorkspace = element == PreparationsHost && _preparationsPage.IsCommercialWorkspaceOpen;
        MainNavigation.Header = home || commercialWorkspace || element == AlertsHost ? null : _moduleHeader;
        MainNavigation.AlwaysShowHeader = !home && !commercialWorkspace && element != AlertsHost;
        element.Visibility = Visibility.Visible;
        SectionTitle.Text = title;
        SectionSubtitle.Text = subtitle;
        Motion.Enter(element, y: 5, milliseconds: 150);
    }

    private void OnNavigationLoaded(object sender, RoutedEventArgs e)
    {
        MainNavigation.IsPaneOpen = false;
        Motion.ConfigureVisibility(HomePanel);
        Motion.ConfigureVisibility(StandardsHost);
        UpdatePane(MainNavigation.IsPaneOpen);
    }
    private void OnPaneOpening(NavigationView sender, object args) => UpdatePane(true);
    private void OnPaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args) => UpdatePane(false);

    private void UpdatePane(bool expanded)
    {
        foreach (var item in new[] { HomeItem, StandardsItem, PreparationsItem, PermissionsItem, AlertsItem })
            ToolTipService.SetToolTip(item, expanded ? null : item.Content);
        var visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        BrandLabels.Visibility = visibility;
        UpdateNavigationGroups(expanded);
        UserLabels.Visibility = visibility;
        LogoutButton.Visibility = visibility;
        if (expanded)
        {
            Motion.Enter(BrandLabels, x: -3, milliseconds: 180);
            Motion.Enter(UserLabels, x: -3, milliseconds: 180);
        }
    }


    private async Task NavigateDashboardAsync(DashboardRoute route)
    {
        if (!IsWorkspaceRouteAllowed(route.Module)) return;
        if (route.Module == "alerts") { await NavigateAlertsAsync(route.RecordId); return; }
        if (_permissionsPage is not null && PermissionsHost.Visibility == Visibility.Visible && route.Module != "permissions")
        {
            if (!await _permissionsPage.ConfirmDiscardAsync())
            { _restoringNavigation = true; MainNavigation.SelectedItem = PermissionsItem; _restoringNavigation = false; return; }
            _permissionsPage.ViewModel.Clear();
        }
        LastDashboardRoute = route; DashboardRouteStage = "authorizing";
        var navigationRevision = _navigationRevision;
        await RefreshAccessAsync();
        if (!IsWorkspaceRouteAllowed(route.Module) || navigationRevision != _navigationRevision) return;
        if (route.Module == "permissions") { if (ViewModel.IsAdministrator) MainNavigation.SelectedItem = PermissionsItem; return; }
        if (route.Module == "standards" && !ViewModel.CanViewReferenceMaterials || route.Module == "stock" && !ViewModel.CanViewStock || route.Module == "intermediate" && !ViewModel.CanViewIntermediate) return;
        var revision = ++_navigationRevision; DashboardRouteStage = "navigating";
        HideAllSections(); StandardsNewButton.Visibility = Visibility.Collapsed; PreparationsNewButton.Visibility = Visibility.Collapsed;
        // NavigationView may raise SelectionChanged after SelectedItem returns; consume the matching event.
        var target = route.Module == "standards" ? StandardsItem : PreparationsItem;
        if (!ReferenceEquals(MainNavigation.SelectedItem, target))
        {
            _dashboardNavigationTag = target.Tag as string;
            MainNavigation.SelectedItem = target;
        }
        if (route.Module == "standards")
        {
            DashboardRouteStage = "waiting for standards";
            var model = _referenceMaterialsPage.ViewModel;
            Show(StandardsHost, "Estándares", "Suministros");
            // First-load handlers own catalog/list initialization. Wait asynchronously before applying the route.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(8);
            while (!_referenceMaterialsPage.IsLoaded || model.IsBusy || model.IsCatalogsLoading)
            {
                if (revision != _navigationRevision) return;
                if (DateTimeOffset.UtcNow >= deadline) { model.Message = "No se pudo preparar la pantalla. Reintente."; return; }
                await Task.Delay(16);
            }
            DashboardRouteStage = "applying filters";
            model.StatusFilter = route.Filter; model.SearchText = route.Search ?? string.Empty;
            var statusCombo = (ComboBox)_referenceMaterialsPage.FindName("StatusCombo");
            var selectedStatus = statusCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (item.Tag as string ?? string.Empty) == (route.Filter ?? string.Empty));
            model.MethodFilter = null;
            ((Lims.DesignSystem.Controls.LimsSearchSelect)_referenceMaterialsPage.FindName("MethodBox")).SelectedItem = null;
            StandardsNewButton.Visibility = Visibility.Visible; StandardsNewButton.IsEnabled = model.CanCreate;
            if (!ReferenceEquals(statusCombo.SelectedItem, selectedStatus))
            {
                // The existing filter handler starts its own request. Await that request instead of issuing another.
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var started = false;
                System.ComponentModel.PropertyChangedEventHandler loaded = (_, args) =>
                {
                    if (args.PropertyName != nameof(ReferenceMaterialsViewModel.IsBusy)) return;
                    if (model.IsBusy) started = true;
                    else if (started) completion.TrySetResult();
                };
                model.PropertyChanged += loaded;
                try
                {
                    statusCombo.SelectedItem = selectedStatus;
                    await completion.Task.WaitAsync(TimeSpan.FromSeconds(35));
                }
                catch (TimeoutException) { model.Message = "No se pudo consultar el filtro. Reintente."; return; }
                finally { model.PropertyChanged -= loaded; }
            }
            else await model.ApplyFiltersAsync(CancellationToken.None);
            if (revision != _navigationRevision) { DashboardRouteStage = "navigation changed"; return; }
            DashboardRouteStage = "list loaded";
            if (route.RecordId is {} id)
            {
                DashboardRouteStage = "resolving record";
                var row = model.Items.FirstOrDefault(r => r.Id == id);
                if (row is null && _dashboardReferences is not null)
                {
                    var response = await _dashboardReferences.GetAsync(id, CancellationToken.None);
                    if (response.IsSuccess && response.Value is {} d)
                    {
                        row = new Lims.Contracts.ReferenceMaterials.ReferenceMaterialSummary(d.Id, d.Name, d.CasNumber, d.CatalogNumber, d.Method, d.Lot, d.Brand, d.PurityPercent, d.ExpirationDate, d.Status, d.TotalQuantity, d.Unit, d.AvailableQuantity, d.Version);
                        model.Items.Add(row);
                    }
                    else model.Message = response.Error?.Message ?? "No se pudo abrir el registro solicitado.";
                }
                if (row is not null) { DashboardRouteStage = "opening record"; ((ListView)_referenceMaterialsPage.FindName("MaterialsList")).SelectedItem = row; await _referenceMaterialsPage.OpenSelectedDetailAsync(); DashboardRouteStage = "record returned"; }
            }
        }
        else
        {
            var tabs = (Lims.DesignSystem.Controls.LimsTabStrip)_preparationsPage.FindName("PreparationTabs");
            tabs.SelectedIndex = route.Module == "intermediate" ? 1 : 0;
            Show(PreparationsHost, "Preparaciones", "Suministros");
            PreparationsNewButton.Visibility = _preparationsPage.CanCreate ? Visibility.Visible : Visibility.Collapsed; UpdatePreparationAction();
            if (route.Module == "stock")
            {
                ((TextBox)_stockPage.FindName("SearchBox")).Text = route.Search ?? string.Empty;
                await _stockPage.LoadAsync();
                if (revision != _navigationRevision || !IsWorkspaceRouteAllowed("stock")) return;
                if (route.RecordId is {} id && await _stockPage.ViewModel.OpenDetailAsync(id, CancellationToken.None))
                {
                    if (revision != _navigationRevision || !IsWorkspaceRouteAllowed("stock")) return;
                    var detail = _stockPage.ViewModel.Detail!;
                    var sheet = new StockDetailDialog(detail) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }; await sheet.ShowAsync();
                }
            }
            else
            {
                ((TextBox)_intermediatePage.FindName("SearchBox")).Text = route.Search ?? string.Empty;
                await _intermediatePage.LoadAsync();
                if (revision != _navigationRevision || !IsWorkspaceRouteAllowed("intermediate")) return;
                if (route.RecordId is {} id && await _intermediatePage.ViewModel.OpenDetailAsync(id, CancellationToken.None) && revision == _navigationRevision && IsWorkspaceRouteAllowed("intermediate"))
                    await _intermediatePage.ShowDetailAsync(_intermediatePage.ViewModel.Detail!);
            }
        }
    }

    private async void OnRetryAccessClick(object sender, RoutedEventArgs e) => await RefreshAccessAsync();

    private async void OnNewStandardClick(object sender, RoutedEventArgs e) =>
        await _referenceMaterialsPage.OpenCreateDialogAsync();

    private void UpdatePreparationAction()
    {
        PreparationsNewLabel.Text = _preparationsPage.CreateLabel;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PreparationsNewButton, _preparationsPage.CreateLabel);
        PreparationsNewButton.IsEnabled = _preparationsPage.CanCreate;
        if (PreparationsHost.Visibility == Visibility.Visible)
        {
            PreparationsNewButton.Visibility = _preparationsPage.CanCreate ? Visibility.Visible : Visibility.Collapsed;
            MainNavigation.Header = _preparationsPage.IsCommercialWorkspaceOpen ? null : _moduleHeader;
            MainNavigation.AlwaysShowHeader = !_preparationsPage.IsCommercialWorkspaceOpen;
        }
    }
    private async void OnNewPreparationClick(object sender, RoutedEventArgs e) => await _preparationsPage.OpenCreateAsync();

    private sealed record SystemSearchResult(string Label, string Module, string? Search = null, Guid? Id = null)
    { public override string ToString() => Label; }

    private void OnSystemSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (SelectedWorkspace != "laboratory") { sender.ItemsSource = null; return; }
        var options = new List<SystemSearchResult> { new("Inicio", "home") };
        if (ViewModel.CanViewReferenceMaterials) options.Add(new("Estándares", "standards"));
        if (ViewModel.CanViewStock) options.Add(new("Stock", "stock"));
        if (ViewModel.CanViewIntermediate) options.Add(new("Intermedia", "intermediate"));
        if (_dashboard?.ViewModel.Data is {} data)
            options.AddRange(DashboardAnalytics.PrioritySample(data).Select(m => new SystemSearchResult(m.Name, m.Kind == "Standard" ? "standards" : m.Kind == "Stock" ? "stock" : "intermediate", m.Name, m.Id)));
        sender.ItemsSource = options.Where(o => o.Label.Contains(sender.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Take(8).ToArray();
    }
    private async void OnSystemSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (SelectedWorkspace != "laboratory") { sender.ItemsSource = null; sender.Text = string.Empty; return; }
        var result = args.ChosenSuggestion as SystemSearchResult;
        result ??= (sender.ItemsSource as IEnumerable<SystemSearchResult>)?.FirstOrDefault(o => string.Equals(o.Label, args.QueryText.Trim(), StringComparison.OrdinalIgnoreCase));
        if (result?.Module == "home") { MainNavigation.SelectedItem = HomeItem; return; }
        if (result is not null) await NavigateDashboardAsync(new(result.Module, Search: result.Search, RecordId: result.Id));
        else if (!string.IsNullOrWhiteSpace(args.QueryText))
        {
            var module = ViewModel.CanViewReferenceMaterials ? "standards" : ViewModel.CanViewStock ? "stock" : ViewModel.CanViewIntermediate ? "intermediate" : null;
            if (module is not null) await NavigateDashboardAsync(new(module, Search: args.QueryText.Trim()));
        }
        sender.Text = string.Empty;
    }

}
