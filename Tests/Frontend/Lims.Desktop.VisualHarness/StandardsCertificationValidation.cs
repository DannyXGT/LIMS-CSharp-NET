using System.Text.Json;
using Lims.Desktop.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private static readonly string[] CertificationFields = ["ManufacturerBox", "CertifyingBodyBox", "AccreditationNumberBox"];
    private async Task ReopenCertificationEditorAsync()
    {
        var page = _page ?? throw new InvalidOperationException("Standards fixture is not ready.");
        var shell = _shell ?? throw new InvalidOperationException("Shell fixture is not ready.");
        var request = _editor!.CreateRequest();
        var created = await _api.CreateAsync(request, CancellationToken.None);
        if (!created.IsSuccess) throw new InvalidOperationException("Certification fixture did not save.");
        var reopened = await _api.GetAsync(created.Value!.Id, CancellationToken.None);
        var previous = _editor;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.Closed += (_, _) => closed.TrySetResult();
        previous.Hide();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _editor = new ReferenceMaterialEditorDialog(reopened.Value!, page.ViewModel.Methods, page.ViewModel.Units, page.ViewModel.Locations)
            { XamlRoot = shell.XamlRoot, RequestedTheme = shell.RequestedTheme };
        var editing = _editor;
        editing.Closed += (_, _) => { if (ReferenceEquals(_editor, editing)) _editor = null; };
        _ = _editor.ShowAsync();
    }

    private void ReportCertificationEditor(string name)
    {
        var editor = _editor!;
        object Bounds(FrameworkElement field)
        {
            var point = field.TransformToVisual(editor.XamlRoot.Content).TransformPoint(new(0, 0));
            return new { x = point.X, y = point.Y, width = field.ActualWidth, height = field.ActualHeight };
        }
        File.WriteAllText(Path.Combine(_directory, name + ".json"), JsonSerializer.Serialize(new
        {
            fixtureOnly = true, editor.XamlRoot.RasterizationScale,
            create = editor.CreateRequest(), update = editor.UpdateRequest(Guid.NewGuid()),
            fields = CertificationFields.Select(id => new
            {
                id, text = ((TextBox)editor.FindName(id)).Text, bounds = Bounds((FrameworkElement)editor.FindName(id))
            }).ToArray(),
            viewport = Bounds((FrameworkElement)editor.FindName("EditorScrollViewer")),
            save = Bounds((FrameworkElement)editor.FindName("SaveButton")),
        }, ReportOptions));
    }
}
