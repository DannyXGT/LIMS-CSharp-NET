using System.Net;
using System.Net.Http.Json;
using System.Reflection;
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
    private async Task ValidateBibliotecaAsync()
    {
        using var http=new BibliotecaHttp{Mode="empty"};var view=new BibliotecaView(new PlanningApiClient(http),()=>[PlanningPermissions.View,PlanningPermissions.Equivalences,PlanningPermissions.Import],()=>true);
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));root.RequestedTheme=ElementTheme.Dark;PlanningUi.Place(root,PlanningUi.Text("VALIDACIÓN SINTÉTICA · cliente WinUI real · HTTP de fixture",12,true),0);PlanningUi.Place(root,view,1);_window!.Content=root;
        _window.AppWindow.MoveAndResize(new RectInt32(30,30,1366,850));await Task.Delay(200);await view.Load();await Task.Delay(200);
        async Task Wait(Func<bool> done){for(var i=0;i<150&&!done();i++)await Task.Delay(30);if(!done())throw new InvalidOperationException("La operación de Biblioteca no terminó.");await Task.Delay(180);}
        ContentDialog? Dialog()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Select(p=>p.Child as ContentDialog??VisualDescendants<ContentDialog>(p.Child).FirstOrDefault()).FirstOrDefault(d=>d is not null);
        bool Has(string text)=>VisualDescendants<TextBlock>(root).Any(t=>t.Text.Contains(text,StringComparison.Ordinal));
        if(!Has("Publica tu Biblioteca Maestra")||Has("reversión explícita"))throw new InvalidOperationException("El catálogo ausente debe mostrar la guía de publicación, sin atribuir una reversión.");
        await SaveClosureImage(root,"biblioteca-sin-catalogo.png");
        http.Mode="inactive";await view.Load();await Task.Delay(200);if(!Has("pendiente de activación"))throw new InvalidOperationException("No se diferencia el catálogo inactivo.");await SaveClosureImage(root,"biblioteca-inactiva.png");
        http.Mode="active";await view.Load();await Task.Delay(200);
        await SaveClosureImage(root,"biblioteca-tabla.png");
        if(!VisualDescendants<TextBlock>(root).Any(t=>t.Text.Contains("2,443",StringComparison.Ordinal)||t.Text.Contains("2443",StringComparison.Ordinal)))throw new InvalidOperationException("No se muestra la paginación de Biblioteca.");
        http.Mode="nomatches";await view.Load();await Task.Delay(150);if(!Has("Sin coincidencias")||Has("Publica tu Biblioteca Maestra"))throw new InvalidOperationException("Una búsqueda vacía no debe confundirse con un catálogo sin publicar.");
        http.Mode="active";await view.Load();http.Mode="error";await view.Load();await Task.Delay(150);if(!Has("se conserva la consulta anterior")||VisualDescendants<ListView>(root).Single().Items.Count!=8)throw new InvalidOperationException("El error de actualización debe conservar los datos anteriores.");
        http.Mode="active";await view.Load();await Task.Delay(150);
        VisualDescendants<InfoBar>(root).Single().IsOpen=false;
        var pageSize=VisualDescendants<ComboBox>(root).Single();pageSize.SelectedItem=500;await Wait(()=>http.LastPageSize==500);await Task.Delay(150);
        void Invoke(Button button)=>((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Invoke(VisualDescendants<Button>(root).Single(b=>AutomationProperties.GetName(b)=="Siguiente"));await Wait(()=>http.LastPage==2);
        Invoke(VisualDescendants<Button>(root).Single(b=>AutomationProperties.GetName(b)=="Anterior"));await Wait(()=>http.LastPage==1);
        _window.AppWindow.MoveAndResize(new RectInt32(30,30,1280,800));await Task.Delay(200);await SaveClosureImage(root,"biblioteca-1280.png");_window.AppWindow.MoveAndResize(new RectInt32(30,30,1366,850));await Task.Delay(150);
        var edit=(Task)typeof(BibliotecaView).GetMethod("Edit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[http.Entry])!;
        await Wait(()=>Dialog() is not null);var dialog=Dialog()!;await Task.Delay(250);await SaveClosureImage(dialog,"biblioteca-editor.png");
        var pivot=VisualDescendants<Pivot>(dialog).Single();if(pivot.Items.Count!=6)throw new InvalidOperationException("Faltan pestañas de evidencia.");
        pivot.SelectedIndex=3;await Task.Delay(200);await SaveClosureImage(dialog,"biblioteca-paneles.png");pivot.SelectedIndex=0;await Task.Delay(150);
        VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Nombre de Planificación").Text="NICKEL RELEASE REVISADO";
        var save=VisualDescendants<Button>(dialog).Single(b=>b.Content as string=="Publicar clasificación");Invoke(save);await Wait(()=>VisualDescendants<InfoBar>(dialog).Any(b=>b.IsOpen));if(http.Edit is not null||Dialog() is null)throw new InvalidOperationException("La validación debe conservar abierto el editor sin publicar.");
        VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Motivo y fuente del cambio").Text="Validación de edición persistente mediante API";
        http.RejectNextEdit=true;Invoke(save);await Wait(()=>!http.RejectNextEdit);if(Dialog() is null||VisualDescendants<TextBox>(dialog).Single(t=>t.Header as string=="Nombre de Planificación").Text!="NICKEL RELEASE REVISADO")throw new InvalidOperationException("Un error al guardar debe conservar el editor y los cambios.");
        Invoke(save);await edit;
        if(http.Edit?.PlanningName!="NICKEL RELEASE REVISADO")throw new InvalidOperationException("La UI no envió la edición al API.");
        http.Mode="error";var unavailable=new BibliotecaView(new PlanningApiClient(http),()=>[PlanningPermissions.View],()=>false);PlanningUi.Place(root,unavailable,1);root.Children.Remove(view);await unavailable.Load();await Task.Delay(150);if(!Has("No pudimos cargar la Biblioteca")||Has("Sin catálogo"))throw new InvalidOperationException("Un error inicial no debe afirmar que el catálogo está ausente.");
        http.Mode="active";await unavailable.Load();await Task.Delay(150);if(VisualDescendants<Button>(unavailable).Single(b=>AutomationProperties.GetName(b)=="Publicar catálogo").IsEnabled)throw new InvalidOperationException("Una cuenta de consulta no puede publicar el catálogo.");
        File.WriteAllText(Path.Combine(_directory,"biblioteca.json"),JsonSerializer.Serialize(new{Passed=true,Boundary="WinUI real con cliente HTTP de fixture; persistencia PostgreSQL validada por separado.",Table=true,ServerPaging=true,Tabs=6,EditSent=true,EmptyCatalogue=true,InactiveCatalogue=true,EmptySearch=true,StaleDataPreserved=true,InitialError=true,PageSize500=true,EditorRetainedOnError=true,ReadOnlyPermissions=true,Width=1366,MinimumWidth=1280},ReportOptions));
    }
    private sealed class BibliotecaHttp : HttpMessageHandler,IHttpClientFactory
    {
        public BibliotecaEntry Entry{get;private set;}=new("LIMS-01360","Nickel Release","NICKEL RELEASE","CHEMICAL",1,"VALIDACION_TECNICA_PENDIENTE","ACTIVO_DESARROLLO","{}");
        public BibliotecaEdit? Edit{get;private set;}
        public string Mode{get;set;}="active";
        public bool RejectNextEdit{get;set;}
        public int LastPageSize{get;private set;}
        public int LastPage{get;private set;}
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("http://fixture.invalid/")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(Mode=="error")return new(HttpStatusCode.ServiceUnavailable){Content=JsonContent.Create(new{message="Fallo sintético de conexión durante la consulta",code="server.unavailable",correlationId="synthetic-only"})};
            if(request.Method==HttpMethod.Put){var edit=await request.Content!.ReadFromJsonAsync<BibliotecaEdit>(cancellationToken:ct);if(RejectNextEdit){RejectNextEdit=false;return new(HttpStatusCode.BadRequest){Content=JsonContent.Create(new{message="Rechazo sintético de validación; se conservan los campos."})};}Edit=edit;Entry=Entry with{PlanningName=Edit!.PlanningName,Version=2};return new(HttpStatusCode.NoContent);}
            if(request.RequestUri!.AbsolutePath.Contains("/entries/",StringComparison.Ordinal))return new(HttpStatusCode.OK){Content=JsonContent.Create(new BibliotecaDetail(Entry,["{\"metodo_literal\":\"EN 1811:2023\"}"],[new("7440-02-0","Nickel","{}","IDENTIDAD")],[new(new("SYNTH-001","A",Entry.TestName,"EN 1811:2023","Synthetic Buyer"),[new("7440-02-0","Nickel","Fuente sintética")],"RESULTADO_AFIRM")],[],[]))};
            var query=request.RequestUri.Query.TrimStart('?').Split('&').Select(s=>s.Split('=',2)).ToDictionary(p=>p[0],p=>p.Length>1?p[1]:"");LastPageSize=query.TryGetValue("pageSize",out var size)?int.Parse(size,System.Globalization.CultureInfo.InvariantCulture):100;LastPage=query.TryGetValue("page",out var page)?int.Parse(page,System.Globalization.CultureInfo.InvariantCulture):1;
            var items=new[]{Entry,Entry with{Code="LIMS-00025",TestName="AP/APEO – Alkylphenols and alkylphenol ethoxylates",PlanningName="AP / APEO"},Entry with{Code="LIMS-00340",TestName="Color Fastness to Crocking",PlanningName="CROCKING",Laboratory="PHYSICAL"},Entry with{Code="LIMS-01264",TestName="Determination of Bisphenols",PlanningName="BISPHENOL"},Entry with{Code="LIMS-02053",TestName="Total Cadmium",PlanningName="POR CONTEXTO"},Entry with{Code="LIMS-01980",TestName="Restricted aromatic amines derived from azo colourants",PlanningName="AZO"},Entry with{Code="LIMS-02041",TestName="Total Lead in Surface Coating",PlanningName="CADMIUM / LEAD"},Entry with{Code="LIMS-01670",TestName="Phthalates Content",PlanningName="PHTHALATES"}};
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new BibliotecaPage(Mode is "empty" or "nomatches"?[]:items,Mode is "empty" or "nomatches"?0:2443,LastPage,LastPageSize,Mode=="active",Mode=="empty"?0:Entry.Version))};
        }
    }
}
