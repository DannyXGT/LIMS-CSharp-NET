using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Text;

namespace Lims.Desktop.Planning;

public sealed partial class BibliotecaView : Grid
{
    private readonly PlanningApiClient _api;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Func<bool> _admin;
    private readonly AutoSuggestBox _search=new(){PlaceholderText="Buscar ensayo, método, CAS o alias",QueryIcon=new SymbolIcon(Symbol.Find),MinWidth=240,MaxWidth=640,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _size=new(){ItemsSource=new[]{50,100,250,500},SelectedIndex=1,Width=88};
    private readonly ListView _rows=new(){SelectionMode=ListViewSelectionMode.Single,IsItemClickEnabled=true};
    private readonly TextBlock _message=PlanningUi.Text("",13,true);private readonly TextBlock _count=PlanningUi.Text("",13);
    private readonly InfoBar _feedback=new(){IsOpen=false,IsClosable=true};
    private readonly TextBlock _stateTitle=Label("Consultando Biblioteca",15,true),_stateDescription=Label("Verificando la versión publicada y su estado operativo.",12),_version=Label("",12),_range=Label("",12);
    private readonly StatusBadge _badge=new(){Text="Consultando",Tone="Neutral"};
    private readonly ProgressBar _progress=new(){IsIndeterminate=true,Height=2,Visibility=Visibility.Collapsed};
    private readonly ContentControl _body=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly Button _previous,_next,_publish,_activate;
    private readonly MenuFlyoutItem _massItem,_activationItem;
    private readonly Grid _catalog,_tableBody;
    private readonly StackPanel _noResults;
    private Border? _catalogHost;
    private int _page=1;private bool _busy,_loadFailed,_importing;private BibliotecaPage? _current;
    private bool CanEdit=>_admin()||_permissions().Contains(PlanningPermissions.Equivalences,StringComparer.Ordinal);
    private bool CanImport=>_admin()||_permissions().Contains(PlanningPermissions.Import,StringComparer.Ordinal);
    public BibliotecaView(PlanningApiClient api,Func<IReadOnlyList<string>> permissions,Func<bool> admin)
    {
        _api=api;_permissions=permissions;_admin=admin;Padding=new Thickness(24,16,24,16);RowSpacing=12;
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star)})RowDefinitions.Add(new(){Height=height});
        var title=PlanningUi.Stack(Eyebrow("PLANIFICACIÓN  /  CATÁLOGO DE ENSAYOS"),Label("Biblioteca Maestra",28,true),Label("Nombres operativos, métodos y evidencia química en un solo lugar.",13));title.Spacing=5;
        _publish=Action("Cargar Biblioteca",LimsIconKind.Import,ImportCatalog,true);_publish.IsEnabled=CanImport&&CanEdit;
        var more=new MenuFlyout();MenuFlyoutItem Item(string text,LimsIconKind icon,Func<Task> action,bool enabled=true){var item=new MenuFlyoutItem{Text=text,Icon=new FontIcon{Glyph=icon switch{LimsIconKind.Import=>"\uE8B5",LimsIconKind.ReviewQueue=>"\uE9D9",LimsIconKind.Scheduling=>"\uE787",LimsIconKind.Check=>"\uE73E",_=>"\uE712"}},IsEnabled=enabled};item.Click+=async(_,_)=>await Run(action);more.Items.Add(item);return item;}
        Item("Importar históricos AFIRM / TIPS",LimsIconKind.Import,ImportHistory,CanImport);Item("Casos para revisión",LimsIconKind.ReviewQueue,Issues);more.Items.Add(new MenuFlyoutSeparator());
        _massItem=Item("Actualizar JOB abiertos",LimsIconKind.Scheduling,Recalculate,false);_activationItem=Item("Activar Biblioteca",LimsIconKind.Check,Activation,false);
        var moreButton=new DropDownButton{Content="Administrar",Flyout=more,VerticalAlignment=VerticalAlignment.Center,Style=(Style)Application.Current.Resources["LimsSecondaryButtonStyle"]};
        var refresh=Action("Actualizar",LimsIconKind.Refresh,Load);var actions=PlanningUi.Row(refresh,moreButton,_publish);actions.Spacing=8;actions.VerticalAlignment=VerticalAlignment.Center;
        var header=PlanningUi.Split(title,actions);PlanningUi.Place(this,header,0);
        var state=Columns(new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto);state.ColumnSpacing=18;state.Padding=new Thickness(18,10,18,10);
        var stateCopy=PlanningUi.Stack(_stateTitle,_stateDescription);stateCopy.Spacing=4;var stateVersion=PlanningUi.Stack(_badge,_version);stateVersion.Spacing=4;
        Put(state,stateCopy,0);Put(state,stateVersion,1);_activate=Action("Activar Biblioteca",LimsIconKind.Check,Activation,true);_activate.Visibility=Visibility.Collapsed;Put(state,_activate,2);
        PlanningUi.Place(this,Card(state),1);
        _feedback.Content=_message;_message.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>{if(_message.Text.Length>0)_feedback.IsOpen=true;});PlanningUi.Place(this,_feedback,2);
        _catalog=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);_catalog.RowSpacing=0;
        var tableTitle=PlanningUi.Split(Label("Catálogo de ensayos",16,true),Label("12 columnas · Desliza para ver más · Selecciona un ensayo para editar",12));tableTitle.Padding=new Thickness(20,12,20,12);PlanningUi.Place(_catalog,tableTitle,0);
        var filters=Columns(new(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto);filters.ColumnSpacing=10;filters.Padding=new Thickness(20,0,20,14);Put(filters,_search,0);var pageSize=PlanningUi.Row(Label("Filas",12),_size);pageSize.VerticalAlignment=VerticalAlignment.Center;Put(filters,pageSize,1);Put(filters,Action("Buscar",LimsIconKind.Search,Search),2);PlanningUi.Place(_catalog,filters,1);
        var columns=TableColumns();columns.Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush");columns.BorderBrush=PlanningUi.Brush("LimsBorderBrush");columns.BorderThickness=new Thickness(0,1,0,1);columns.Padding=new Thickness(20,10,24,10);
        var labels=new[]{"CÓDIGO","ENSAYO TIPS","PLANIFICACIÓN","LABORATORIO","MÉTODOS / EDICIONES","ANALITOS / CAS INDIVIDUALES","ESTADO DE EVIDENCIA","FUENTES / REPORTES","OBSERVACIONES","VALIDACIÓN TÉCNICA","PERFILES OBSERVADOS","VERSIÓN"};for(var i=0;i<labels.Length;i++)Put(columns,Eyebrow(labels[i]),i);
        _rows.HorizontalContentAlignment=HorizontalAlignment.Stretch;ScrollViewer.SetHorizontalScrollBarVisibility(_rows,ScrollBarVisibility.Disabled);
        var itemStyle=new Style(typeof(ListViewItem));itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));itemStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,48d));_rows.ItemContainerStyle=itemStyle;
        _tableBody=new Grid();_tableBody.Children.Add(_rows);_noResults=Empty("Sin coincidencias","Prueba con otro nombre, método o CAS.",Action("Limpiar búsqueda",LimsIconKind.ClearFilters,async()=>{_search.Text="";await Search();}));_noResults.Visibility=Visibility.Collapsed;_tableBody.Children.Add(_noResults);
        var sheet=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));sheet.RowSpacing=0;sheet.Width=CatalogueWidths.Sum()+14*(CatalogueWidths.Length-1)+44;PlanningUi.Place(sheet,columns,0);PlanningUi.Place(sheet,_tableBody,1);
        var tableScroll=new ScrollViewer{Content=sheet,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Enabled,VerticalScrollMode=ScrollMode.Disabled};AutomationProperties.SetName(tableScroll,"Columnas del catálogo de Biblioteca");PlanningUi.Place(_catalog,tableScroll,2);Grid.SetRowSpan(tableScroll,2);
        _previous=Action("Anterior",LimsIconKind.ChevronLeft,async()=>{if(_page>1){_page--;await Load();}});_next=Action("Siguiente",LimsIconKind.ChevronRight,async()=>{if(_current is{} c&&(long)_page*c.PageSize<c.Total){_page++;await Load();}});
        var footer=PlanningUi.Split(_range,PlanningUi.Row(_previous,_count,_next));footer.Padding=new Thickness(20,10,20,10);footer.BorderBrush=PlanningUi.Brush("LimsBorderBrush");footer.BorderThickness=new Thickness(0,1,0,0);_count.VerticalAlignment=VerticalAlignment.Center;_range.VerticalAlignment=VerticalAlignment.Center;PlanningUi.Place(_catalog,footer,4);
        var content=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));content.RowSpacing=0;PlanningUi.Place(content,_progress,0);PlanningUi.Place(content,_body,1);PlanningUi.Place(this,content,3);
        _body.Content=Card(Empty("Conectando con la Biblioteca","Consultando la versión publicada…"));
        _rows.ItemClick+=async(_,e)=>{if(e.ClickedItem is ListViewItem{Tag:BibliotecaEntry entry})await Edit(entry);};
        _search.QuerySubmitted+=async(_,_)=>await Search();_size.SelectionChanged+=async(_,_)=>{if(_current is not null)await Search();};
        AutomationProperties.SetName(_search,"Buscar en Biblioteca Maestra");AutomationProperties.SetName(_size,"Ensayos por página");
    }
    private Task Search(){_page=1;return Load();}
    public async Task Load()
    {
        if(_busy)return;_busy=true;_progress.Visibility=Visibility.Visible;UpdateCommands();
        try
        {
            var response=await _api.Biblioteca(_search.Text,_page,(int)_size.SelectedItem,CancellationToken.None);
            if(!response.IsSuccess||response.Value is not {} page)
            {
                _loadFailed=true;if(_current is{} previous)_page=previous.Page;
                _feedback.Severity=InfoBarSeverity.Error;_feedback.Title=_current is null?"No se pudo consultar la Biblioteca":"No se pudo actualizar; se conserva la consulta anterior";
                _message.Text=(response.Error??"Revisa la conexión y vuelve a intentar.")+(response.CorrelationId is{} id?" · Referencia: "+id:"");_feedback.IsOpen=true;
                if(_current is null){_stateTitle.Text="Consulta no disponible";_stateDescription.Text="No se pudo verificar la versión instalada.";_badge.Text="No disponible";_badge.Tone="Danger";_body.Content=Card(Empty("No pudimos cargar la Biblioteca","Reintenta la consulta. El detalle del error está en el aviso superior.",Action("Reintentar",LimsIconKind.Refresh,Load,true)));}return;
            }
            _loadFailed=false;_current=page;_rows.Items.Clear();
            if(_feedback.Severity==InfoBarSeverity.Error){_message.Text="";_feedback.IsOpen=false;_feedback.Title="";}
            if(page.Version==0)
            {
                _stateTitle.Text="Biblioteca pendiente de publicación";_stateDescription.Text="La estructura está instalada. Aún no hay un catálogo publicado en esta base.";_badge.Text="Sin catálogo";_badge.Tone="Warning";_version.Text="";_publish.Content=ButtonContent("Cargar Biblioteca",LimsIconKind.Import);AutomationProperties.SetName(_publish,"Cargar Biblioteca");_body.Content=Setup();return;
            }
            _stateTitle.Text=page.Enabled?"Biblioteca en uso":"Catálogo publicado · pendiente de activación";_stateDescription.Text=page.Enabled?"Planificación y Report List utilizan esta versión. Los cambios en JOB abiertos se revisan antes de aplicar.":"El catálogo está disponible para consultar. Actívalo para utilizar su clasificación en Planificación y Report List.";
            _badge.Text=page.Enabled?"Activa":"Inactiva";_badge.Tone=page.Enabled?"Success":"Warning";_version.Text=$"Versión {page.Version}";_publish.Content=ButtonContent("Publicar catálogo",LimsIconKind.Import);AutomationProperties.SetName(_publish,"Publicar catálogo");
            foreach(var entry in page.Items)
            {
                var row=TableColumns();row.Padding=new Thickness(20,9,24,9);row.BorderBrush=PlanningUi.Brush("LimsBorderBrush");row.BorderThickness=new Thickness(0,0,0,1);
                Put(row,Cell(entry.Code,12),0);Put(row,Cell(entry.TestName,13,true),1);Put(row,Cell(entry.PlanningName,13),2);Put(row,new StatusBadge{Text=entry.Laboratory,Tone="Neutral",HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center},3);
                AddCatalogueCells(row,entry);
                _rows.Items.Add(new ListViewItem{Content=row,Tag=entry,HorizontalContentAlignment=HorizontalAlignment.Stretch});
            }
            _noResults.Visibility=page.Items.Count==0?Visibility.Visible:Visibility.Collapsed;_rows.Visibility=page.Items.Count==0?Visibility.Collapsed:Visibility.Visible;
            _count.Text=$"{page.Page} / {Math.Max(1,(long)Math.Ceiling((decimal)page.Total/page.PageSize))}";var start=page.Items.Count==0?0:(long)(page.Page-1)*page.PageSize+1;_range.Text=$"{start:N0}–{start+Math.Max(0,page.Items.Count-1):N0} de {page.Total:N0} ensayos";
            _body.Content=_catalogHost??=Card(_catalog);
        }
        finally{_busy=false;_progress.Visibility=_importing?Visibility.Visible:Visibility.Collapsed;UpdateCommands();}
    }
    private void UpdateCommands(){var ready=!_busy&&!_loadFailed&&!_importing;_publish.IsEnabled=ready&&CanImport&&CanEdit;_previous.IsEnabled=ready&&_page>1;_next.IsEnabled=ready&&_current is{} p&&(long)_page*p.PageSize<p.Total;_massItem.IsEnabled=ready&&CanEdit&&_current?.Enabled==true;_activationItem.IsEnabled=ready&&_admin()&&_current?.Version>0;_activationItem.Text=_current?.Enabled==true?"Desactivar Biblioteca":"Activar Biblioteca";_activate.Visibility=_current is{Version:>0,Enabled:false}?Visibility.Visible:Visibility.Collapsed;_activate.IsEnabled=ready&&_admin();}
    private async Task Run(Func<Task> action){try{await action();}catch(OperationCanceledException){}catch(Exception e)when(e is IOException or InvalidOperationException){_feedback.Severity=InfoBarSeverity.Error;_message.Text=e.Message;}}
    private Task ImportCatalog()=>ImportFile(true);
    private Task ImportHistory()=>ImportFile(false);
    private static ScrollViewer Scroll(UIElement content)=>new(){Content=content,MaxHeight=580,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
    private static TextBlock Text(string text){var block=PlanningUi.Text(text,13,true);block.IsTextSelectionEnabled=true;return block;}
    private static string Fields(string json)
    {
        using var doc=JsonDocument.Parse(json);return doc.RootElement.ValueKind==JsonValueKind.Object?string.Join("\n",doc.RootElement.EnumerateObject().Select(p=>p.Name+": "+p.Value.ToString())):json;
    }
    private Task Edit(BibliotecaEntry entry)=>EditDetail(entry);
    private static string BaseReport(string report)=>System.Text.RegularExpressions.Regex.Replace(report,@"-REV\d+","",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private async Task Alias()
    {
        // Close the detail dialog before opening another modal in the same XamlRoot.
        PlanningUi.ShowWindow("library:alias",()=>new BibliotecaEditorWindow(_api,"Alias verificado",null,CanEdit));await Task.CompletedTask;
    }
    private Task Panel(BibliotecaDetail detail){PlanningUi.ShowWindow("library:panel:"+detail.Entry.Code,()=>new BibliotecaEditorWindow(_api,"Panel / decisión",detail.Entry,CanEdit));return Task.CompletedTask;}
    private Task Rule(BibliotecaEntry entry){PlanningUi.ShowWindow("library:rule:"+entry.Code,()=>new BibliotecaEditorWindow(_api,"Regla de clasificación",entry,CanEdit));return Task.CompletedTask;}
    private async Task ImportFile(bool catalogue)
    {
        if(!CanImport){_message.Text="Requiere permiso de importación.";return;}
        var path=await PlanningUi.PickFile(XamlRoot,extensions:catalogue?[".zip"]:[".csv",".xlsx"]);if(path is null)return;
        await ImportPath(path);
    }
    private void ImportNotice(string title,string message,InfoBarSeverity severity=InfoBarSeverity.Informational)
    {_feedback.Title=title;_feedback.Severity=severity;_message.Text=message;_feedback.IsOpen=true;}
    private async Task ImportPath(string path)
    {
        if(_importing)return;if(!CanImport){ImportNotice("Carga no autorizada","Requiere permiso de importación.",InfoBarSeverity.Error);return;}
        _importing=true;_progress.Visibility=Visibility.Visible;UpdateCommands();
        try
        {
        ImportNotice("Revisando archivo",Path.GetFileName(path));
        string? previewToken=null;
        if(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
        {
            if(!CanEdit){_message.Text="Publicar una clasificación requiere permiso de equivalencias.";return;}
            var previewResult=await _api.BibliotecaImportPreview(path,CancellationToken.None);if(!previewResult.IsSuccess||previewResult.Value is not {} preview){ImportNotice("No se pudo revisar el ZIP",previewResult.Error??"No se pudieron comparar los archivos.",InfoBarSeverity.Error);return;}
            var changes=new ListView{MaxHeight=480,ItemsSource=preview.Differences.Select(d=>$"{d.TestName}: {d.BeforeName??"Nuevo"} / {d.BeforeLaboratory} → {d.AfterName??"Retirado"} / {d.AfterLaboratory}").ToArray()};
            var review=new ContentDialog{XamlRoot=XamlRoot,Title="Revisar publicación de Biblioteca",Content=PlanningUi.Stack(Label(Path.GetFileName(path),14,true),Text($"{preview.Names:N0} nombres · {preview.Added:N0} nuevos · {preview.Changed:N0} cambios · {preview.Removed:N0} retirados"),Text("Se cargarán nombres, métodos, analitos y paneles en una sola transacción. La publicación conserva los JOB existentes; su actualización se revisa por separado."),changes),PrimaryButtonText="Publicar versión revisada",CloseButtonText="Cancelar",MinWidth=1000};review.Resources["ContentDialogMaxWidth"]=1200d;ThemeDialog(review);if(await review.ShowAsync()!=ContentDialogResult.Primary){_feedback.IsOpen=false;return;}previewToken=preview.Token;
        }
        var kindValue="RESULTADO_AFIRM";
        if(previewToken is null)
        {
            var kind=new ComboBox{Header="Origen acreditado",ItemsSource=new[]{"RESULTADO_AFIRM","PARAMETROS_TIPS","CONFIRMACION_LAB","TEST_METHOD_DETAIL"},SelectedIndex=0};
            var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="Incorporar evidencia",Content=PlanningUi.Stack(Text(Path.GetFileName(path)),kind,Text("El lote se incorpora completo o se revierte. Las predicciones no se usan como entrenamiento.")),PrimaryButtonText="Incorporar",CloseButtonText="Cancelar"};ThemeDialog(dialog);if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;kindValue=(string)kind.SelectedItem;
        }
        ImportNotice("Publicando archivo",$"{Path.GetFileName(path)} · Espera a que termine la carga.");
        var result=await _api.BibliotecaImport(path,kindValue,previewToken,CancellationToken.None);
        if(result.IsSuccess&&result.Value is{} r)
        {
            _search.Text="";_page=1;await Load();
            if(!_loadFailed)ImportNotice(r.AlreadyImported?"El archivo ya estaba incorporado":"Carga completada",previewToken is null?$"{r.Observations:N0} observaciones nuevas · {r.Rejected:N0} registros para revisión.":$"Versión {r.Version} · {r.Names:N0} nombres · {r.Methods:N0} métodos · {r.Analytes:N0} analitos · {r.Panels:N0} paneles."+(_current?.Enabled==true?" La clasificación está activa.":" Activa la Biblioteca para usarla en Planificación y Report List."),InfoBarSeverity.Success);
        }
        else ImportNotice("No se pudo publicar",(result.Error??"No se pudo importar.")+(result.CorrelationId is{} id?" · Referencia: "+id:""),InfoBarSeverity.Error);
        }
        finally{_importing=false;_progress.Visibility=Visibility.Collapsed;UpdateCommands();}
    }
    private async Task Recalculate()
    {
        if(!CanEdit){_message.Text="Requiere permiso de equivalencias.";return;}
        var reason=PlanningUi.Field("Motivo de la actualización",max:2000);var reasonDialog=new ContentDialog{XamlRoot=XamlRoot,Title="Actualizar nombres de JOB abiertos",Content=PlanningUi.Stack(Text("Se revisarán todas las pruebas abiertas. Los JOB cerrados conservan su clasificación."),reason),PrimaryButtonText="Ver diferencias",CloseButtonText="Cancelar"};ThemeDialog(reasonDialog);if(await reasonDialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var response=await _api.BibliotecaRecalculate(new(reason.Text),CancellationToken.None);if(!response.IsSuccess||response.Value is not{} preview){_message.Text=response.Error??"No se pudieron calcular diferencias.";return;}
        var rows=new ListView{MaxHeight=480,ItemsSource=preview.Differences.Select(d=>$"{d.After.Request.ReportNo} · {d.After.Request.TestName}: {d.BeforePlanningName??"Sin clasificar"} / {d.BeforeLaboratory} → {d.After.ResolvedPlanning?.PlanningName} / {d.After.ResolvedPlanning?.Laboratory}").Concat((preview.LegacyChanges??[]).Select(d=>$"{d.Job} · {d.TestName} → {d.After.ResolvedPlanning?.PlanningName} · {d.After.ResolvedPlanning?.Laboratory}")).ToArray()};
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=$"{preview.Changed} cambios · {preview.Unmatched} sin regla · {preview.ClosedSkipped} cerrados omitidos",Content=rows,PrimaryButtonText="Aplicar cambios revisados",CloseButtonText="Cancelar",MinWidth=1000};dialog.Resources["ContentDialogMaxWidth"]=1200d;ThemeDialog(dialog);if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var applied=await _api.BibliotecaRecalculate(new(reason.Text,true,preview.Hash),CancellationToken.None);_message.Text=applied.IsSuccess?"JOB abiertos actualizados. Antes y después conservados en auditoría.":applied.Error??"No se pudo aplicar. Revise nuevamente.";
    }
    private async Task Activation()
    {
        if(!_admin()){_message.Text="La activación requiere administración.";return;}var enabled=_current?.Enabled!=true;var reason=PlanningUi.Field("Motivo",max:2000);
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=enabled?"Activar Biblioteca":"Revertir al clasificador anterior",Content=reason,PrimaryButtonText="Aplicar",CloseButtonText="Cancelar"};ThemeDialog(dialog);if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var result=await _api.BibliotecaActivation(new(enabled,reason.Text),CancellationToken.None);_message.Text=result.IsSuccess?"Estado actualizado y auditado.":result.Error??"No se pudo cambiar.";if(result.IsSuccess)await Load();
    }
    private async Task Issues()
    {
        var page=1;var rows=new ListView{MaxHeight=480};var summary=Text("");Button previous=null!,next=null!;previous=PlanningUi.Button("Anterior",async()=>{if(page>1){page--;await Read();}});next=PlanningUi.Button("Siguiente",async()=>{page++;await Read();});
        async Task Read(){var response=await _api.BibliotecaIssues(_search.Text,page,CancellationToken.None);if(!response.IsSuccess||response.Value is not{} result){summary.Text=response.Error??"No se pudieron cargar los casos.";return;}rows.ItemsSource=result.Items.Select(i=>i.Source+" · "+i.Reason+"\n"+Fields(i.DetailJson)).ToArray();summary.Text=$"{result.Total:N0} casos · página {page} · filtro {_search.Text}";previous.IsEnabled=page>1;next.IsEnabled=(long)page*result.PageSize<result.Total;}
        await Read();var dialog=new ContentDialog{XamlRoot=XamlRoot,Title="Evidencia y clasificación pendientes",Content=PlanningUi.Stack(summary,rows,PlanningUi.Row(previous,next)),CloseButtonText="Cerrar",MinWidth=1000};dialog.Resources["ContentDialogMaxWidth"]=1200d;ThemeDialog(dialog);await dialog.ShowAsync();
    }
}
