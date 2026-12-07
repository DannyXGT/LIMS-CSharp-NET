using System.Globalization;
using Lims.Contracts.ChemicalSupplies;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Views;

internal sealed class ChemicalSupplyEditor : ContentDialog
{
    private readonly Dictionary<string, TextBox> _text = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CalendarDatePicker> _dates = new(StringComparer.Ordinal);
    private readonly StackPanel _sections = new() { Spacing = 14, MinWidth = 260 };
    private readonly List<(Grid Grid, List<FrameworkElement> Inputs)> _groups = [];
    private readonly TextBlock _balanceText = ChemicalSupplyPresentation.Text("Ingresa las cantidades y su unidad para revisar la disponibilidad.", 11, true);
    private readonly ProgressBar _balance = new() { Minimum = 0, Maximum = 100, Height = 5, MinHeight = 5 };
    private bool _saving;
    private readonly ComboBox _laboratory = new() { Header = "Laboratorio *", PlaceholderText = "Seleccionar laboratorio", ItemsSource = ChemicalSupplyLaboratories.All, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _status = new() { Header = "Estado *", ItemsSource = ChemicalSupplyStatuses.All, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly InfoBar _message = new() { IsClosable = false, Severity = InfoBarSeverity.Error };
    private readonly TextBox _reason = new() { Header = "Motivo del cambio *", MaxLength = 1000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64 };
    private readonly bool _readOnly;
    private readonly List<FrameworkElement> _inputs = [];
    private readonly StackPanel _content = new() { Spacing = 12 };
    private readonly ScrollViewer _scroll;

    public ChemicalSupplyEditor(ChemicalSupplyData data, string title, bool reasonRequired, bool readOnly, XamlRoot root)
    {
        XamlRoot = root; Title = title; _readOnly = readOnly;
        Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"];
        PrimaryButtonStyle = (Style)Application.Current.Resources["LimsPrimaryButtonStyle"];
        CloseButtonStyle = (Style)Application.Current.Resources["LimsSecondaryButtonStyle"];
        Language = "es-GT";
        _status.Style = (Style)Application.Current.Resources["LimsCompactComboBoxStyle"];
        _laboratory.Style = (Style)Application.Current.Resources["LimsCompactComboBoxStyle"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_laboratory, "Laboratorio");
        _reason.Style = (Style)Application.Current.Resources["LimsCompactTextBoxStyle"];
        PrimaryButtonText = readOnly ? string.Empty : "Guardar suministro"; CloseButtonText = readOnly ? "Cerrar" : "Cancelar";
        DefaultButton = ContentDialogButton.None;
        Resources["ContentDialogMaxWidth"] = 980d;
        AddGroup("Identificación del reactivo", "Relaciona el reactivo con su método y conserva los datos del fabricante y del lote.", Lims.DesignSystem.Controls.LimsIconKind.ReferenceMaterials);
        Add(_laboratory); _laboratory.SelectedItem = data.Laboratory;
        AddText("MethodName", "Nombre del método *", data.MethodName, 200);
        AddText("ReagentName", "Nombre del reactivo *", data.ReagentName, 300);
        AddText("CasNumber", "Número CAS", data.CasNumber, 60);
        AddText("Manufacturer", "Fabricante *", data.Manufacturer, 200);
        AddText("ProductCode", "Código de producto", data.ProductCode, 100);
        AddText("LotNumber", "Número de lote *", data.LotNumber, 100);
        AddGroup("Especificación química", "Registra el grado y la concentración con su unidad, cuando aplique.", Lims.DesignSystem.Controls.LimsIconKind.Standards);
        AddText("PurityGrade", "Grado de pureza", data.PurityGrade, 100, "ACS, HPLC, LC-MS, Trace Analysis…");
        AddText("Concentration", "Concentración", data.Concentration, 150, "Indique valor y unidad, si aplica");
        AddGroup("Fechas de control", "Se consideran ambos vencimientos. El vencimiento después de apertura requiere una fecha de apertura.", Lims.DesignSystem.Controls.LimsIconKind.Calendar);
        AddDate("ReceivedDate", "Fecha de recepción *", data.ReceivedDate);
        AddDate("OpenedDate", "Fecha de apertura", data.OpenedDate);
        AddDate("ManufacturerExpiryDate", "Vencimiento del fabricante", data.ManufacturerExpiryDate);
        AddDate("AfterOpeningExpiryDate", "Vencimiento después de apertura", data.AfterOpeningExpiryDate);
        AddGroup("Inventario y disponibilidad", "Usa la misma unidad para la cantidad recibida y la cantidad disponible.", Lims.DesignSystem.Controls.LimsIconKind.Inventory);
        AddText("ReceivedQuantity", "Cantidad recibida *", data.ReceivedQuantity == 0 ? "" : data.ReceivedQuantity.ToString("0.######", CultureInfo.CurrentCulture), 20);
        AddText("AvailableQuantity", "Cantidad disponible *", data.AvailableQuantity.ToString("0.######", CultureInfo.CurrentCulture), 20);
        AddText("Unit", "Unidad *", data.Unit, 30, "g, kg, mg, mL, L…");
        Add(_status); _status.SelectedItem = data.Status;
        var balance = new StackPanel { Spacing = 7, Margin = new Thickness(0, 10, 0, 0) }; balance.Children.Add(_balance); balance.Children.Add(_balanceText);
        ((StackPanel)((Border)_sections.Children[^1]).Child).Children.Add(balance);
        foreach (var key in new[] { "ReceivedQuantity", "AvailableQuantity", "Unit" }) _text[key].TextChanged += (_, _) => UpdateBalance();
        UpdateBalance();
        AddGroup("Almacenamiento y responsabilidad", "Define dónde se conserva, bajo qué condiciones y quién controla el suministro.", Lims.DesignSystem.Controls.LimsIconKind.User);
        AddText("StorageConditions", "Condiciones de almacenamiento", data.StorageConditions, 500);
        AddText("StorageLocation", "Ubicación de almacenamiento", data.StorageLocation, 200);
        AddText("Responsible", "Responsable *", data.Responsible, 200);
        AddText("Notes", "Observaciones", data.Notes, 4000);
        _text["Notes"].AcceptsReturn = true; _text["Notes"].TextWrapping = TextWrapping.Wrap; _text["Notes"].MinHeight = 70;
        if (!readOnly) _content.Children.Add(new TextBlock { Text = "Los campos con * son obligatorios. Las cantidades admiten hasta 6 decimales.", TextWrapping = TextWrapping.Wrap });
        _content.Children.Add(_message); _content.Children.Add(_sections);
        if (reasonRequired) _content.Children.Add(ChemicalSupplyPresentation.Surface(_reason));
        _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(180, root.Size.Height - 240) };
        Content = _scroll;
        foreach (var input in _inputs) input.IsHitTestVisible = !readOnly;
        foreach (var input in _inputs.OfType<Control>()) input.IsEnabled = !readOnly;
        _reason.Visibility = reasonRequired ? Visibility.Visible : Visibility.Collapsed;
        _content.SizeChanged += (_, args) => Arrange(args.NewSize.Width < 560);
        root.Changed += OnRootChanged;
        Closed += (_, _) => root.Changed -= OnRootChanged;
        Closing += (_, args) => { if (_saving) args.Cancel = true; };
        Resize();
        Arrange(root.Size.Width < 700);
    }

    public ChemicalSupplyData? Value { get; private set; }
    public string Reason => _reason.Text.Trim();
    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();
    private void Resize()
    {
        _content.Width = Math.Clamp(XamlRoot.Size.Width - 100, 260, 880);
        _scroll.MaxHeight = Math.Max(160, XamlRoot.Size.Height - 240);
    }
    public void Error(string message) { _message.Message = message; _message.IsOpen = true; _scroll.ChangeView(null, 0, null); }
    public void SetSaving(bool saving)
    {
        _saving = saving; IsPrimaryButtonEnabled = !saving; _sections.IsHitTestVisible = !saving; _reason.IsEnabled = !saving;
        PrimaryButtonText = saving ? "Guardando…" : "Guardar suministro";
    }
    private void UpdateBalance()
    {
        if (Number("ReceivedQuantity", out var received) && Number("AvailableQuantity", out var available) && received > 0 && available >= 0 && available <= received)
        {
            var percent = (double)(available / received * 100); _balance.Value = percent;
            _balanceText.Text = $"{ChemicalSupplyPresentation.Quantity(available, _text["Unit"].Text)} disponibles de {ChemicalSupplyPresentation.Quantity(received, _text["Unit"].Text)} recibidos · {percent:0.#} %";
        }
        else { _balance.Value = 0; _balanceText.Text = "La cantidad disponible debe estar entre cero y la cantidad recibida."; }
    }
    public bool ReadValue()
    {
        if (_readOnly) return false;
        if (_laboratory.SelectedItem is not string laboratory || !ChemicalSupplyLaboratories.All.Contains(laboratory, StringComparer.Ordinal))
        { Error("Seleccione un laboratorio."); _laboratory.Focus(FocusState.Programmatic); return false; }
        var required = new[] { "MethodName", "ReagentName", "Manufacturer", "LotNumber", "Unit", "Responsible" };
        var missing = required.FirstOrDefault(key => string.IsNullOrWhiteSpace(_text[key].Text));
        if (missing is not null) { Error("Complete los campos obligatorios."); _text[missing].Focus(FocusState.Programmatic); return false; }
        if (!Number("ReceivedQuantity", out var received) || !Number("AvailableQuantity", out var available))
        { Error("Ingrese cantidades numéricas válidas, sin separadores de miles."); _text["ReceivedQuantity"].Focus(FocusState.Programmatic); return false; }
        if (Date("ReceivedDate") is not { } receivedDate) { Error("Seleccione la fecha de recepción."); return false; }
        if (_reason.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(Reason)) { Error("Indique el motivo del cambio."); return false; }
        if (received <= 0 || available < 0 || available > received || decimal.Round(received, 6) != received || decimal.Round(available, 6) != available)
        { Error("Revise las cantidades: la recibida debe ser positiva y la disponible entre cero y la recibida; máximo 6 decimales."); return false; }
        Value = new(T("MethodName")!, T("ReagentName")!, T("CasNumber"), T("Manufacturer")!, T("ProductCode"), T("LotNumber")!,
            T("PurityGrade"), T("Concentration"), receivedDate, Date("OpenedDate"), Date("ManufacturerExpiryDate"), Date("AfterOpeningExpiryDate"),
            received, available, T("Unit")!, T("StorageConditions"), T("StorageLocation"), (string)_status.SelectedItem, T("Responsible")!, T("Notes"), laboratory);
        return true;
    }
    private string? T(string key) => string.IsNullOrWhiteSpace(_text[key].Text) ? null : _text[key].Text.Trim();
    private DateOnly? Date(string key) => _dates[key].Date is { } date ? new DateOnly(date.Year, date.Month, date.Day) : null;
    private bool Number(string key, out decimal number) => decimal.TryParse(_text[key].Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
    private void AddText(string key, string header, string? value, int max, string? placeholder = null)
    {
        var input = new TextBox { Header = header, Text = value ?? string.Empty, MaxLength = max, PlaceholderText = placeholder ?? string.Empty, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top,
            Style = (Style)Application.Current.Resources["LimsCompactTextBoxStyle"] };
        _text.Add(key, input); Add(input);
    }
    private void AddDate(string key, string header, DateOnly? value)
    {
        var input = new CalendarDatePicker { Header = header, PlaceholderText = "Seleccionar fecha", HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = (Style)Application.Current.Resources["LimsCompactCalendarStyle"],
            MinDate = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero), MaxDate = new DateTimeOffset(2200, 12, 31, 0, 0, 0, TimeSpan.Zero) };
        if (value is { } date) input.Date = new DateTimeOffset(date.Year, date.Month, date.Day, 12, 0, 0, TimeSpan.Zero);
        _dates.Add(key, input); Add(input);
    }
    private void AddGroup(string title, string description, Lims.DesignSystem.Controls.LimsIconKind icon)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 14 };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var body = new StackPanel { Spacing = 12 }; body.Children.Add(ChemicalSupplyDetailDialog.SectionTitle(title, icon));
        body.Children.Add(ChemicalSupplyPresentation.Text(description, 11, true)); body.Children.Add(grid);
        _sections.Children.Add(ChemicalSupplyPresentation.Surface(body)); _groups.Add((grid, []));
    }
    private void Add(FrameworkElement input) { _inputs.Add(input); _groups[^1].Inputs.Add(input); _groups[^1].Grid.Children.Add(input); }
    private void Arrange(bool narrow)
    {
        var columns = narrow ? 1 : 2;
        foreach (var (grid, inputs) in _groups)
        {
            grid.RowDefinitions.Clear(); grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            for (var i = 0; i < (inputs.Count + columns - 1) / columns; i++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (var i = 0; i < inputs.Count; i++) { Grid.SetRow(inputs[i], i / columns); Grid.SetColumn(inputs[i], i % columns); }
        }
    }
}
