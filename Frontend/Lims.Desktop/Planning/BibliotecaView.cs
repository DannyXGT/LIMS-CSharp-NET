using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lims.Contracts.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed class BibliotecaView : Grid
{
    private readonly PlanningApiClient _api;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Func<bool> _admin;
    private readonly TextBox _search=PlanningUi.Field("Buscar nombre, método, CAS o alias",max:2048);
    private readonly ComboBox _size=new(){ItemsSource=new[]{50,100,250,500},SelectedIndex=1,Width=100};
    private readonly ListView _rows=new(){SelectionMode=ListViewSelectionMode.Single,IsItemClickEnabled=true};
    private readonly TextBlock _message=PlanningUi.Text("",13,true);private readonly TextBlock _count=PlanningUi.Text("",13);
    private int _page=1;private bool _busy;private BibliotecaPage? _current;
    private bool CanEdit=>_permissions().Contains(PlanningPermissions.Equivalences,StringComparer.Ordinal);
    public BibliotecaView(PlanningApiClient api,Func<IReadOnlyList<string>> permissions,Func<bool> admin)
    {
        _api=api;_permissions=permissions;_admin=admin;Padding=new Thickness(20);RowSpacing=12;
        ScrollViewer.SetHorizontalScrollBarVisibility(_rows,ScrollBarVisibility.Auto);
        var columns=new Grid{ColumnSpacing=16,Padding=new Thickness(8)};foreach(var width in new[]{110d,440d,210d,180d,260d})columns.ColumnDefinitions.Add(new(){Width=new(width)});
        var labels=new[]{"Código","Nombre técnico TIPS","Planificación","Laboratorio","Estado técnico"};for(var i=0;i<labels.Length;i++){var label=PlanningUi.Text(labels[i],13,true);Grid.SetColumn(label,i);columns.Children.Add(label);}_rows.Header=columns;
        RowDefinitions.Add(new(){Height=GridLength.Auto});RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});RowDefinitions.Add(new(){Height=GridLength.Auto});
        _size.VerticalAlignment=VerticalAlignment.Bottom;
        var heading=PlanningUi.Stack(PlanningUi.Text("Biblioteca Maestra",24),PlanningUi.Text("Clasificación operativa y evidencia de analitos. Una propuesta de CAS no es un resultado de laboratorio.",13,true),
            PlanningUi.Row(_search,PlanningUi.Button("Buscar",async()=>{_page=1;await Load();},true),_size),
            PlanningUi.Row(PlanningUi.Button("Incorporar archivo",Import),PlanningUi.Button("Actualizar JOB abiertos",Recalculate),PlanningUi.Button("Casos para revisión",Issues),PlanningUi.Button("Activación / reversión",Activation)),_message);
        PlanningUi.Place(this,heading,0);PlanningUi.Place(this,_rows,1);PlanningUi.Place(this,PlanningUi.Row(PlanningUi.Button("Anterior",async()=>{if(_page>1){_page--;await Load();}}),_count,PlanningUi.Button("Siguiente",async()=>{if(_current is{} c&&_page*c.PageSize<c.Total){_page++;await Load();}})),2);
        _rows.ItemClick+=async(_,e)=>{if(e.ClickedItem is ListViewItem{Tag:BibliotecaEntry entry})await Edit(entry);};
        _search.KeyDown+=async(_,e)=>{if(e.Key==Windows.System.VirtualKey.Enter){_page=1;await Load();}};
    }
    public async Task Load()
    {
        if(_busy)return;_busy=true;
        try
        {
            var response=await _api.Biblioteca(_search.Text,_page,(int)_size.SelectedItem,CancellationToken.None);
            if(!response.IsSuccess||response.Value is not {} page){_message.Text=response.Error??"No se pudo cargar Biblioteca. Reintente.";return;}
            _current=page;_rows.Items.Clear();
            foreach(var entry in page.Items)
            {
                var row=new Grid{ColumnSpacing=16,Padding=new Thickness(8)};foreach(var width in new[]{110d,440d,210d,180d,260d})row.ColumnDefinitions.Add(new(){Width=new(width)});
                var values=new[]{entry.Code,entry.TestName,entry.PlanningName,entry.Laboratory,"Validación técnica pendiente"};
                for(var i=0;i<values.Length;i++){var text=PlanningUi.Text(values[i],13,true);Grid.SetColumn(text,i);row.Children.Add(text);}
                _rows.Items.Add(new ListViewItem{Content=row,Tag=entry,HorizontalContentAlignment=HorizontalAlignment.Stretch});
            }
            _count.Text=$"Página {page.Page} · {page.Total:N0} nombres · versión {page.Version}";_message.Text=page.Enabled?"Biblioteca activa · PostgreSQL":"Clasificador anterior activo por reversión explícita";
        }
        finally{_busy=false;}
    }
    private static ScrollViewer Scroll(UIElement content)=>new(){Content=content,MaxHeight=580,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
    private static TextBlock Text(string text){var block=PlanningUi.Text(text,13,true);block.IsTextSelectionEnabled=true;return block;}
    private static string Fields(string json)
    {
        using var doc=JsonDocument.Parse(json);return doc.RootElement.ValueKind==JsonValueKind.Object?string.Join("\n",doc.RootElement.EnumerateObject().Select(p=>p.Name+": "+p.Value.ToString())):json;
    }
    private async Task Edit(BibliotecaEntry entry)
    {
        var result=await _api.BibliotecaDetail(entry.Code,CancellationToken.None);if(!result.IsSuccess||result.Value is not {} detail){_message.Text=result.Error??"No se pudo abrir el ensayo.";return;}
        entry=detail.Entry;
        var planning=PlanningUi.Field("Nombre de Planificación",entry.PlanningName);var lab=PlanningUi.Field("Laboratorio",entry.Laboratory);var reason=PlanningUi.Field("Motivo y fuente del cambio",max:2000);
        var general=PlanningUi.Stack(Text(entry.TestName),planning,lab,Text("La publicación conserva la versión anterior. Para registros existentes use Actualizar JOB abiertos."),reason);
        if(CanEdit){general.Children.Add(PlanningUi.Button("Añadir CAS / alias verificado",()=>Alias()));general.Children.Add(PlanningUi.Button("Nueva versión de panel / decisión",()=>Panel(detail)));general.Children.Add(PlanningUi.Button("Regla de clasificación por contexto",()=>Rule(entry)));}
        var panels=PlanningUi.Stack();foreach(var group in detail.Observations.GroupBy(o=>string.Join(';',o.Cas.Select(c=>c.Cas).Order(StringComparer.Ordinal))))
        {
            var reports=group.Select(o=>BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).Count();
            panels.Children.Add(Text($"{reports} reportes independientes · {group.Count()} observaciones · Buyer {group.First().Context.Buyer} · {group.First().Context.TestMethod}"));
            foreach(var cas in group.First().Cas)panels.Children.Add(Text($"{cas.Cas} · {cas.Name} · observado; no confirma alcance"));
        }
        foreach(var decision in detail.Decisions)panels.Children.Add(Text($"Decisión: {decision.Decision} · {decision.Reason} · {decision.Method} · {decision.Matrix}"));
        foreach(var reference in detail.ReferencePanels??[])
        {panels.Children.Add(Text($"Referencia {reference.Code} · {reference.Context.Buyer} · {reference.Context.TestMethod} · sin aprobación técnica"));foreach(var cas in reference.Cas)panels.Children.Add(Text(cas.Cas+" · "+cas.Name));}
        var evidence=PlanningUi.Stack();foreach(var o in detail.Observations)evidence.Children.Add(Text($"{o.Context.ReportNo} · muestra {o.Context.LineId} · {o.Context.Matrix} · {o.SourceType} · cobertura {o.Coverage}\n{o.SourceRow}"));
        var casRows=PlanningUi.Stack();foreach(var cas in detail.Cas)casRows.Children.Add(Text($"{cas.Cas} · {cas.Name}\n{Fields(cas.Source)}"));
        var pivot=new Pivot();void Tab(string title,UIElement content)=>pivot.Items.Add(new PivotItem{Header=title,Content=Scroll(content)});
        Tab("General",general);Tab("Métodos",Text(string.Join("\n\n",detail.Methods.Select(Fields))));Tab("Analitos / CAS",casRows);Tab("Paneles y variantes",panels);Tab("Evidencia",evidence);Tab("Cambios",Text(string.Join("\n\n",detail.History.Select(Fields))));
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=entry.TestName,Content=pivot,CloseButtonText="Cerrar",PrimaryButtonText=CanEdit?"Publicar clasificación":"",DefaultButton=ContentDialogButton.Close,MinWidth=1000,MaxWidth=1200};dialog.Resources["ContentDialogMaxWidth"]=1200d;
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var saved=await _api.PublishBiblioteca(entry.Code,new(entry.Version,planning.Text,lab.Text,reason.Text),CancellationToken.None);_message.Text=saved.IsSuccess?"Nueva versión publicada. Los JOB existentes conservan su clasificación hasta el recálculo explícito.":saved.Error??"No se pudo publicar.";if(saved.IsSuccess)await Load();
    }
    private static string BaseReport(string report)=>System.Text.RegularExpressions.Regex.Replace(report,@"-REV\d+","",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private async Task Alias()
    {
        // Close the detail dialog before opening another modal in the same XamlRoot.
        var window=new BibliotecaEditorWindow(_api,"Alias verificado",null,CanEdit);PlanningUi.Track(window);window.Activate();await Task.CompletedTask;
    }
    private Task Panel(BibliotecaDetail detail){var window=new BibliotecaEditorWindow(_api,"Panel / decisión",detail.Entry,CanEdit);PlanningUi.Track(window);window.Activate();return Task.CompletedTask;}
    private Task Rule(BibliotecaEntry entry){var window=new BibliotecaEditorWindow(_api,"Regla de clasificación",entry,CanEdit);PlanningUi.Track(window);window.Activate();return Task.CompletedTask;}
    private async Task Import()
    {
        if(!_permissions().Contains(PlanningPermissions.Import,StringComparer.Ordinal)){_message.Text="Requiere permiso de importación.";return;}
        var path=await PlanningUi.PickFile(XamlRoot,extensions:[".zip",".csv",".xlsx"]);if(path is null)return;
        string? previewToken=null;
        if(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
        {
            if(!CanEdit){_message.Text="Publicar una clasificación requiere permiso de equivalencias.";return;}
            var previewResult=await _api.BibliotecaImportPreview(path,CancellationToken.None);if(!previewResult.IsSuccess||previewResult.Value is not {} preview){_message.Text=previewResult.Error??"No se pudieron comparar los archivos.";return;}
            var changes=new ListView{MaxHeight=480,ItemsSource=preview.Differences.Select(d=>$"{d.TestName}: {d.BeforeName??"Nuevo"} / {d.BeforeLaboratory} → {d.AfterName??"Retirado"} / {d.AfterLaboratory}").ToArray()};
            var review=new ContentDialog{XamlRoot=XamlRoot,Title=$"{preview.Names} nombres · {preview.Added} nuevos · {preview.Changed} cambios · {preview.Removed} retirados",Content=changes,PrimaryButtonText="Publicar versión revisada",CloseButtonText="Cancelar",MinWidth=1000};review.Resources["ContentDialogMaxWidth"]=1200d;if(await review.ShowAsync()!=ContentDialogResult.Primary)return;previewToken=preview.Token;
        }
        var kindValue="RESULTADO_AFIRM";
        if(previewToken is null)
        {
            var kind=new ComboBox{Header="Origen acreditado",ItemsSource=new[]{"RESULTADO_AFIRM","PARAMETROS_TIPS","CONFIRMACION_LAB","TEST_METHOD_DETAIL"},SelectedIndex=0};
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="Incorporar evidencia",Content=PlanningUi.Stack(Text(Path.GetFileName(path)),kind,Text("El lote se incorpora completo o se revierte. Las predicciones no se usan como entrenamiento.")),PrimaryButtonText="Incorporar",CloseButtonText="Cancelar"};if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;kindValue=(string)kind.SelectedItem;
        }
        var result=await _api.BibliotecaImport(path,kindValue,previewToken,CancellationToken.None);_message.Text=result.IsSuccess&&result.Value is{} r?$"Incorporados {r.Names} nombres y {r.Observations} observaciones; {r.Rejected} sin CAS entrenables o pendientes de revisión.":result.Error??"No se pudo importar.";if(result.IsSuccess)await Load();
    }
    private async Task Recalculate()
    {
        if(!CanEdit){_message.Text="Requiere permiso de equivalencias.";return;}
        var reason=PlanningUi.Field("Motivo de la actualización",max:2000);var reasonDialog=new ContentDialog{XamlRoot=XamlRoot,Title="Actualizar nombres de JOB abiertos",Content=PlanningUi.Stack(Text("Se revisarán todas las pruebas abiertas. Los JOB cerrados conservan su clasificación."),reason),PrimaryButtonText="Ver diferencias",CloseButtonText="Cancelar"};if(await reasonDialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var response=await _api.BibliotecaRecalculate(new(reason.Text),CancellationToken.None);if(!response.IsSuccess||response.Value is not{} preview){_message.Text=response.Error??"No se pudieron calcular diferencias.";return;}
        var rows=new ListView{MaxHeight=480,ItemsSource=preview.Differences.Select(d=>$"{d.After.Request.ReportNo} · {d.After.Request.TestName}: {d.BeforePlanningName??"Sin clasificar"} / {d.BeforeLaboratory} → {d.After.ResolvedPlanning?.PlanningName} / {d.After.ResolvedPlanning?.Laboratory}").Concat((preview.LegacyChanges??[]).Select(d=>$"{d.Job} · {d.TestName} → {d.After.ResolvedPlanning?.PlanningName} · {d.After.ResolvedPlanning?.Laboratory}")).ToArray()};
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=$"{preview.Changed} cambios · {preview.Unmatched} sin regla · {preview.ClosedSkipped} cerrados omitidos",Content=rows,PrimaryButtonText="Aplicar cambios revisados",CloseButtonText="Cancelar",MinWidth=1000};dialog.Resources["ContentDialogMaxWidth"]=1200d;if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var applied=await _api.BibliotecaRecalculate(new(reason.Text,true,preview.Hash),CancellationToken.None);_message.Text=applied.IsSuccess?"JOB abiertos actualizados. Antes y después conservados en auditoría.":applied.Error??"No se pudo aplicar. Revise nuevamente.";
    }
    private async Task Activation()
    {
        if(!_admin()){_message.Text="La activación requiere administración.";return;}var enabled=_current?.Enabled!=true;var reason=PlanningUi.Field("Motivo",max:2000);
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=enabled?"Activar Biblioteca":"Revertir al clasificador anterior",Content=reason,PrimaryButtonText="Aplicar",CloseButtonText="Cancelar"};if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var result=await _api.BibliotecaActivation(new(enabled,reason.Text),CancellationToken.None);_message.Text=result.IsSuccess?"Estado actualizado y auditado.":result.Error??"No se pudo cambiar.";if(result.IsSuccess)await Load();
    }
    private async Task Issues()
    {
        var page=1;var rows=new ListView{MaxHeight=480};var summary=Text("");Button previous=null!,next=null!;previous=PlanningUi.Button("Anterior",async()=>{if(page>1){page--;await Read();}});next=PlanningUi.Button("Siguiente",async()=>{page++;await Read();});
        async Task Read(){var response=await _api.BibliotecaIssues(_search.Text,page,CancellationToken.None);if(!response.IsSuccess||response.Value is not{} result){summary.Text=response.Error??"No se pudieron cargar los casos.";return;}rows.ItemsSource=result.Items.Select(i=>i.Source+" · "+i.Reason+"\n"+Fields(i.DetailJson)).ToArray();summary.Text=$"{result.Total:N0} casos · página {page} · filtro {_search.Text}";previous.IsEnabled=page>1;next.IsEnabled=(long)page*result.PageSize<result.Total;}
        await Read();var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="Evidencia y clasificación pendientes",Content=PlanningUi.Stack(summary,rows,PlanningUi.Row(previous,next)),CloseButtonText="Cerrar",MinWidth=1000};dialog.Resources["ContentDialogMaxWidth"]=1200d;await dialog.ShowAsync();
    }
}
