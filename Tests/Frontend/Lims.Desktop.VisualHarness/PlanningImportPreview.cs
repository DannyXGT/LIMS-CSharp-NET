using System.Net;
using System.Reflection;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private Action? _closeImportPreview;
    private static readonly string[] ImportSourceFields=["_summary","_report","_supplement"];
    private static readonly JsonSerializerOptions ImportEvidenceJson=new(JsonSerializerDefaults.Web);
    private PlanningImportReviewWindow? _importReviewPreview;
    private async Task ShowPlanningImportAsync(JsonElement data)
    {
        _importReviewPreview?.Close();_closeImportPreview?.Invoke();
        var scenario=data.TryGetProperty("scenario",out var value)?value.GetString():"empty";
        var transport=new ImportPreviewHttp();var api=new PlanningApiClient(transport);
        var _importPreview=new PlanningImportsView(api,_=>Task.CompletedTask,()=>[PlanningPermissions.Import,PlanningPermissions.Equivalences]);
        await PreviewShellNavigationAsync(data);
        var workspace=(Grid)_shell!.FindName("Workspace");
        foreach(var child in workspace.Children.OfType<FrameworkElement>().Where(c=>Grid.GetRow(c)==1))child.Visibility=Visibility.Collapsed;
        var host=new ContentControl{Content=_importPreview,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        Grid.SetRow(host,1);workspace.Children.Add(host);
        _closeImportPreview=()=>{workspace.Children.Remove(host);_importPreview.Dispose();transport.Dispose();};
        _window!.AppWindow.Resize(new SizeInt32(data.TryGetProperty("width",out var w)?w.GetInt32():1366,data.TryGetProperty("height",out var h)?h.GetInt32():768));
        await _importPreview.Load();await Task.Delay(200);
        if(transport.Requests!=0)throw new InvalidOperationException("Opening imports must not wait for the API, history or queues.");
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        if(scenario is "selected" or "timeout")
        {
            foreach(var (field,name) in new[]{("_summary","a0_-_pro-invoice_summary_02Dec2026105824541.xlsx"),("_report","a0_-_delay_report_list_based_on_due_date_02Dec2026105910231.xlsx"),("_supplement","Planificacion-complementaria-fixture.xlsx")})
            {
                var path=Path.Combine(_directory,name);File.WriteAllBytes(path,[]);
                typeof(PlanningImportsView).GetField(field,fields)!.SetValue(_importPreview,path);
                var nameField=field=="_summary"?"_summaryName":field=="_report"?"_reportName":"_side2Name";
                ((TextBlock)typeof(PlanningImportsView).GetField(nameField,fields)!.GetValue(_importPreview)!).Text=name;
            }
            typeof(PlanningImportsView).GetMethod("SetStep",fields)!.Invoke(_importPreview,[0]);
            if(scenario=="timeout")await (Task)typeof(PlanningImportsView).GetMethod("Preview",fields)!.Invoke(_importPreview,null)!;
        }
        if(scenario=="review")
        {
            var preview=new PlanningImportPreview(Guid.NewGuid(),"Preview",1,new("First",new(2026,11,26)),[],[],[],[],DateTimeOffset.UtcNow,1237,5048,0,0);
            PlanningImportInspectionRow Row(string category,string job,string? test=null)=>new(category,job,null,test,null,null,"Express",null,null,null,null,null,null,"Datos ficticios para revisión visual",RelatedJobs:15);
            var items=Enumerable.Range(1,12).Select(i=>Row("Emergency",$"GUAT26026{i:D3}",i%2==0?"BALL BURST":"DIMENSIONAL"))
                .Concat(Enumerable.Range(30,16).Select(i=>Row("SummaryWithoutReport",$"GUAT26026{i:D3}")))
                .Concat([Row("MissingEquivalence","GUAT-DEMO-004, GUAT-DEMO-005","Label Review (CAN)"),Row("MissingEquivalence","GUAT-DEMO-006","Label Review (EU)")]).ToArray();
            var inspection=new PlanningImportInspection(preview,items,5048,2651,114,24989,2,0,0,1237,5048,"Sesión ficticia",null,[]);
            if(data.TryGetProperty("inspectionPath",out var inspectionPath)&&inspectionPath.GetString() is{} path)
            {
                using var evidence=JsonDocument.Parse(await File.ReadAllTextAsync(path));
                inspection=JsonSerializer.Deserialize<PlanningImportInspection>(evidence.RootElement.GetProperty("Inspection").GetRawText(),ImportEvidenceJson)??throw new InvalidDataException("Falta la inspección de importación.");
                preview=inspection.Preview;
            }
            _importReviewPreview=new(api,inspection,true,()=>Task.FromResult<PlanningImportInspection?>(inspection),_=>Task.FromResult(new PlanningCall<PlanningImportResult>(false,null,"Confirmación deshabilitada en esta vista ficticia.",0)),_=>Task.CompletedTask);
            _importReviewPreview.Activate();
            _importReviewPreview.AppWindow.Resize(new SizeInt32(Math.Min(1500,data.GetProperty("width").GetInt32()-40),Math.Min(900,data.GetProperty("height").GetInt32()-80)));
            await Task.Delay(300);
            await CaptureImportReview("review-content.png");
            // Saving must disable writes without washing out the data being reviewed.
            typeof(PlanningImportReviewWindow).GetField("_busy",fields)!.SetValue(_importReviewPreview,true);
            ((TextBlock)typeof(PlanningImportReviewWindow).GetField("_message",fields)!.GetValue(_importReviewPreview)!).Text="Guardando la importación. Esperando la confirmación del servidor…";
            ((ProgressBar)typeof(PlanningImportReviewWindow).GetField("_progress",fields)!.GetValue(_importReviewPreview)!).Visibility=Visibility.Visible;
            typeof(PlanningImportReviewWindow).GetMethod("Actions",fields)!.Invoke(_importReviewPreview,null);
            await Task.Delay(100);await CaptureImportReview("review-saving.png");
            var savingOverview=(ContentControl)typeof(PlanningImportReviewWindow).GetField("_overview",fields)!.GetValue(_importReviewPreview)!;
            if(!savingOverview.IsEnabled||VisualDescendants<Button>(savingOverview).Any(b=>b.IsEnabled))throw new InvalidOperationException("Saving must preserve readable review data while disabling its actions.");
            typeof(PlanningImportReviewWindow).GetField("_busy",fields)!.SetValue(_importReviewPreview,false);
            ((TextBlock)typeof(PlanningImportReviewWindow).GetField("_message",fields)!.GetValue(_importReviewPreview)!).Text="";
            ((ProgressBar)typeof(PlanningImportReviewWindow).GetField("_progress",fields)!.GetValue(_importReviewPreview)!).Visibility=Visibility.Collapsed;
            typeof(PlanningImportReviewWindow).GetMethod("Actions",fields)!.Invoke(_importReviewPreview,null);
            var overview=(ContentControl)typeof(PlanningImportReviewWindow).GetField("_overview",fields)!.GetValue(_importReviewPreview)!;
            var scroll=(ScrollViewer)overview.Content;scroll.ChangeView(null,scroll.ScrollableHeight,null,true);await Task.Delay(200);
            await CaptureImportReview("review-equivalences.png");
            var summaryWindow=new PlanningImportSummaryWindow(inspection with{Preview=preview with{Status="Applied"},AppliedAt=DateTimeOffset.UtcNow},_=>Task.CompletedTask,_=>Task.CompletedTask);
            summaryWindow.Activate();await Task.Delay(200);
            await CaptureImportWindow(summaryWindow,"import-summary.png");
            var summaryLayout=(Grid)summaryWindow.Content;
            var summaryFits=VisualDescendants<Button>(summaryLayout).All(b=>{var point=b.TransformToVisual(summaryLayout).TransformPoint(new());return point.X>=0&&point.X+b.ActualWidth<=summaryLayout.ActualWidth+1;});
            summaryWindow.Close();_importReviewPreview.Activate();
            if(!summaryFits)throw new InvalidOperationException("Import summary actions must fit the native window.");
        }
        await Task.Delay(300);
        var buttons=VisualDescendants<Button>(_importPreview).Where(b=>AutomationProperties.GetName(b).StartsWith("Importar Side",StringComparison.Ordinal)).ToArray();
        var status=((TextBlock)typeof(PlanningImportsView).GetField("_status",fields)!.GetValue(_importPreview)!).Text;
        var selected=ImportSourceFields.Select(f=>typeof(PlanningImportsView).GetField(f,fields)!.GetValue(_importPreview)).ToArray();
        var flow=(Grid)typeof(PlanningImportsView).GetField("_flowBody",fields)!.GetValue(_importPreview)!;
        var viewport=(ScrollViewer)typeof(PlanningImportsView).GetField("_flowScroll",fields)!.GetValue(_importPreview)!;
        var flowLeft=flow.TransformToVisual(viewport).TransformPoint(new()).X;
        var controls=VisualDescendants<Button>(flow).Where(b=>AutomationProperties.GetName(b).StartsWith("Seleccionar archivo",StringComparison.Ordinal)||AutomationProperties.GetName(b).StartsWith("Importar Side",StringComparison.Ordinal)).ToArray();
        var geometry=controls.Select(b=>new{Name=AutomationProperties.GetName(b),Left=b.TransformToVisual(viewport).TransformPoint(new()).X,Width=b.ActualWidth}).ToArray();
        var reviewFits=true;
        if(scenario=="review")
        {
            var reviewLayout=(Grid)_importReviewPreview!.Content;
            var confirm=(Button)typeof(PlanningImportReviewWindow).GetField("_save",fields)!.GetValue(_importReviewPreview)!;
            var point=confirm.TransformToVisual(reviewLayout).TransformPoint(new());
            reviewFits=point.X>=0&&point.X+confirm.ActualWidth<=reviewLayout.ActualWidth&&point.Y>=0&&point.Y+confirm.ActualHeight<=reviewLayout.ActualHeight;
        }
        var fits=controls.Length==5&&flowLeft>=-1&&flowLeft<=2&&flow.ActualWidth<=viewport.ViewportWidth+1&&geometry.All(b=>b.Left>=-1&&b.Left+b.Width<=viewport.ViewportWidth+1);
        var passed=buttons.Length==2&&buttons.All(b=>b.IsEnabled==(scenario is "selected" or "timeout"))&&
            fits&&reviewFits&&(scenario!="timeout"||(selected.All(s=>s is string)&&status.Contains("No se confirmó",StringComparison.Ordinal)));
        File.WriteAllText(Path.Combine(_directory,"planning-import-"+scenario+".json"),JsonSerializer.Serialize(new
        {
            Boundary=data.TryGetProperty("inspectionPath",out _)?"Real native UI; persisted inspection from real XLSX in disposable local database; no live server calls":"Real native UI with synthetic files and HTTP failure; no server or database",Passed=passed,Scenario=scenario,
            transport.Requests,Status=status,SelectedFiles=selected,
            HorizontalFit=fits,ReviewFits=reviewFits,FlowLeft=flowLeft,FlowWidth=flow.ActualWidth,ViewportWidth=viewport.ViewportWidth,RasterizationScale=_importPreview.XamlRoot.RasterizationScale,Geometry=geometry,
            Buttons=buttons.Select(b=>new{Name=AutomationProperties.GetName(b),b.IsEnabled,b.ActualWidth,b.ActualHeight})
        },ReportOptions));
        if(!passed)throw new InvalidOperationException("Import UI acceptance failed: "+scenario);
    }
    private Task CaptureImportReview(string name)=>CaptureImportWindow(_importReviewPreview!,name);
    private async Task CaptureImportWindow(Window window,string name)
    {
        var bitmap=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();await bitmap.RenderAsync((FrameworkElement)window.Content);
        var pixels=await bitmap.GetPixelsAsync();var bytes=new byte[pixels.Length];
        using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(pixels))reader.ReadBytes(bytes);
        var folder=await Windows.Storage.StorageFolder.GetFolderFromPathAsync(_directory);
        var file=await folder.CreateFileAsync(name,Windows.Storage.CreationCollisionOption.ReplaceExisting);
        using var stream=await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        var encoder=await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,96,96,bytes);await encoder.FlushAsync();
    }
    private sealed class ImportPreviewHttp:HttpMessageHandler,IHttpClientFactory
    {
        public int Requests{get;private set;}
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("https://fixture.invalid/")};
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {Requests++;throw new TaskCanceledException("Synthetic timeout for review validation");}
    }
}
