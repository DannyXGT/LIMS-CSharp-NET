using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private static readonly string[] WorkflowViewports=["1366x768","1280x800"];
    private PlanningJobsView? _workflowJobs;
    private PlanningWorkflowsView? _workflowQueues;
    private WorkflowHttp? _workflowHttp;
    private async Task ValidateWorkflowsAsync()
    {
        _workflowJobs?.Dispose();_workflowQueues?.Dispose();_workflowHttp?.Dispose();var http=new WorkflowHttp();_workflowHttp=http;var allow=true;var opened=false;var changed=false;
        var api=new PlanningApiClient(http);var jobs=new PlanningJobsView(api,_=>Task.CompletedTask,()=>allow?[PlanningPermissions.View,PlanningPermissions.EditWip]:[PlanningPermissions.View]);_workflowJobs=jobs;
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));root.Margin=new(12);root.Background=PlanningUi.Brush("LimsBackgroundBrush");root.RequestedTheme=ElementTheme.Dark;
        PlanningUi.Place(root,PlanningUi.Text("VALIDACIÓN LOCAL · datos ficticios · sin servidor ni base de datos",11,true),0);PlanningUi.Place(root,jobs,1);
        _window!.Content=root;if(_window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)presenter.Restore();_window.AppWindow.MoveAndResize(new RectInt32(30,30,1366,768));await Task.Delay(200);await jobs.Load();await Task.Delay(150);
        static void Invoke(Button button)=>((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        async Task Wait(Func<bool> done){for(var i=0;i<150&&!done();i++)await Task.Delay(30);if(!done())throw new InvalidOperationException("Workflow UI did not finish the expected operation.");await Task.Delay(180);}
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Select(p=>p.Child as ContentDialog??VisualDescendants<ContentDialog>(p.Child).FirstOrDefault()).FirstOrDefault(d=>d is not null);
        var sheet=VisualDescendants<PlanningSheetGrid>(jobs).Single();sheet.Select(0,0);sheet.Model.Select(1,0,true);sheet.Paint();
        sheet.CellMenu.ShowAt(sheet,new Windows.Foundation.Point(160,110));await Task.Delay(150);
        var submenu=sheet.CellMenu.Items.OfType<MenuFlyoutSubItem>().Single(i=>i.Text=="Gestionar pruebas seleccionadas");
        if(submenu.Items.OfType<MenuFlyoutItem>().Count()!=5)throw new InvalidOperationException("The context menu is missing workflow categories.");
        var submenuPeer=FrameworkElementAutomationPeer.CreatePeerForElement(submenu)??throw new InvalidOperationException("Workflow submenu automation is unavailable.");
        ((IExpandCollapseProvider)submenuPeer.GetPattern(PatternInterface.ExpandCollapse)).Expand();await Task.Delay(150);
        await SaveClosureImage(root,"consulta-menu-gestiones.png");
        var reanalysis=submenu.Items.OfType<MenuFlyoutItem>().Single(i=>i.Text=="Reanálisis");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(reanalysis).GetPattern(PatternInterface.Invoke)).Invoke();await Wait(()=>Dialog() is not null);
        var dialog=Dialog()!;var checks=VisualDescendants<CheckBox>(dialog).Where(c=>c.Content is StackPanel).ToArray();if(checks.Length!=2)throw new InvalidOperationException("The selected test range was not preserved by the preview.");
        checks[1].IsChecked=false;var reason=VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Motivo obligatorio");reason.Text="Confirmación puntual de una sola prueba";
        await Wait(()=>VisualDescendants<CheckBox>(dialog).Single(c=>c.Content as string=="Seleccionar todas las pruebas disponibles").IsChecked is null);
        await Task.Delay(400);await SaveClosureImage(dialog,"consulta-reanalisis-seleccion-parcial.png");
        Button Primary()=>VisualDescendants<Button>(dialog).Single(b=>b.Content as string=="Registrar reanálisis");Invoke(Primary());await Wait(()=>http.Creates.Count==1&&dialog.IsPrimaryButtonEnabled);
        if(Dialog()!=dialog||reason.Text!="Confirmación puntual de una sola prueba"||checks[1].IsChecked!=false)throw new InvalidOperationException("A failed workflow save discarded the selected tests or reason.");
        Invoke(Primary());await Wait(()=>http.Creates.Count==2&&Dialog() is null);
        if(http.Creates[0].RequestId!=http.Creates[1].RequestId||http.Creates[1].Targets.Count!=1)throw new InvalidOperationException("A partial workflow retry changed its operation identity or included another test.");
        await Wait(()=>sheet.Model.Rows.Any(r=>r.DisplayJob.StartsWith("RE",StringComparison.Ordinal)));await SaveClosureImage(root,"consulta-reanalisis-registrado.png");
        root.Children.Remove(jobs);jobs.Dispose();
        var queues=new PlanningWorkflowsView(api,_=>{opened=true;return Task.CompletedTask;},()=>allow);_workflowQueues=queues;queues.Changed+=()=>{changed=true;return Task.CompletedTask;};PlanningUi.Place(root,queues,1);await Task.Delay(150);await queues.Load();await Task.Delay(150);
        var list=VisualDescendants<ListView>(queues).Single(l=>AutomationProperties.GetName(l)=="Listado de gestiones de pruebas");
        foreach(var kind in PlanningWorkflowKinds.All)
        {
            var tab=VisualDescendants<Button>(queues).Single(b=>AutomationProperties.GetName(b)==PlanningWorkflowKinds.Label(kind));Invoke(tab);await Wait(()=>list.Items.OfType<PlanningWorkflowCase>().Any()&&list.Items.OfType<PlanningWorkflowCase>().All(r=>r.Kind==kind));
        }
        foreach(var size in new[]{new SizeInt32(1366,768),new SizeInt32(1280,800)})
        {
            _window.AppWindow.MoveAndResize(new RectInt32(30,30,size.Width,size.Height));await Task.Delay(200);
            foreach(var control in VisualDescendants<Button>(queues).Where(b=>PlanningWorkflowKinds.All.Select(PlanningWorkflowKinds.Label).Contains(AutomationProperties.GetName(b),StringComparer.Ordinal)))
            {var point=control.TransformToVisual(root).TransformPoint(new());if(point.X<0||point.X+control.ActualWidth>root.ActualWidth+1)throw new InvalidOperationException("A workflow category falls outside the window.");}
            await SaveClosureImage(root,$"gestiones-bandejas-{size.Width}.png");
        }
        list.SelectedIndex=0;await Task.Delay(150);Invoke(VisualDescendants<Button>(queues).Single(b=>AutomationProperties.GetName(b)=="Abrir expediente"));if(!opened)throw new InvalidOperationException("The workflow did not open its real dossier callback.");
        var finish=VisualDescendants<Button>(queues).Single(b=>AutomationProperties.GetName(b)=="Retomar programación");Invoke(finish);await Wait(()=>Dialog() is not null);
        var resolution=Dialog()!;VisualDescendants<TextBox>(resolution).Single(t=>t.Header as string=="Motivo obligatorio").Text="Muestra recibida y disponible para programar";
        var confirm=VisualDescendants<Button>(resolution).Single(b=>b.Content as string=="Confirmar");await Wait(()=>confirm.IsEnabled);Invoke(confirm);await Wait(()=>changed&&Dialog() is null);
        if(http.Decisions!=1)throw new InvalidOperationException("Workflow release was not persisted through the real API client.");
        Invoke(VisualDescendants<Button>(queues).Single(b=>AutomationProperties.GetName(b)=="Reanálisis"));await Wait(()=>list.Items.Count>0);allow=false;list.SelectedIndex=0;await Task.Delay(100);
        if(finish.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Read-only access exposes a workflow mutation.");
        await SaveClosureImage(root,"gestiones-reanalisis.png");
        File.WriteAllText(Path.Combine(_directory,"workflows.json"),JsonSerializer.Serialize(new{Passed=true,Boundary="Real WinUI Consulta, context menu, dialogs and workflow module with real API client and in-memory HTTP fixture. No production or database acceptance.",SelectedRangePreserved=true,PartialTestSelection=true,FailedDraftPreserved=true,IdempotentRetry=true,AllFiveQueues=true,ReleasePersisted=true,ReadOnlyProtected=true,DossierOpened=opened,Scale=root.XamlRoot.RasterizationScale,Viewports=WorkflowViewports},ReportOptions));
    }
    private sealed class WorkflowHttp : HttpMessageHandler,IHttpClientFactory
    {
        private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
        private readonly Guid _episode=Guid.NewGuid();private readonly List<PlanningRow> _rows=[];private readonly List<PlanningWorkflowCase> _cases=[];
        public List<PlanningWorkflowCreate> Creates {get;}=[];public int Decisions;
        public WorkflowHttp()
        {
            for(var i=0;i<3;i++)_rows.Add(new(_episode,Guid.NewGuid(),"GUAT26050123",new(2026,12,14),new(2026,12,16),i==0?"TECHNICAL PH - Textile body":i==1?"TECHNICAL PH - Printed trim":"FORMALDEHYDE",i<2?"PH":"FORMALDEHYDE","CHEMICAL","Regular",null,null,"Sin información",null,null,"ReportList","Cliente de validación","Proveedor de fixture",false,Progress:"PENDIENTE",ProgressPercent:0,InCurrentPlanning:true));
            foreach(var kind in PlanningWorkflowKinds.All)_cases.Add(new(Guid.NewGuid(),kind,"Open",_episode,Guid.NewGuid(),PlanningWorkflowKinds.Repeats(kind)?Guid.NewGuid():null,"GUAT260"+(50000+_cases.Count),kind=="Subcontract"?"METALES PESADOS":"PH","TECHNICAL PH","CHEMICAL","Verificación adicional solicitada por el laboratorio",kind=="Subcontract"?"Laboratorio externo de validación":null,"Analista de validación",DateTimeOffset.UtcNow,0,false));
        }
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("http://fixture.invalid/")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            if(path=="/api/planning/jobs")return Reply(new PlanningPage(_rows.ToArray(),_rows.Count,1,100,new(1,_rows.Count,0,_rows.Count,0,_rows.Count),Projection:"Jobs"));
            if(path=="/api/planning/workflows/preview")
            {
                var selection=(await request.Content!.ReadFromJsonAsync<PlanningWorkflowSelection>(Json,ct))!;
                return Reply(new PlanningWorkflowPreview(_rows.Where(r=>selection.ExecutionIds.Contains(r.ExecutionId!.Value)||selection.Jobs.Contains(r.Job,StringComparer.Ordinal)).Select(r=>new PlanningWorkflowTarget(r.ExecutionId!.Value,0,r.Job,r.PlanningTest,r.OriginalTest!,r.Laboratory,false,false,InDate:r.InDate,DueDate:r.DueDate)).ToArray(),42));
            }
            if(path=="/api/planning/workflows"&&request.Method==HttpMethod.Post)
            {
                var body=(await request.Content!.ReadFromJsonAsync<PlanningWorkflowCreate>(Json,ct))!;Creates.Add(body);
                if(Creates.Count==1)return Reply(new{message="Fallo simulado. Se conserva la selección; reintente."},HttpStatusCode.ServiceUnavailable);
                var ids=new List<Guid>();foreach(var target in body.Targets)
                {
                    var id=Guid.NewGuid();var generated=Guid.NewGuid();ids.Add(id);var original=_rows.Single(r=>r.ExecutionId==target.ExecutionId);
                    _rows.Add(original with{ExecutionId=generated,ExecutionType=body.Kind+":v1",WorkflowKind=body.Kind,WorkflowLabel=PlanningWorkflowKinds.Label(body.Kind)+" · Abierta"});
                    _cases.Add(new(id,body.Kind,"Open",_episode,target.ExecutionId,generated,target.Job,target.Test,target.OriginalTest,target.Laboratory,body.Reason,body.Destination,"Analista de validación",DateTimeOffset.UtcNow,0,false));
                }
                return Reply(new PlanningWorkflowSaved(ids,ids.Count,ids.Count));
            }
            if(path=="/api/planning/workflows")
            {
                var query=request.RequestUri.Query.TrimStart('?').Split('&').Select(p=>p.Split('=',2)).ToDictionary(p=>p[0],p=>Uri.UnescapeDataString(p.Length==2?p[1]:""),StringComparer.Ordinal);
                var kind=query.GetValueOrDefault("Kind");var state=query.GetValueOrDefault("State","Open");var rows=_cases.Where(r=>(string.IsNullOrEmpty(kind)||r.Kind==kind)&&(state=="All"||r.State==state)).ToArray();
                return Reply(new PlanningWorkflowPage(rows,rows.Length,1,100,PlanningWorkflowKinds.All.Select(k=>new PlanningWorkflowCount(k,_cases.Count(r=>r.Kind==k&&r.State=="Open"),_cases.Count(r=>r.Kind==k&&r.State=="Resolved"),0)).ToArray()));
            }
            if(path.StartsWith("/api/planning/workflows/",StringComparison.Ordinal)&&request.Method==HttpMethod.Put)
            {
                var decision=(await request.Content!.ReadFromJsonAsync<PlanningWorkflowDecision>(Json,ct))!;var id=Guid.Parse(path.Split('/')[^1]);var index=_cases.FindIndex(r=>r.Id==id);var saved=_cases[index] with{State=decision.State,Version=1,Resolution=decision.Reason,ResolvedBy="Analista de validación",ResolvedAt=DateTimeOffset.UtcNow};_cases[index]=saved;Decisions++;return Reply(saved);
            }
            return Reply(new{message="Ruta de fixture no prevista"},HttpStatusCode.NotFound);
        }
        private static HttpResponseMessage Reply<T>(T value,HttpStatusCode status=HttpStatusCode.OK)=>new(status){Content=JsonContent.Create(value,options:Json)};
    }
}
