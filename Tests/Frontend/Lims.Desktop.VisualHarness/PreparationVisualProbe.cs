using System.Text.Json;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private async Task RenderPreparationProbeAsync(JsonElement data)
    {
        var page = GroupPage(data); var editor = page.Editor!;
        var row = page.ViewModel.Components[0];
        row.AddInternalStandard(); var extra = row.AdditionalInternalStandards[0];
        extra.Source = extra.Sources[0]; extra.Volume = "0.15";
        page.ViewModel.SelectedComponent = row;
        var scroll = (ScrollViewer)editor.FindName("EditorScroll");
        scroll.ChangeView(null, 350, null, true); await Task.Delay(200);
        await RenderPreparationElementAsync((FrameworkElement)editor.FindName("EditorRoot"), "multiple-internal-standards.png");
        var selector = Descendants(editor).OfType<LimsSearchSelect>().First(s => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(s) == "Intermedia del estándar interno");
        selector.StartBringIntoView(); await Task.Delay(200); selector.OpenPopup(); await Task.Delay(200);
        var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(editor.XamlRoot).Last(p => p.IsOpen);
        await RenderPreparationElementAsync((FrameworkElement)popup.Child, "standard-selector.png");
        selector.CloseImmediately();
        File.WriteAllText(Path.Combine(_directory, "preparation-visual-result.json"), JsonSerializer.Serialize(new {
            fixtureOnly = true, page.ViewModel.CanSave, standards = row.Preview!.AllInternalStandards.Count,
            taken = row.VolumePreview!.Taken, row.FinalVolume, source = row.Source!.SelectionDisplay
        }, ReportOptions));
    }
    private async Task RenderPreparationElementAsync(FrameworkElement element, string filename)
    {
        var bitmap = new RenderTargetBitmap(); await bitmap.RenderAsync(element);
        var pixels = await bitmap.GetPixelsAsync(); var bytes = new byte[pixels.Length];
        using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(pixels)) reader.ReadBytes(bytes);
        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(_directory);
        var file = await folder.CreateFileAsync(filename, Windows.Storage.CreationCollisionOption.ReplaceExisting);
        using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync();
    }
}
