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
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private async Task ValidateBibliotecaAsync()
    {
        using var http=new BibliotecaHttp();var view=new BibliotecaView(new PlanningApiClient(http),()=>[PlanningPermissions.View,PlanningPermissions.Equivalences],()=>false);
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));root.RequestedTheme=ElementTheme.Dark;PlanningUi.Place(root,PlanningUi.Text("VALIDACIÓN SINTÉTICA · cliente WinUI real · HTTP de fixture",12,true),0);PlanningUi.Place(root,view,1);_window!.Content=root;
        _window.AppWindow.MoveAndResize(new RectInt32(30,30,1366,850));await Task.Delay(200);await view.Load();await Task.Delay(200);
        async Task Wait(Func<bool> done){for(var i=0;i<150&&!done();i++)await Task.Delay(30);if(!done())throw new InvalidOperationException("La operación de Biblioteca no terminó.");await Task.Delay(180);}
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Select(p=>p.Child as ContentDialog??VisualDescendants<ContentDialog>(p.Child).FirstOrDefault()).FirstOrDefault(d=>d is not null);
        await SaveClosureImage(root,"biblioteca-tabla.png");
        if(!VisualDescendants<TextBlock>(root).Any(t=>t.Text.Contains("2,443",StringComparison.Ordinal)||t.Text.Contains("2443",StringComparison.Ordinal)))throw new InvalidOperationException("No se muestra la paginación de Biblioteca.");
        var edit=(Task)typeof(BibliotecaView).GetMethod("Edit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[http.Entry])!;
        await Wait(()=>Dialog() is not null);var dialog=Dialog()!;await Task.Delay(250);await SaveClosureImage(dialog,"biblioteca-editor.png");
        var pivot=VisualDescendants<Pivot>(dialog).Single();if(pivot.Items.Count!=6)throw new InvalidOperationException("Faltan pestañas de evidencia.");
        pivot.SelectedIndex=3;await Task.Delay(200);await SaveClosureImage(dialog,"biblioteca-paneles.png");pivot.SelectedIndex=0;await Task.Delay(150);
        VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Nombre de Planificación").Text="NICKEL RELEASE REVISADO";
        VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Motivo y fuente del cambio").Text="Validación de edición persistente mediante API";
        var save=VisualDescendants<Button>(dialog).Single(b=>b.Content as string=="Publicar clasificación");((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();await edit;
        if(http.Edit?.PlanningName!="NICKEL RELEASE REVISADO")throw new InvalidOperationException("La UI no envió la edición al API.");
        File.WriteAllText(Path.Combine(_directory,"biblioteca.json"),JsonSerializer.Serialize(new{Passed=true,Boundary="WinUI real con cliente HTTP de fixture; persistencia PostgreSQL validada por separado.",Table=true,ServerPaging=true,Tabs=6,EditSent=true,Width=1366,Height=850},ReportOptions));
    }
    private sealed class BibliotecaHttp : HttpMessageHandler,IHttpClientFactory
    {
        public BibliotecaEntry Entry{get;private set;}=new("LIMS-01360","Nickel Release","NICKEL RELEASE","CHEMICAL",1,"VALIDACION_TECNICA_PENDIENTE","ACTIVO_DESARROLLO","{}");
        public BibliotecaEdit? Edit{get;private set;}
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("http://fixture.invalid/")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.Method==HttpMethod.Put){Edit=await request.Content!.ReadFromJsonAsync<BibliotecaEdit>(cancellationToken:ct);Entry=Entry with{PlanningName=Edit!.PlanningName,Version=2};return new(HttpStatusCode.NoContent);}
            if(request.RequestUri!.AbsolutePath.Contains("/entries/",StringComparison.Ordinal))return new(HttpStatusCode.OK){Content=JsonContent.Create(new BibliotecaDetail(Entry,["{\"metodo_literal\":\"EN 1811:2023\"}"],[new("7440-02-0","Nickel","{}","IDENTIDAD")],[new(new("SYNTH-001","A",Entry.TestName,"EN 1811:2023","Synthetic Buyer"),[new("7440-02-0","Nickel","Fuente sintética")],"RESULTADO_AFIRM")],[],[]))};
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new BibliotecaPage([Entry],2443,1,100,true,Entry.Version))};
        }
    }
}
