using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private async Task ValidatePlanningImportConfirmation()
    {
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var reports=new List<object>();
        foreach(var mode in new[]{"success","conflict","timeout"})
        {
            _importReviewPreview?.Close();_closeImportPreview?.Invoke();
            var transport=new ImportConfirmationHttp(mode);var api=new PlanningApiClient(transport);
            var view=new PlanningImportsView(api,_=>Task.CompletedTask,()=>[PlanningPermissions.Import]);
            var workspace=(Grid)_shell!.FindName("Workspace");
            foreach(var child in workspace.Children.OfType<FrameworkElement>().Where(c=>Grid.GetRow(c)==1))child.Visibility=Visibility.Collapsed;
            var host=new ContentControl{Content=view,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};Grid.SetRow(host,1);workspace.Children.Add(host);
            _closeImportPreview=()=>{transport.ReleaseRefresh.TrySetResult();workspace.Children.Remove(host);view.Dispose();transport.Dispose();};
            await view.Load();await Task.Delay(100);
            foreach(var field in ImportSourceFields.Take(2))
            {var path=Path.Combine(_directory,field+"-confirmation.xlsx");File.WriteAllBytes(path,[]);typeof(PlanningImportsView).GetField(field,fields)!.SetValue(view,path);}
            typeof(PlanningImportsView).GetMethod("SetStep",fields)!.Invoke(view,[0]);
            var import=(Button)typeof(PlanningImportsView).GetField("_validate",fields)!.GetValue(view)!;
            ((IInvokeProvider)new ButtonAutomationPeer(import).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(250);
            var windows=(List<Window>)typeof(PlanningImportsView).GetField("_importWindows",fields)!.GetValue(view)!;
            var review=windows.OfType<PlanningImportReviewWindow>().Single();_importReviewPreview=review;
            var closed=false;review.Closed+=(_,_)=>closed=true;
            var save=(Button)typeof(PlanningImportReviewWindow).GetField("_save",fields)!.GetValue(review)!;
            ((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(400);
            var message=((TextBlock)typeof(PlanningImportReviewWindow).GetField("_message",fields)!.GetValue(review)!).Text;
            var status=((TextBlock)typeof(PlanningImportsView).GetField("_status",fields)!.GetValue(view)!).Text;
            var passed=transport.Confirmations==1&&(mode=="success"?closed&&status.Contains("Importación guardada",StringComparison.Ordinal)&&!transport.ReleaseRefresh.Task.IsCompleted:
                !closed&&save.IsEnabled&&message.Contains(mode=="conflict"?"Conflicto de revisión":"historial",StringComparison.OrdinalIgnoreCase));
            reports.Add(new{Mode=mode,Passed=passed,Closed=closed,transport.Confirmations,transport.Paths,ReviewMessage=message,MainMessage=status,RefreshStillBlocked=!transport.ReleaseRefresh.Task.IsCompleted});
            transport.ReleaseRefresh.TrySetResult();await Task.Delay(50);review.Close();
            if(!passed)throw new InvalidOperationException("Failed the actual import/confirm button sequence: "+mode);
        }
        File.WriteAllText(Path.Combine(_directory,"import-confirmation-flow.json"),JsonSerializer.Serialize(new
        {Passed=true,Boundary="Actual native import and confirm buttons with in-memory HTTP; stalled refresh and confirmation errors; no database",Cases=reports},ReportOptions));
    }
    private sealed class ImportConfirmationHttp(string mode):HttpMessageHandler,IHttpClientFactory
    {
        private readonly Guid _id=Guid.NewGuid();
        public int Confirmations{get;private set;}
        public List<string> Paths{get;}=[];
        public TaskCompletionSource ReleaseRefresh{get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("https://fixture.invalid/")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;Paths.Add(path);
            var preview=new PlanningImportPreview(_id,"Preview",1,new("First",new(2026,11,26)),
                [new("Summary","Summary-fixture.xlsx","fixture",1,null,null,"Fuente ficticia"),new("Report List","Report-fixture.xlsx","fixture",1,null,null,"Fuente ficticia")],[],[],[],DateTimeOffset.UtcNow,1,1,0,0);
            if(path.EndsWith("/preview",StringComparison.Ordinal))return Ok(preview);
            if(path.EndsWith("/inspection",StringComparison.Ordinal))return Ok(new PlanningImportInspection(preview,[],1,0,0,2,0,0,0,1,1,"Fixture",null,[]));
            if(path.EndsWith("/confirm",StringComparison.Ordinal))
            {Confirmations++;if(mode=="timeout")throw new TaskCanceledException("Synthetic confirmation timeout");return mode=="conflict"?new(HttpStatusCode.Conflict){Content=JsonContent.Create(new{detail="Conflicto de revisión: vuelve a validar el lote."})}:Ok(new PlanningImportResult(_id,"Applied",1,1,0,0,false));}
            if(path=="/api/planning/imports"){await ReleaseRefresh.Task.WaitAsync(ct);return Ok(Array.Empty<PlanningBatch>());}
            throw new InvalidOperationException("Unexpected blocking post-import request: "+path);
        }
        private static HttpResponseMessage Ok<T>(T value)=>new(HttpStatusCode.OK){Content=JsonContent.Create(value)};
    }
}
