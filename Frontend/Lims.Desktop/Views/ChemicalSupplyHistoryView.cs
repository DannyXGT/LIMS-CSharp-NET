using System.Globalization;
using Lims.Contracts.ChemicalSupplies;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Views;

public sealed partial class ChemicalSuppliesPage
{
    private ContentDialog CreateHistoryDialog(ChemicalSupply supply, IReadOnlyList<ChemicalSupplyHistory> events)
    {
        var content = new StackPanel { Spacing = 14, Width = Math.Clamp(XamlRoot.Size.Width - 110, 260, 820) };
        var heading = ChemicalSupplyPresentation.Text(supply.Data.ReagentName, 20); heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; content.Children.Add(heading);
        content.Children.Add(ChemicalSupplyPresentation.Text($"Lote {supply.Data.LotNumber} · {events.Count} movimientos registrados", 12, true));
        if (events.Count == 0) content.Children.Add(ChemicalSupplyPresentation.Surface(ChemicalSupplyPresentation.Text("Este registro todavía no tiene movimientos disponibles para consultar.", 13, true)));
        for (var index = 0; index < events.Count; index++)
        {
            var entry = events[index];
            var title = new StackPanel { Spacing = 3 };
            var action = ChemicalSupplyPresentation.Text(entry.Action, 14); action.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold; title.Children.Add(action);
            var local = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(entry.At, "America/Guatemala");
            title.Children.Add(ChemicalSupplyPresentation.Text(entry.ActorName + " · " + local.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), 11, true));
            var body = new StackPanel { Spacing = 12, Margin = new Thickness(0, 6, 0, 6) };
            if (!string.IsNullOrWhiteSpace(entry.Reason))
            {
                var reason = new StackPanel { Spacing = 4 }; reason.Children.Add(ChemicalSupplyPresentation.Text("MOTIVO", 10, true)); reason.Children.Add(ChemicalSupplyPresentation.Text(entry.Reason)); body.Children.Add(reason);
            }
            var before = entry.Before is null ? null : ChemicalSupplyFields.Values(entry.Before);
            var changes = ChemicalSupplyFields.Values(entry.After).Where(field => before is null || before.GetValueOrDefault(field.Key) != field.Value).ToArray();
            if (changes.Length > 0)
            {
                body.Children.Add(ChemicalSupplyPresentation.Text(before is null ? "DATOS DEL INGRESO" : "CAMPOS MODIFICADOS", 10, true));
                foreach (var field in changes)
                {
                    var pair = new StackPanel { Spacing = 4 }; pair.Children.Add(ChemicalSupplyPresentation.Text(field.Key, 11, true));
                    if (before is not null) pair.Children.Add(ChemicalSupplyPresentation.Text("Anterior: " + before.GetValueOrDefault(field.Key), 12, true));
                    var value = ChemicalSupplyPresentation.Text(field.Value); value.IsTextSelectionEnabled = true; pair.Children.Add(value);
                    body.Children.Add(new Border { Child = pair, BorderBrush = ChemicalSupplyPresentation.Brush("LimsBorderBrush"), BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0) });
                }
            }
            else body.Children.Add(ChemicalSupplyPresentation.Text("El contenido del registro se conserva; la operación queda registrada con su usuario y motivo.", 12, true));
            var expander = new Expander { Header = title, Content = body, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsExpanded = index == 0 };
            content.Children.Add(expander);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Historial del suministro", CloseButtonText = "Cerrar", Style = (Style)Application.Current.Resources["LimsEditorDialogStyle"],
            Content = new ScrollViewer { Content = content, MaxHeight = Math.Max(160, XamlRoot.Size.Height - 240), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        dialog.Resources["ContentDialogMaxWidth"] = 940d; return dialog;
    }
}
