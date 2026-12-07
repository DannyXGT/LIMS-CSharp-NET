using Lims.Contracts.ChemicalSupplies;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Views;

internal sealed class ChemicalSupplyDetailDialog : ContentDialog
{
    private readonly StackPanel _content = new() { Spacing = 16 };
    private readonly ScrollViewer _scroll;
    private readonly List<Grid> _fieldGroups = [];

    public ChemicalSupplyDetailDialog(ChemicalSupply supply, XamlRoot root, DateOnly assessmentDate)
    {
        XamlRoot = root; Title = "Ficha del suministro"; CloseButtonText = "Cerrar";
        Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"]; Resources["ContentDialogMaxWidth"] = 1020d;
        var d = supply.Data;
        _content.Children.Add(Hero(supply));
        _content.Children.Add(Inventory(supply, assessmentDate));
        var values = ChemicalSupplyFields.Values(d);
        AddSection("Identificación del reactivo", LimsIconKind.ReferenceMaterials, values, ["Laboratorio", "Nombre del método", "Nombre del reactivo", "Número CAS", "Fabricante", "Código de producto", "Número de lote", "Grado de pureza", "Concentración"]);
        AddSection("Fechas y vigencia", LimsIconKind.Calendar, values, ["Fecha de recepción", "Fecha de apertura", "Vencimiento del fabricante", "Vencimiento después de apertura"]);
        AddSection("Almacenamiento y control", LimsIconKind.Inventory, values, ["Cantidad recibida", "Cantidad disponible", "Unidad", "Estado registrado", "Condiciones de almacenamiento", "Ubicación de almacenamiento", "Responsable", "Observaciones"]);
        var trace = ChemicalSupplyPresentation.Text($"Creado: {Local(supply.CreatedAt)}\nÚltima modificación: {Local(supply.UpdatedAt)}", 11, true);
        _content.Children.Add(trace);
        if (supply.IsDeleted) _content.Children.Add(ChemicalSupplyPresentation.Text("Registro eliminado de la lista activa. Se conserva su trazabilidad.", 12, true));
        if (supply.ReplacedById is not null) _content.Children.Add(ChemicalSupplyPresentation.Text("Este lote fue reemplazado. El vínculo al nuevo registro se conserva en el historial.", 12, true));
        _scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Content = _scroll; root.Changed += OnRootChanged; Closed += (_, _) => root.Changed -= OnRootChanged; Resize();
    }

    private static string Local(DateTimeOffset at) => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(at, "America/Guatemala").ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();
    private void Resize()
    {
        _content.Width = Math.Clamp(XamlRoot.Size.Width - 100, 260, 900); _scroll.MaxHeight = Math.Max(160, XamlRoot.Size.Height - 230);
        var narrow = _content.Width < 580;
        foreach (var grid in _fieldGroups)
        {
            grid.RowDefinitions.Clear(); var columns = narrow ? 1 : 2;
            grid.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 1, GridUnitType.Star);
            for (var i = 0; i < (grid.Children.Count + columns - 1) / columns; i++) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (var i = 0; i < grid.Children.Count; i++) { Grid.SetRow((FrameworkElement)grid.Children[i], i / columns); Grid.SetColumn((FrameworkElement)grid.Children[i], i % columns); }
        }
    }
    private void AddSection(string title, LimsIconKind icon, Dictionary<string, string> values, IReadOnlyList<string> keys)
    {
        var content = new StackPanel { Spacing = 16 }; content.Children.Add(SectionTitle(title, icon));
        var fields = new Grid { ColumnSpacing = 22, RowSpacing = 14 };
        fields.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); fields.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var key in keys)
        {
            var pair = new StackPanel { Spacing = 4 }; pair.Children.Add(ChemicalSupplyPresentation.Text(key, 11, true));
            var value = ChemicalSupplyPresentation.Text(values[key]); value.IsTextSelectionEnabled = true; pair.Children.Add(value); fields.Children.Add(pair);
        }
        content.Children.Add(fields); _fieldGroups.Add(fields); _content.Children.Add(ChemicalSupplyPresentation.Surface(content));
    }

    public static Border BuildOverview(ChemicalSupply supply, DateOnly date)
    {
        var body = new StackPanel { Spacing = 18 };
        body.Children.Add(SectionTitle("Ficha rápida", LimsIconKind.ViewDetail)); body.Children.Add(Hero(supply, true)); body.Children.Add(Inventory(supply, date));
        foreach (var (label, value) in new[] { ("CAS", supply.Data.CasNumber), ("Fabricante", supply.Data.Manufacturer), ("Ubicación", supply.Data.StorageLocation), ("Condiciones", supply.Data.StorageConditions), ("Responsable", supply.Data.Responsible) })
        {
            var pair = new StackPanel { Spacing = 4 }; pair.Children.Add(ChemicalSupplyPresentation.Text(label, 11, true)); pair.Children.Add(ChemicalSupplyPresentation.Text(value ?? "Sin registrar")); body.Children.Add(pair);
        }
        return ChemicalSupplyPresentation.Surface(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }
    private static StackPanel Hero(ChemicalSupply supply, bool compact = false)
    {
        var body = new StackPanel { Spacing = 7 };
        var row = new ChemicalSupplyTableRow(supply, ChemicalSupplyPresentation.Today);
        body.Children.Add(new StatusBadge { Text = row.EffectiveStatus, Tone = row.StatusTone, HorizontalAlignment = HorizontalAlignment.Left });
        var name = ChemicalSupplyPresentation.Text(supply.Data.ReagentName, compact ? 20 : 25); name.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; body.Children.Add(name);
        body.Children.Add(ChemicalSupplyPresentation.Text(supply.Data.MethodName, 12, true));
        body.Children.Add(ChemicalSupplyPresentation.Text(supply.Data.Laboratory ?? "Laboratorio sin asignar", 12, true));
        body.Children.Add(ChemicalSupplyPresentation.Text("Lote " + supply.Data.LotNumber + " · " + (supply.Data.PurityGrade ?? "Grado sin registrar"), 12, true));
        return body;
    }
    private static Border Inventory(ChemicalSupply supply, DateOnly date)
    {
        var row = new ChemicalSupplyTableRow(supply, date); var body = new StackPanel { Spacing = 10 };
        body.Children.Add(ChemicalSupplyPresentation.Text("CANTIDAD DISPONIBLE", 10, true));
        var quantity = ChemicalSupplyPresentation.Text(row.Quantity, 25); quantity.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; body.Children.Add(quantity);
        body.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = row.Percentage, Height = 6, MinHeight = 6, Foreground = ChemicalSupplyPresentation.Brush("LimsAccentBrush") });
        body.Children.Add(ChemicalSupplyPresentation.Text(row.Received + " recibidos · " + row.PercentLabel, 11, true));
        body.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 3, 0, 3), Background = ChemicalSupplyPresentation.Brush("LimsBorderBrush") });
        var expiry = ChemicalSupplyPresentation.Text(row.ExpiryDistance, 14); expiry.Foreground = row.ExpiryBrush; body.Children.Add(expiry);
        body.Children.Add(ChemicalSupplyPresentation.Text(row.Expiry + " · " + row.ExpiryOrigin, 11, true));
        return new Border { Child = body, Padding = new Thickness(14), Background = ChemicalSupplyPresentation.Brush("LimsSurfaceSecondaryBrush"), CornerRadius = new CornerRadius(8) };
    }
    internal static StackPanel SectionTitle(string text, LimsIconKind icon)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        heading.Children.Add(ChemicalSupplyPresentation.Icon(icon, "LimsAccentBrush", 18));
        var title = ChemicalSupplyPresentation.Text(text, 14); title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; heading.Children.Add(title); return heading;
    }
}
