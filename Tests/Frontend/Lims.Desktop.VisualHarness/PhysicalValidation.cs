using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lims.Contracts.Physical;
using Lims.Desktop.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private async Task ShowPhysicalAsync(JsonElement data)
    {
        var scenario=data.TryGetProperty("scenario",out var scenarioValue)?scenarioValue.GetString():"programming";
        var http=new PhysicalFixtureHttp(scenario=="editor-aatcc"?"AATCC":"ISO");var api=new PlanningApiClient(http);var view=new PhysicalProgrammingView(api,()=>PhysicalPermissions.All);
        var host=new Grid{Background=PlanningUi.Brush("LimsBackgroundBrush"),RequestedTheme=ElementTheme.Dark};host.Children.Add(view);
        var overlay=new ContentControl{Content=host,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};Grid.SetRow(overlay,1);
        var workspace=(Grid)_shell!.FindName("Workspace");workspace.Children.Add(overlay);_shell.SelectWorkspace("planning");
        _shell.SetPlanningWorkspaceAccess(true);_shell.AddPlanningNavigationItem("Programación Física","planning-section");
        if(_window!.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)presenter.Restore();
        _window.AppWindow.MoveAndResize(new RectInt32(0,0,data.TryGetProperty("width",out var width)?width.GetInt32():1366,data.TryGetProperty("height",out var height)?height.GetInt32():768));
        await view.Load();await Task.Delay(250);await CaptureImportWindow(_window,"physical-programming.png");
        if(scenario=="scanner")
        {var scanner=new PhysicalScannerWindow(api,()=>PhysicalPermissions.All,_=>{});PlanningUi.Track(scanner);scanner.Activate();await Task.Delay(250);await CaptureImportWindow(scanner,"physical-scanner.png");}
        if(scenario?.StartsWith("editor",StringComparison.Ordinal)==true)
        {var editor=new PhysicalWorkWindow(api,http.Rows[0],()=>PhysicalPermissions.All,_=>{});PlanningUi.Track(editor);editor.Activate();await Task.Delay(600);var forms=(ListView)typeof(PhysicalWorkWindow).GetField("_forms",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;forms.SelectedIndex=0;await Task.Delay(200);await CaptureImportWindow(editor,scenario=="editor-aatcc"?"physical-editor-aatcc.png":"physical-editor-iso.png");}
        File.WriteAllText(Path.Combine(_directory,"physical-boundary.json"),JsonSerializer.Serialize(new{Boundary="Real WinUI views inside existing Shell; synthetic HTTP responses; no production authentication or database writes",Rows=http.Rows.Count,host.XamlRoot.RasterizationScale,Scenario=scenario}));
    }
    private sealed class PhysicalFixtureHttp:HttpMessageHandler,IHttpClientFactory
    {
        private readonly PhysicalTemplate _template;
        private readonly IReadOnlyList<PhysicalTemplate> _templates;
        public PhysicalFixtureHttp(string family)
        {
            using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates","physical.crocking.json")));
            _templates=JsonSerializer.Deserialize<List<PhysicalTemplate>>(json.RootElement.GetProperty("Physical").GetProperty("Templates").GetRawText(),JsonSerializerOptions.Web)!;
            _template=_templates.First(t=>t.Family==family);
        }
        public List<PhysicalRow> Rows{get;}=Enumerable.Range(1,500).Select(i=>new PhysicalRow(Guid.NewGuid(),Guid.NewGuid(),$"SYNTHETIC{i:D5}","CROCKING","Buyer sintético","Vendor sintético",i%4==0?"Express":"Regular",new(2026,12,8),new(2026,12,9),"In Progress",true,false,"10:30","Regular",Guid.NewGuid(),1,0,new Dictionary<string,string>{{"Cut",i%3==0?"Done":"Pending"},{"Laundry","NA"},{"Prepare",i%5==0?"Partial":"Pending"},{"Verify","Pending"}})).ToList();
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("https://synthetic.invalid")};
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var path=request.RequestUri!.AbsolutePath;object result=path.EndsWith("programming",StringComparison.Ordinal)?new PhysicalPage(Rows,2500,1,500):path.EndsWith("templates",StringComparison.Ordinal)?_templates:
                path.EndsWith("runs",StringComparison.Ordinal)?new[]{new PhysicalRunSummary(Rows[0].RunId!.Value,1,0,Rows[0].States,DateTimeOffset.UtcNow)}:
                path.EndsWith("forms",StringComparison.Ordinal)?new[]{new PhysicalForm(Guid.NewGuid(),Rows[0].RunId!.Value,_template.Family,_template.Method,_template.Id,_template.Revision,_template.Sha256,"Componente sintético","Draft",0,false,new Dictionary<string,string>(),"Pending",null)}:
                path.EndsWith("stickers",StringComparison.Ordinal)?new[]{new PhysicalSticker(1,Rows[0].RunId!.Value,Rows[0].Job,"CROCKING",PhysicalBarcode.Sticker(1),DateTimeOffset.UtcNow)}:Array.Empty<PhysicalReport>();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(result)});
        }
    }
}
