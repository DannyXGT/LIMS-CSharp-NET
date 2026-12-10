using System.Text.Json;
using Lims.Desktop.Views;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private void HandleFormCommand(string action, JsonElement data)
    {
        var dialog = _stockPage!.Editor!;
        var commercial = (CommercialPreparationEditor)dialog.FindName("CommercialEntry");
        var isCommercial = commercial.Visibility == Visibility.Visible;
        object Bounds(FrameworkElement element)
        {
            var p = element.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point());
            return new { x = p.X, y = p.Y, width = element.ActualWidth, height = element.ActualHeight, visible = element.Visibility == Visibility.Visible };
        }
        FrameworkElement Field(string name) => (FrameworkElement)(isCommercial ? commercial.FindName(name) : dialog.FindName(name));
        switch (action)
        {
            case "formClosePopup":
                LimsPopupField.CloseForRoot(dialog.XamlRoot);
                break;
            case "formResultScroll":
                ((ScrollViewer)((Border)dialog.FindName("ResultPanel")).Child).ChangeView(null, data.GetProperty("offset").GetDouble(), null, true);
                break;
            case "formVolumeBottle":
                _stockApi.UseVolumeBottle();
                _stockPage.ViewModel.SelectedSource = null;
                _ = _stockPage.ViewModel.SearchSourcesAsync("95-53-4", 1, CancellationToken.None);
                break;
            case "formWeightUnit":
                _stockPage.ViewModel.ActualWeightUnit = data.GetProperty("text").GetString()!;
                break;
            case "formPagedSources":
                _stockApi.Scene = "PagedSourceSearch";
                _stockPage!.ViewModel.SelectedSource = null;
                _ = _stockPage.ViewModel.SearchSourcesAsync(null, 1, CancellationToken.None);
                break;
            case "formVolumeSources":
                _stockApi.Scene = "VolumeSourceSearch";
                _stockPage!.ViewModel.SelectedSource = null;
                _ = _stockPage.ViewModel.SearchSourcesAsync("95-53-4", 1, CancellationToken.None);
                break;
            case "formSourceSearch":
                var searchBox = VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot)
                    .SelectMany(p => VisualDescendants<TextBox>(p.Child))
                    .Single(t => AutomationProperties.GetName(t) == "Buscar nombre, CAS, catálogo o lote…");
                searchBox.Text = data.GetProperty("text").GetString()!;
                break;
            case "formSourceReport":
                var sourcePopup = VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot)
                    .Single(p => VisualDescendants<TextBox>(p.Child).Any(t => AutomationProperties.GetName(t) == "Buscar nombre, CAS, catálogo o lote…"));
                var sourceOptions = VisualDescendants<ListView>(sourcePopup.Child).Single();
                File.WriteAllText(Path.Combine(_directory, data.GetProperty("name").GetString()! + ".json"), JsonSerializer.Serialize(new
                {
                    fixtureOnly = true, dialog.XamlRoot.RasterizationScale,
                    listVisible = sourceOptions.Visibility == Visibility.Visible,
                    emptyVisible = VisualDescendants<TextBlock>(sourcePopup.Child).Any(t => t.Text == "Sin resultados" && t.Visibility == Visibility.Visible),
                    options = sourceOptions.Items.Cast<Lims.Contracts.ReferencePreparations.StockSource>().Select(s => new { s.Id, s.Name, s.CasNumber, s.Lot }).ToArray(),
                    loaded = _stockPage!.ViewModel.Sources.Count, _stockPage.ViewModel.SourceCount, _stockPage.ViewModel.HasMoreSources,
                    selected = _stockPage.ViewModel.SelectedSource,
                }, ReportOptions));
                break;
            case "formSaveFailure":
                _stockApi.Scene = "DiagnosticSaveError";
                break;
            case "formScroll":
                ((ScrollViewer)(isCommercial ? commercial.FindName("FieldsScroll") : dialog.FindName("StepScroll"))).ChangeView(null, data.GetProperty("offset").GetDouble(), null, true);
                break;
            case "formField":
                var field = Field(data.GetProperty("field").GetString()!);
                field.StartBringIntoView(); ((Control)field).Focus(FocusState.Keyboard);
                break;
            case "formPopup": ((LimsPopupField)Field(data.GetProperty("field").GetString()!)).OpenPopup(); break;
            case "formReport":
                var scroll = (ScrollViewer)(isCommercial ? commercial.FindName("FieldsScroll") : dialog.FindName("StepScroll"));
                File.WriteAllText(Path.Combine(_directory, data.GetProperty("name").GetString()! + ".json"), JsonSerializer.Serialize(new {
                    fixtureOnly = true, isCommercial, dialog.XamlRoot.Size, dialog.XamlRoot.RasterizationScale,
                    footer = Bounds((FrameworkElement)dialog.FindName("ActionBar")),
                    error = Bounds((FrameworkElement)dialog.FindName("MessageText")),
                    result = Bounds((FrameworkElement)(isCommercial ? commercial.FindName("ResultSurface") : dialog.FindName("ResultPanel"))),
                    viewport = Bounds(scroll), scroll.VerticalOffset, scroll.ScrollableHeight,
                    saveEnabled = ((Button)dialog.FindName("SaveButton")).IsEnabled,
                    _stockPage.ViewModel.CanSave, _stockPage.ViewModel.Compound, _stockPage.ViewModel.Calculation,
                    _stockPage.ViewModel.Message, _stockPage.ViewModel.SourceSearchSummary,
                    sourceStatus = Bounds((FrameworkElement)dialog.FindName("SourceSearchStatus")),
                    sourceVolume = Bounds((FrameworkElement)dialog.FindName("SourceVolumePanel")),
                    _stockPage.ViewModel.RequiresSourceVolume, _stockPage.ViewModel.SourceVolumeTaken,
                    success = Bounds((FrameworkElement)dialog.FindName("SuccessSurface")),
                    successWeight = ((TextBlock)dialog.FindName("SuccessWeighedMass")).Text,
                    commercialError = ((TextBlock)commercial.FindName("ErrorText")).Text,
                    weight = ((TextBlock)dialog.FindName("CalculatedWeightText")).Text,
                    balance = ((TextBlock)commercial.FindName("BalanceText")).Text,
                    concentration = ((TextBlock)commercial.FindName("ResultConcentrations")).Text
                }, ReportOptions));
                break;
        }
    }
}
