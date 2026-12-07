using System.Globalization;
using Lims.Contracts.ChemicalSupplies;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Lims.Desktop.Views;

public sealed partial class ChemicalSuppliesPage
{
    private readonly ComboBox _laboratory = new(), _method = new(), _location = new(), _expiry = new(), _sort = new();
    private readonly TextBlock _filteredCount = ChemicalSupplyPresentation.Text("Selecciona un lote para consultar su ficha y gestionar el registro.", 12, true);
    private readonly TextBlock _selectionText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock[] _metricValues = [new(), new(), new(), new()];
    private readonly Grid _workspace = new() { ColumnSpacing = 0 }, _tableData = new() { Width = 900 }, _advanced = new() { ColumnSpacing = 12, RowSpacing = 10, Visibility = Visibility.Collapsed };
    private readonly ContentControl _inspector = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel _selectionActions = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Grid _selectionBar = new() { ColumnSpacing = 10, Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _tableViewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Grid _overview = new() { ColumnSpacing = 0 };
    private readonly TextBlock _compactOverview = ChemicalSupplyPresentation.Text("Resumen de inventario", 12, true);
    private readonly Grid _quickFilters = new() { ColumnSpacing = 10 };
    private Style _regularRowStyle = null!, _compactRowStyle = null!;
    private bool _compactHeight;
    private readonly StackPanel _emptyState = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 330, Margin = new Thickness(24), Visibility = Visibility.Collapsed };
    private Button _more = null!;
    private bool _updatingFilters;
    private DateOnly _assessmentDate = ChemicalSupplyPresentation.Today;

    private void BuildLayout()
    {
        var root = new Grid { RowSpacing = 0 };
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) root.RowDefinitions.Add(new() { Height = height });
        var labels = new[] { "LOTES REGISTRADOS", "DISPONIBLES", "POR VENCER", "VENCIDOS" };
        var notes = new[] { "Registros no eliminados", "Con existencia utilizable", "Próximos 30 días", "Requieren revisión" };
        var icons = new[] { LimsIconKind.Inventory, LimsIconKind.Availability, LimsIconKind.Calendar, LimsIconKind.Alerts };
        var colors = new[] { "LimsAccentBrush", "LimsSuccessBrush", "LimsWarningBrush", "LimsDangerBrush" };
        for (var i = 0; i < 4; i++)
        {
            _overview.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var metric = new Grid { Padding = new Thickness(16, 12, 12, 12), ColumnSpacing = 8, BorderBrush = ChemicalSupplyPresentation.Brush("LimsBorderBrush"), BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0) };
            metric.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); metric.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 2 };
            var label = ChemicalSupplyPresentation.Text(labels[i], 10, true); label.CharacterSpacing = 50; label.TextWrapping = TextWrapping.NoWrap; label.TextTrimming = TextTrimming.CharacterEllipsis;
            _metricValues[i].Text = "—"; _metricValues[i].FontSize = 26; _metricValues[i].FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; _metricValues[i].Foreground = ChemicalSupplyPresentation.Brush(colors[i]);
            text.Children.Add(label); text.Children.Add(_metricValues[i]);
            var icon = ChemicalSupplyPresentation.Icon(icons[i], colors[i], 22); icon.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(icon, 1);
            metric.Children.Add(text); metric.Children.Add(icon); ToolTipService.SetToolTip(metric, notes[i]); Grid.SetColumn(metric, i); _overview.Children.Add(metric);
        }
        ToolTipService.SetToolTip(_overview, "Resumen de todos los registros de la búsqueda, laboratorio, método y ubicación. Excluye eliminados y no cambia al paginar.");
        var overviewContent = new Grid(); overviewContent.Children.Add(_overview);
        _compactOverview.Margin = new Thickness(12, 8, 12, 8); _compactOverview.Visibility = Visibility.Collapsed; overviewContent.Children.Add(_compactOverview);
        var overviewSurface = ChemicalSupplyPresentation.Surface(overviewContent, 0); overviewSurface.Margin = new Thickness(0, 0, 0, 10); root.Children.Add(overviewSurface);

        var filters = new StackPanel { Spacing = 10 };
        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); searchRow.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _search.Style = (Style)Application.Current.Resources["LimsCompactSearchStyle"]; _search.PlaceholderText = "Buscar reactivo, CAS, lote, fabricante o código…";
        AutomationProperties.SetName(_search, "Buscar suministros químicos"); searchRow.Children.Add(_search);
        var apply = Button("Buscar", ApplyFiltersAsync); Grid.SetColumn(apply, 1); searchRow.Children.Add(apply);
        var toggle = Button("Filtros", ShowFiltersAsync);
        Grid.SetColumn(toggle, 2); searchRow.Children.Add(toggle); filters.Children.Add(searchRow);
        var quick = _quickFilters;
        for (var i = 0; i < 4; i++) quick.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        ConfigureCombo(_laboratory, "Laboratorio", ["Todos los laboratorios", ..ChemicalSupplyLaboratories.All]);
        ConfigureCombo(_status, "Estado", ["Todos los estados", ..ChemicalSupplyStatuses.All]);
        ConfigureCombo(_expiry, "Vencimiento", ["Cualquier vencimiento", "Por vencer · 30 días", "Sin fecha de vencimiento"]);
        ConfigureCombo(_sort, "Ordenar inventario", ["Ingresos recientes", "Vencimiento más cercano", "Nombre del reactivo"]);
        quick.Children.Add(_laboratory); Grid.SetColumn(_status, 1); quick.Children.Add(_status); Grid.SetColumn(_expiry, 2); quick.Children.Add(_expiry); Grid.SetColumn(_sort, 3); quick.Children.Add(_sort); filters.Children.Add(quick);
        _advanced.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); _advanced.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        _advanced.RowDefinitions.Add(new() { Height = GridLength.Auto }); _advanced.RowDefinitions.Add(new() { Height = GridLength.Auto });
        ConfigureCombo(_method, "Método", ["Todos los métodos"]); ConfigureCombo(_location, "Ubicación", ["Todas las ubicaciones"]);
        _method.Header = "Método"; _location.Header = "Ubicación";
        _advanced.Children.Add(_method); Grid.SetColumn(_location, 1); _advanced.Children.Add(_location);
        Grid.SetRow(_deleted, 1); _advanced.Children.Add(_deleted);
        var clear = Button("Limpiar filtros", ClearFiltersAsync); Grid.SetRow(clear, 1); Grid.SetColumn(clear, 1); clear.HorizontalAlignment = HorizontalAlignment.Right; _advanced.Children.Add(clear); filters.Children.Add(_advanced);
        var filterSurface = ChemicalSupplyPresentation.Surface(filters, 12); filterSurface.Margin = new Thickness(0, 0, 0, 10); Grid.SetRow(filterSurface, 1); root.Children.Add(filterSurface);
        _search.QuerySubmitted += async (_, _) => await ApplyFiltersAsync();
        foreach (var combo in new[] { _laboratory, _status, _expiry, _sort, _method, _location }) combo.SelectionChanged += async (_, _) => { if (!_updatingFilters) await ApplyFiltersAsync(); };
        _deleted.Checked += async (_, _) => await ApplyFiltersAsync(); _deleted.Unchecked += async (_, _) => { if (!_updatingFilters) await ApplyFiltersAsync(); };
        _message.Closed += (_, _) => _message.Margin = new Thickness(0);
        Grid.SetRow(_message, 2); root.Children.Add(_message); Grid.SetRow(_progress, 3); root.Children.Add(_progress);

        var tableArea = new Grid(); tableArea.RowDefinitions.Add(new() { Height = GridLength.Auto }); tableArea.RowDefinitions.Add(new() { Height = GridLength.Auto }); tableArea.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var heading = new Grid { Padding = new Thickness(14, 12, 14, 12), ColumnSpacing = 12 };
        heading.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); heading.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var headingText = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var title = ChemicalSupplyPresentation.Text("Inventario de reactivos", 16); title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        headingText.Children.Add(title); headingText.Children.Add(_filteredCount); heading.Children.Add(headingText);
        _create = Button("Nuevo suministro", () => OpenEditorAsync("new"), true); Grid.SetColumn(_create, 1); heading.Children.Add(_create); tableArea.Children.Add(heading);
        _selectionBar.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); _selectionBar.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); _selectionBar.Padding = new Thickness(14, 0, 14, 10);
        _selectionBar.Children.Add(_selectionText);
        _view = Button("Ver ficha", () => OpenEditorAsync("view")); _edit = Button("Editar", () => OpenEditorAsync("edit")); _history = Button("Historial", HistoryAsync);
        _more = Button("Más", () => Task.CompletedTask);
        var menu = new MenuFlyout();
        _replace = new MenuFlyoutItem { Text = "Reemplazar", Icon = new SymbolIcon(Symbol.Switch) }; _replace.Click += async (_, _) => await OpenEditorAsync("replace");
        _delete = new MenuFlyoutItem { Text = "Eliminar", Icon = new SymbolIcon(Symbol.Delete) }; _delete.Click += async (_, _) => await DeleteAsync();
        menu.Items.Add(_replace); menu.Items.Add(new MenuFlyoutSeparator()); menu.Items.Add(_delete); _more.Flyout = menu;
        foreach (var button in new[] { _view, _edit, _history, _more }) _selectionActions.Children.Add(button);
        Grid.SetColumn(_selectionActions, 1); _selectionBar.Children.Add(_selectionActions); Grid.SetRow(_selectionBar, 1); tableArea.Children.Add(_selectionBar);

        BuildTable();
        _emptyState.Children.Add(ChemicalSupplyPresentation.Icon(LimsIconKind.Inventory, "LimsTextTertiaryBrush", 32));
        _empty.Visibility = Visibility.Visible; _empty.TextWrapping = TextWrapping.Wrap; _empty.TextAlignment = TextAlignment.Center;
        _emptyState.Children.Add(_empty); var hint = ChemicalSupplyPresentation.Text("Cambia la búsqueda o limpia los filtros para consultar otros lotes.", 12, true); hint.TextAlignment = TextAlignment.Center; _emptyState.Children.Add(hint);
        var tableBody = new Grid(); tableBody.Children.Add(_tableViewport); tableBody.Children.Add(_emptyState); Grid.SetRow(tableBody, 2); tableArea.Children.Add(tableBody);
        _workspace.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); _workspace.ColumnDefinitions.Add(new() { Width = new GridLength(0) }); _workspace.ColumnDefinitions.Add(new() { Width = new GridLength(0) });
        _workspace.Children.Add(ChemicalSupplyPresentation.Surface(tableArea, 0)); Grid.SetColumn(_inspector, 2); _workspace.Children.Add(_inspector);
        _workspace.Margin = new Thickness(0, 0, 0, 10); Grid.SetRow(_workspace, 4); root.Children.Add(_workspace);
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        footer.Children.Add(_summary); _summary.FontSize = 12; _summary.Foreground = ChemicalSupplyPresentation.Brush("LimsTextSecondaryBrush");
        _previous = Button("Anterior", async () => { _page--; await LoadAsync(); }); _next = Button("Siguiente", async () => { _page++; await LoadAsync(); });
        Grid.SetColumn(_previous, 1); Grid.SetColumn(_next, 2); footer.Children.Add(_previous); footer.Children.Add(_next); Grid.SetRow(footer, 5); root.Children.Add(footer);
        Content = root; SizeChanged += (_, _) => ArrangeWorkspace(); _tableViewport.SizeChanged += (_, _) => _tableData.Width = Math.Max(820, _tableViewport.ActualWidth);
        _table.SelectionChanged += (_, _) => { RenderSelection(); UpdateActions(); };
        _table.DoubleTapped += async (_, _) => { if (Selected is not null) await OpenEditorAsync("view"); };
        RenderSelection();
    }

    private void BuildTable()
    {
        _tableData.RowDefinitions.Add(new() { Height = GridLength.Auto }); _tableData.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        const string columns = "<Grid.ColumnDefinitions><ColumnDefinition Width='2.3*'/><ColumnDefinition Width='1.15*'/><ColumnDefinition Width='1.3*'/><ColumnDefinition Width='1.5*'/><ColumnDefinition Width='1.2*'/><ColumnDefinition Width='1.4*'/></Grid.ColumnDefinitions>";
        var header = (Grid)XamlReader.Load("<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Padding='14,10' ColumnSpacing='12' Background='{ThemeResource LimsSurfaceSecondaryBrush}'>" + columns +
            "<TextBlock Text='REACTIVO / MÉTODO' FontSize='10' FontWeight='SemiBold'/><TextBlock Grid.Column='1' Text='LOTE / GRADO' FontSize='10'/><TextBlock Grid.Column='2' Text='EXISTENCIA' FontSize='10'/><TextBlock Grid.Column='3' Text='VENCIMIENTO' FontSize='10'/><TextBlock Grid.Column='4' Text='ESTADO' FontSize='10'/><TextBlock Grid.Column='5' Text='UBICACIÓN' FontSize='10'/></Grid>");
        _tableData.Children.Add(header);
        _table.ItemContainerStyle = (Style)XamlReader.Load("<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ListViewItem'><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Padding' Value='14,8'/><Setter Property='MinHeight' Value='76'/></Style>");
        _regularRowStyle = _table.ItemContainerStyle;
        _compactRowStyle = new Style(typeof(ListViewItem)) { BasedOn = _regularRowStyle };
        _compactRowStyle.Setters.Add(new Setter(Control.MinHeightProperty, 56d)); _compactRowStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 5, 14, 5)));
        _table.ItemTemplate = (DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:design='using:Lims.DesignSystem.Controls'><Grid ColumnSpacing='12'>" + columns + """
            <StackPanel Spacing='4' VerticalAlignment='Center'>
                <TextBlock Text='{Binding Data.ReagentName}' FontWeight='SemiBold' TextTrimming='CharacterEllipsis' ToolTipService.ToolTip='{Binding Identity}'/>
                <TextBlock Text='{Binding Data.MethodName}' FontSize='11' Foreground='{ThemeResource LimsTextSecondaryBrush}' TextTrimming='CharacterEllipsis' ToolTipService.ToolTip='{Binding Data.MethodName}'/>
            </StackPanel>
            <StackPanel Grid.Column='1' Spacing='4' VerticalAlignment='Center'><TextBlock Text='{Binding Data.LotNumber}' FontSize='12' TextTrimming='CharacterEllipsis'/><TextBlock Text='{Binding Lifecycle}' FontSize='11' Foreground='{ThemeResource LimsTextSecondaryBrush}' TextTrimming='CharacterEllipsis'/></StackPanel>
            <StackPanel Grid.Column='2' Spacing='5' VerticalAlignment='Center'><TextBlock Text='{Binding Quantity}' FontWeight='SemiBold' FontSize='12' TextTrimming='CharacterEllipsis'/><ProgressBar Value='{Binding Percentage}' Minimum='0' Maximum='100' Height='4' MinHeight='4' Foreground='{ThemeResource LimsAccentBrush}' ToolTipService.ToolTip='{Binding PercentLabel}'/><TextBlock Text='{Binding Received}' FontSize='10' Foreground='{ThemeResource LimsTextSecondaryBrush}' TextTrimming='CharacterEllipsis'/></StackPanel>
            <StackPanel Grid.Column='3' Spacing='4' VerticalAlignment='Center' ToolTipService.ToolTip='{Binding ExpiryDistance}'><TextBlock Text='{Binding Expiry}' FontSize='12' Foreground='{Binding ExpiryBrush}' TextTrimming='CharacterEllipsis'/><TextBlock Text='{Binding ExpiryOrigin}' FontSize='10' Foreground='{ThemeResource LimsTextSecondaryBrush}' TextTrimming='CharacterEllipsis'/></StackPanel>
            <design:StatusBadge Grid.Column='4' Text='{Binding EffectiveStatus}' Tone='{Binding StatusTone}' HorizontalAlignment='Left' VerticalAlignment='Center'/>
            <StackPanel Grid.Column='5' Spacing='4' VerticalAlignment='Center'><TextBlock Text='{Binding Data.StorageLocation}' FontSize='12' TextTrimming='CharacterEllipsis' ToolTipService.ToolTip='{Binding Data.StorageLocation}'/><TextBlock Text='{Binding Data.Responsible}' FontSize='10' Foreground='{ThemeResource LimsTextSecondaryBrush}' TextTrimming='CharacterEllipsis'/></StackPanel>
            </Grid></DataTemplate>
            """);
        Grid.SetRow(_table, 1); _tableData.Children.Add(_table); _tableViewport.Content = _tableData;
    }

    private static void ConfigureCombo(ComboBox combo, string name, IEnumerable<string> options)
    {
        combo.Style = (Style)Application.Current.Resources["LimsCompactComboBoxStyle"]; combo.HorizontalAlignment = HorizontalAlignment.Stretch; combo.MinWidth = 0;
        foreach (var option in options) combo.Items.Add(option); combo.SelectedIndex = 0;
        AutomationProperties.SetName(combo, name); ToolTipService.SetToolTip(combo, name);
    }
    private ChemicalSupplyFilter CurrentFilter() => new(_method.SelectedIndex > 0 ? _method.SelectedItem as string : null, _location.SelectedIndex > 0 ? _location.SelectedItem as string : null,
        _expiry.SelectedIndex switch { 1 => "soon", 2 => "missing", _ => null }, _sort.SelectedIndex switch { 1 => "expiry", 2 => "name", _ => null },
        _laboratory.SelectedIndex > 0 ? _laboratory.SelectedItem as string : null);
    private Task ApplyFiltersAsync() { if (_updatingFilters) return Task.CompletedTask; _page = 1; return LoadAsync(); }
    private async Task ClearFiltersAsync()
    {
        _updatingFilters = true;
        try { _search.Text = string.Empty; foreach (var combo in new[] { _laboratory, _status, _expiry, _sort, _method, _location }) combo.SelectedIndex = 0; _deleted.IsChecked = false; }
        finally { _updatingFilters = false; }
        await ApplyFiltersAsync();
    }
    private void UpdateFacets(ChemicalSupplyPage page)
    {
        _updatingFilters = true;
        try { Fill(_method, "Todos los métodos", page.Methods); Fill(_location, "Todas las ubicaciones", page.Locations); }
        finally { _updatingFilters = false; }
        static void Fill(ComboBox combo, string first, IReadOnlyList<string> options)
        {
            var selected = combo.SelectedIndex > 0 ? combo.SelectedItem as string : null;
            combo.Items.Clear(); combo.Items.Add(first); foreach (var option in options) combo.Items.Add(option);
            if (selected is not null && !options.Contains(selected, StringComparer.Ordinal)) combo.Items.Add(selected);
            combo.SelectedItem = selected ?? first;
        }
    }
    private void UpdateOverview(ChemicalSupplyPage page)
    {
        var values = page.Overview is { } data ? new[] { data.Total, data.Available, data.ExpiringSoon, data.Expired } : null;
        for (var i = 0; i < 4; i++) _metricValues[i].Text = values?[i].ToString("N0", CultureInfo.CurrentCulture) ?? "—";
        _compactOverview.Text = page.Overview is { } overview ? $"{overview.Total} lotes  ·  {overview.Available} disponibles  ·  {overview.ExpiringSoon} por vencer  ·  {overview.Expired} vencidos" : "Resumen no disponible";
    }
    private void ResetOverview() { foreach (var value in _metricValues) value.Text = "—"; _compactOverview.Text = "Resumen no disponible"; }
    private void SetEmpty(bool empty) => _emptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    private void RenderSelection()
    {
        _selectionBar.Visibility = Selected is null ? Visibility.Collapsed : Visibility.Visible;
        _selectionText.Text = Selected is { } selected ? "Lote " + selected.Data.LotNumber : string.Empty;
        _inspector.Content = Selected is { } supply ? ChemicalSupplyDetailDialog.BuildOverview(supply, _assessmentDate) : ChemicalSupplyPresentation.Surface(ChemicalSupplyPresentation.Text("Selecciona un lote para ver disponibilidad, vencimiento y almacenamiento.", 13, true));
    }
    private void ArrangeWorkspace()
    {
        _compactHeight = ActualHeight < 500;
        _overview.Visibility = _compactHeight ? Visibility.Collapsed : Visibility.Visible; _compactOverview.Visibility = _compactHeight ? Visibility.Visible : Visibility.Collapsed;
        _quickFilters.Visibility = _compactHeight ? Visibility.Collapsed : Visibility.Visible;
        if (_compactHeight) _advanced.Visibility = Visibility.Collapsed;
        _table.ItemContainerStyle = _compactHeight ? _compactRowStyle : _regularRowStyle;
        var wide = ActualWidth >= 1180;
        _workspace.ColumnDefinitions[1].Width = new GridLength(wide ? 14 : 0); _workspace.ColumnDefinitions[2].Width = new GridLength(wide ? 300 : 0);
        _inspector.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        _selectionText.Visibility = ActualWidth >= 800 ? Visibility.Visible : Visibility.Collapsed;
        _tableData.Width = Math.Max(820, _tableViewport.ActualWidth);
    }
    private async Task ShowFiltersAsync()
    {
        if (!_compactHeight) { _advanced.Visibility = _advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; return; }
        var body = new StackPanel { Spacing = 14, Width = Math.Clamp(XamlRoot.Size.Width - 110, 260, 600) };
        var originals = new[] { _laboratory, _status, _expiry, _sort, _method, _location };
        var labels = new[] { "Laboratorio", "Estado", "Vencimiento", "Ordenar por", "Método", "Ubicación" };
        var inputs = new List<ComboBox>();
        for (var i = 0; i < originals.Length; i++)
        {
            var input = new ComboBox { Header = labels[i] }; ConfigureCombo(input, labels[i], originals[i].Items.Cast<string>()); input.SelectedIndex = originals[i].SelectedIndex;
            body.Children.Add(input); inputs.Add(input);
        }
        var deleted = new CheckBox { Content = "Incluir eliminados", IsChecked = _deleted.IsChecked }; body.Children.Add(deleted);
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Filtrar inventario", PrimaryButtonText = "Aplicar filtros", SecondaryButtonText = "Limpiar", CloseButtonText = "Cancelar", Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"], PrimaryButtonStyle = (Style)Application.Current.Resources["LimsPrimaryButtonStyle"], Content = new ScrollViewer { Content = body, MaxHeight = Math.Max(180, XamlRoot.Size.Height - 240), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        dialog.Resources["ContentDialogMaxWidth"] = 720d;
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary) { await ClearFiltersAsync(); return; }
        if (result != ContentDialogResult.Primary) return;
        _updatingFilters = true;
        try { for (var i = 0; i < originals.Length; i++) originals[i].SelectedIndex = inputs[i].SelectedIndex; _deleted.IsChecked = deleted.IsChecked; }
        finally { _updatingFilters = false; }
        await ApplyFiltersAsync();
    }
}
