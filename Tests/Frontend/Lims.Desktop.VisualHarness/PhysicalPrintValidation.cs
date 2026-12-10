using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Lims.Contracts.Physical;
using Lims.Desktop.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Printing;
using Windows.Graphics.Printing;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private async Task ShowPhysicalPrintAsync(string scenario)
    {
        var http=new PhysicalPrintFixtureHttp(scenario is "print-rules" or "print-recover-selected" or "print-recover-cancel");
        var print=new PhysicalPrintWindow(new PlanningApiClient(http));_physicalChild=print;PlanningUi.Track(print);print.Activate();
        for(var i=0;i<80&&((ListView)Field("_queue")).Items.Count==0;i++)await Task.Delay(40);
        var queue=(ListView)Field("_queue");var message=(TextBlock)Field("_message");
        if(queue.Items.Count!=17)throw new InvalidOperationException("The print fixture did not load its queue.");
        var pagesRequested=0;var document=(PrintDocument)Field("_document");document.Paginate+=(_,_)=>Interlocked.Increment(ref pagesRequested);
        Task? recovery=null;
        if(scenario is "print-recover-selected" or "print-recover-cancel")
        {
            await Invoke("Preview");
            if(((IReadOnlyList<PhysicalPrintRequest>)Field("_printing")).Count!=3)throw new InvalidOperationException("The fixture did not reproduce the three pending labels.");
            queue.SelectedIndex=4;
            var preview=(IReadOnlyList<PhysicalPrintRequest>)Field("_printing");
            if(preview.Count!=1||preview[0].Test!="CROCKING"||!((TextBlock)Field("_previewHeading")).Text.Contains("CROCKING",StringComparison.Ordinal))throw new InvalidOperationException("Selecting CROCKING left another test in the preview.");
            if(((Button)Field("_selectionButton")).Content as string!="Recuperar e imprimir")throw new InvalidOperationException("Reserved CROCKING has no direct recovery action.");
            recovery=Invoke("PrintSelected");await Task.Delay(150);
            if(http.Actions.Count!=0)throw new InvalidOperationException("Recovery changed the queue before the operator confirmed.");
        }
        else if(scenario=="print-rules")
        {
            queue.SelectedIndex=0;((CheckBox)Field("_partial")).IsChecked=false;
            await print.PrintAsync([http.Items[0]],new(),false);
            if(http.Actions.Count!=0||!message.Text.Contains("Recuperar solicitudes",StringComparison.Ordinal))throw new InvalidOperationException("Reserved selection was silently reduced to zero or printed again.");
            queue.SelectedIndex=14;await Invoke("PrintAccumulated");
            if(http.Actions.Count!=0||!message.Text.Contains("requiere 14",StringComparison.Ordinal))throw new InvalidOperationException("Incomplete accumulated sheet was not explained.");
            queue.SelectedIndex=0;await Invoke("Requeue");
            if(http.Actions.Count!=0||!message.Text.Contains("motivo",StringComparison.Ordinal))throw new InvalidOperationException("Recovery without a reason was accepted.");
        }
        else
        {
            if(scenario=="print-single-native")
            {
                ((CheckBox)Field("_partial")).IsChecked=false;queue.SelectedIndex=0;await Invoke("PrintSelected");
            }
            else await Invoke("PrintAccumulated");
            var expected=scenario=="print-single-native"?1:17;
            if(http.Actions.Count!=1||http.Actions[0].Action!="Reserved"||http.Actions[0].PrintIds.Count!=expected)throw new InvalidOperationException("Print batch mismatch: "+message.Text);
            if(!(bool)Field("_busy"))throw new InvalidOperationException("Print transport did not remain active: "+message.Text);
            if(((List<Canvas>)Field("_pages")).Count!=(expected+13)/14)throw new InvalidOperationException("Print pages dropped part of the selected batch.");
        }
        await CaptureImportWindow(print,"physical-"+scenario+".png");WriteProof();
        _physicalInspect=async command=>
        {
            if(command.TryGetProperty("recoveryDecision",out var decision))
            {
                var dialog=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(print.Content.XamlRoot).Select(p=>p.Child as ContentDialog??VisualDescendants<ContentDialog>(p.Child).FirstOrDefault()).FirstOrDefault(d=>d is not null);
                if(dialog is null){if(recovery is not null&&recovery.IsCompleted)await recovery;throw new InvalidOperationException("Recovery dialog was not present in its owning XamlRoot.");}
                var label=decision.GetString()=="cancel"?"Cancelar":"Recuperar e imprimir";
                var button=VisualDescendants<Button>(dialog).Single(b=>b.Content as string==label);
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button).GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                if(recovery is not null)await recovery;
            }
            if(command.TryGetProperty("simulateCompletion",out var simulated))
            {
                var batch=((IReadOnlyList<PhysicalPrintRequest>)Field("_printing")).ToArray();
                await (Task)typeof(PhysicalPrintWindow).GetMethod("CompletePrint",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(print,[batch,Enum.Parse<PrintTaskCompletion>(simulated.GetString()!),null])!;
            }
            if(command.TryGetProperty("recover",out var recover)&&recover.GetBoolean())
            {
                queue.SelectedIndex=0;((TextBox)Field("_reason")).Text="Validación aislada: impresión no realizada; recuperar reserva";recovery=Invoke("Requeue");await Task.Delay(150);return;
            }
            if(command.TryGetProperty("expectedPrintState",out var state))
            {
                if(recovery is not null)await recovery;
                var expected=state.GetString();
                if(expected!="Reserved")for(var i=0;i<80&&(bool)Field("_busy");i++)await Task.Delay(40);
                if(http.Actions.LastOrDefault()?.Action!=expected||expected!="Reserved"&&(bool)Field("_busy"))throw new InvalidOperationException("Print state mismatch: "+message.Text);
                if(expected=="Queued"&&http.Actions.Last().Reason is not {Length:>0})throw new InvalidOperationException("Recovery lost its audit reason.");
                if(scenario=="print-recover-selected"&&expected=="Reserved"&&(http.Actions.Count!=2||http.Actions[0].Action!="Queued"||http.Actions.Any(a=>a.PrintIds.Count!=1||a.PrintIds[0]!=http.Items[4].Id)||http.Items[0].State!="Reserved"))throw new InvalidOperationException("Direct recovery changed another request or failed to reserve exactly CROCKING.");
            }
            if(command.TryGetProperty("expectNoPrint",out var noPrint)&&noPrint.GetBoolean()){if(recovery is not null)await recovery;if(http.Actions.Count!=0)throw new InvalidOperationException("Canceling recovery changed the queue.");}
            await CaptureImportWindow(print,"physical-"+scenario+"-completed.png");WriteProof();
        };
        object Field(string name)=>typeof(PhysicalPrintWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(print)!;
        Task Invoke(string name)=>(Task)typeof(PhysicalPrintWindow).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(print,null)!;
        void WriteProof()=>File.WriteAllText(Path.Combine(_directory,"physical-"+scenario+"-acceptance.json"),JsonSerializer.Serialize(new{Passed=true,Scenario=scenario,PrintWindowHandle=WinRT.Interop.WindowNative.GetWindowHandle(print).ToInt64(),Busy=(bool)Field("_busy"),PagesRequested=pagesRequested,NativePreviewVerified=pagesRequested>0,PageCount=((List<Canvas>)Field("_pages")).Count,PreviewTests=((IReadOnlyList<PhysicalPrintRequest>)Field("_printing")).Select(p=>p.Test),PreviewHeading=((TextBlock)Field("_previewHeading")).Text,PrimaryAction=((Button)Field("_selectionButton")).Content,Actions=http.Actions,Message=message.Text,Boundary="Real WinUI and PrintDocument; Windows print UI attempted. Synthetic queue, HTTP and explicitly simulated completion events when requested. No physical printer output or production changes."}));
    }
    private sealed class PhysicalPrintFixtureHttp:HttpMessageHandler,IHttpClientFactory
    {
        private readonly List<PhysicalPrintRequest> _items;
        public List<PhysicalPrintRequest> Items=>_items;
        public List<PhysicalPrintAction> Actions{get;}=[];
        public PhysicalPrintFixtureHttp(bool reserved)
        {
            _items=Enumerable.Range(1,17).Select(i=>new PhysicalPrintRequest(Guid.NewGuid(),i,"SYNTHETIC-PRINT",i switch{5=>"CROCKING",15=>"SNAGGING BEAN BAG",16=>"UPF",17=>"WATER",_=>"OTRA PRUEBA "+i},PhysicalBarcode.Sticker(i),DateTimeOffset.UtcNow,reserved&&i<=14?"Reserved":"Queued",null,null)).ToList();
        }
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("https://synthetic.invalid")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            if(request.RequestUri!.AbsolutePath!="/api/physical/prints")throw new InvalidOperationException("Unexpected print fixture endpoint.");
            if(request.Method==HttpMethod.Get)return new(HttpStatusCode.OK){Content=JsonContent.Create(_items)};
            var action=(await request.Content!.ReadFromJsonAsync<PhysicalPrintAction>(cancellationToken))!;Actions.Add(action);
            foreach(var id in action.PrintIds){var index=_items.FindIndex(p=>p.Id==id);_items[index]=_items[index] with{State=action.Action};}
            return new(HttpStatusCode.OK){Content=JsonContent.Create(true)};
        }
    }
}
