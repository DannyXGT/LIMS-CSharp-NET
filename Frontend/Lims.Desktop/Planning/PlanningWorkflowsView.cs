using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

internal sealed class PlanningWorkflowsView : Grid,IDisposable
{
    private readonly PlanningApiClient _api;
    private readonly Func<Guid,Task> _dossier;
    private readonly Func<bool> _canEdit;
    private readonly ReportNativeTable<PlanningWorkflowCase> _table;
    private readonly TextBox _search=PlanningUi.Field("",max:500);
    private readonly ComboBox _state=new(){ItemsSource=new[]{"Abiertas","Finalizadas","Canceladas","Todo el historial"},SelectedIndex=0,MinWidth=160};
    private readonly TextBlock _message=PlanningUi.Text("",12,true),_pageText=PlanningUi.Text("",12,true),_detailTitle=PlanningUi.Text("Seleccione una prueba para ver su gestión",15),_detailText=PlanningUi.Text("",12,true);
    private readonly TextBlock[] _counts=PlanningWorkflowKinds.All.Select(_=>PlanningUi.Text("—",22)).ToArray();
    private readonly List<Button> _categories=[];
    private readonly Border _detail;
    private readonly Button _finish,_cancel,_open,_previous,_next;
    private readonly ProgressRing _busy=new(){Width=18,Height=18,Visibility=Visibility.Collapsed};
    private CancellationTokenSource _request=new();
    private PlanningWorkflowCase? _selected;
    private int _category,_page=1,_total;
    private bool _deciding,_disposed;
    public event Func<Task>? Changed;

    public PlanningWorkflowsView(PlanningApiClient api,Func<Guid,Task> dossier,Func<bool> canEdit)
    {
        _api=api;_dossier=dossier;_canEdit=canEdit;RowSpacing=12;
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})RowDefinitions.Add(new(){Height=height});
        var title=PlanningUi.Text("Gestiones de pruebas",25);title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;AutomationProperties.SetHeadingLevel(title,Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var captions=PlanningUi.Stack(title,PlanningUi.Text("Repeticiones y pruebas fuera de programación · seguimiento por ejecución",12,true));captions.Spacing=4;
        PlanningUi.Place(this,ConsultationVisuals.Surface(ConsultationVisuals.Split(captions,ConsultationVisuals.Action("Actualizar",LimsIconKind.Refresh,()=>Load()))),0);
        var categories=new Grid{ColumnSpacing=8};var tones=new[]{"#62B8FF","#B49BFF","#F0BF70","#5ACDBA","#F1A182"};
        for(var i=0;i<PlanningWorkflowKinds.All.Count;i++)
        {
            var index=i;categories.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            _counts[i].Foreground=PlanningSheetGrid.Color(tones[i]);var body=PlanningUi.Stack(_counts[i],PlanningUi.Text(PlanningWorkflowKinds.Label(PlanningWorkflowKinds.All[i]),12));body.Spacing=3;
            var button=PlanningUi.Button("",async()=>{_category=index;_page=1;await Load();});button.Content=body;button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Padding=new(12,10,12,10);button.CornerRadius=new(8);button.MinHeight=76;
            AutomationProperties.SetName(button,PlanningWorkflowKinds.Label(PlanningWorkflowKinds.All[i]));Grid.SetColumn(button,i);categories.Children.Add(button);_categories.Add(button);
        }
        PlanningUi.Place(this,categories,1);
        _search.Header=null;_search.PlaceholderText="Buscar JOB, prueba, laboratorio o proveedor…";_search.MinWidth=160;_search.Height=36;
        AutomationProperties.SetName(_search,"Buscar gestiones de pruebas");AutomationProperties.SetName(_state,"Estado de la gestión");_state.Style=(Style)Application.Current.Resources["LimsCompactComboBoxStyle"];
        var filters=new Grid{ColumnSpacing=8};filters.ColumnDefinitions.Add(new(){Width=GridLength.Auto});filters.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});filters.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        filters.Children.Add(_state);Grid.SetColumn(_search,1);filters.Children.Add(_search);var search=ConsultationVisuals.Action("Buscar",LimsIconKind.Search,async()=>{_page=1;await Load();},true);Grid.SetColumn(search,2);filters.Children.Add(search);
        _state.SelectionChanged+=async(_,_)=>{if(IsLoaded){_page=1;await Load();}};
        _search.KeyDown+=async(_,e)=>{if(e.Key==Windows.System.VirtualKey.Enter){e.Handled=true;_page=1;await Load();}};
        PlanningUi.Place(this,filters,2);
        _table=new("Listado de gestiones de pruebas",[("JOB",165),("Prueba",235),("Laboratorio",120),("Estado",105),("Nueva ejecución",150),("Destino / proveedor",180),("Solicitado por",160),("Fecha",155)],
            row=>[row.DisplayJob,row.Test,row.Laboratory??"Sin laboratorio",PlanningWorkflowKinds.StateLabel(row.State),row.GeneratedExecutionId is null?"No aplica":row.Complete?"Digitada":"Por digitar",row.Destination??"—",row.CreatedBy,LocalTime(row.CreatedAt)]);
        _table.SelectedChanged+=ShowDetail;PlanningUi.Place(this,_table,3);
        _open=ConsultationVisuals.Action("Abrir expediente",LimsIconKind.ViewDetail,()=>_selected is{} row?_dossier(row.EpisodeId):Task.CompletedTask);
        _finish=ConsultationVisuals.Action("Finalizar gestión",LimsIconKind.Check,()=>Decide("Resolved"),true);
        _cancel=ConsultationVisuals.Action("Cancelar solicitud",LimsIconKind.Cancel,()=>Decide("Cancelled"));
        var detailBody=PlanningUi.Stack(_detailTitle,_detailText,new ScrollViewer{Content=PlanningUi.Row(_open,_finish,_cancel),HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});detailBody.Spacing=7;
        _detail=ConsultationVisuals.Surface(detailBody,new(12));_detail.Visibility=Visibility.Collapsed;_detailText.MaxLines=3;_detailText.TextTrimming=TextTrimming.CharacterEllipsis;_detailText.IsTextSelectionEnabled=true;PlanningUi.Place(this,_detail,4);
        _previous=PlanningUi.Button("Anterior",async()=>{_page--;await Load();});_next=PlanningUi.Button("Siguiente",async()=>{_page++;await Load();});
        var footer=ConsultationVisuals.Split(PlanningUi.Row(_busy,_message),PlanningUi.Row(_pageText,_previous,_next));_pageText.VerticalAlignment=VerticalAlignment.Center;PlanningUi.Place(this,footer,5);
        Unloaded+=(_,_)=>_request.Cancel();
    }
    private static string LocalTime(DateTimeOffset value)=>value.ToOffset(TimeSpan.FromHours(-6)).ToString("yyyy-MM-dd HH:mm",System.Globalization.CultureInfo.InvariantCulture);
    public async Task Load()
    {
        if(_disposed||_deciding)return;_request.Cancel();_request.Dispose();_request=new();var ct=_request.Token;
        _busy.Visibility=Visibility.Visible;_busy.IsActive=true;_table.SetInteractionEnabled(false);_previous.IsEnabled=_next.IsEnabled=false;_selected=null;_detail.Visibility=Visibility.Collapsed;_message.Text="Consultando gestiones…";
        foreach(var (button,i) in _categories.Select((b,i)=>(b,i))){button.BorderBrush=PlanningSheetGrid.Color(i==_category?"#249CFF":"#2A465B");button.BorderThickness=new(i==_category?2:1);}
        try
        {
            var response=await _api.Workflows(new(PlanningWorkflowKinds.All[_category],_state.SelectedIndex switch{1=>"Resolved",2=>"Cancelled",3=>"All",_=>"Open"},_search.Text,_page),ct);if(ct.IsCancellationRequested)return;
            if(!response.IsSuccess||response.Value is not{} data){_table.SetItems(null);_total=0;foreach(var count in _counts)count.Text="—";_message.Text=response.StatusCode==404?"El servidor aún no dispone de Gestiones de pruebas. Solicite actualizar la API y su migración de Planificación.":response.Error??"No se pudieron consultar las gestiones.";_pageText.Text="Consulta sin completar";return;}
            if(data.Total>0&&(_page-1)*100>=data.Total){_page=(data.Total+99)/100;await Load();return;}
            _total=data.Total;_table.SetItems(data.Items);foreach(var (kind,i) in PlanningWorkflowKinds.All.Select((k,i)=>(k,i)))_counts[i].Text=(data.Counts.SingleOrDefault(c=>c.Kind==kind)?.Open??0).ToString("N0",System.Globalization.CultureInfo.CurrentCulture);
            _message.Text=data.Total==0?"No hay pruebas en esta bandeja con los filtros elegidos.":$"{data.Total:N0} {(data.Total==1?"prueba":"pruebas")} · Los contadores muestran gestiones abiertas en todas las bandejas.";
            _pageText.Text=$"Página {_page:N0} de {Math.Max(1,(_total+99)/100):N0}";
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        finally{if(!ct.IsCancellationRequested){_busy.IsActive=false;_busy.Visibility=Visibility.Collapsed;_table.SetInteractionEnabled(true);_previous.IsEnabled=_page>1;_next.IsEnabled=_page*100<_total;}}
    }
    private void ShowDetail(PlanningWorkflowCase row)
    {
        _selected=row;_detail.Visibility=Visibility.Visible;_detailTitle.Text=row.DisplayJob+" · "+row.Test+" · "+PlanningWorkflowKinds.Label(row.Kind);
        _detailText.Text=$"Solicitado por {row.CreatedBy} · {LocalTime(row.CreatedAt)}\nMotivo: {row.Reason}"+(row.Destination is{} destination?$" · Destino: {destination}":"")+(row.Resolution is{} resolution?$"\nCierre: {resolution} · {row.ResolvedBy} · {LocalTime(row.ResolvedAt!.Value)}":"");
        ToolTipService.SetToolTip(_detailTitle,$"Ejecución original: {row.ExecutionId}"+(row.GeneratedExecutionId is{} generated?$"\nNueva ejecución: {generated}":""));
        ToolTipService.SetToolTip(_detailText,_detailText.Text);
        _finish.Visibility=_cancel.Visibility=_canEdit()&&row.State=="Open"?Visibility.Visible:Visibility.Collapsed;
        _finish.IsEnabled=row.GeneratedExecutionId is null||row.Complete;
        _finish.Content=PlanningUi.Text(row.GeneratedExecutionId is null?"Retomar programación":"Finalizar gestión",13);
        AutomationProperties.SetName(_finish,row.GeneratedExecutionId is null?"Retomar programación":"Finalizar gestión");ToolTipService.SetToolTip(_finish,AutomationProperties.GetName(_finish));
        _cancel.IsEnabled=row.GeneratedExecutionId is null||!row.Complete;
    }
    private async Task Decide(string state)
    {
        if(_deciding||!_canEdit()||_selected is not{} row||row.State!="Open")return;_deciding=true;
        var reason=PlanningUi.Field("Motivo obligatorio",max:1000);reason.AcceptsReturn=true;reason.Height=75;
        var error=new InfoBar{Severity=InfoBarSeverity.Error,IsOpen=false,IsClosable=false};
        var message=state=="Cancelled"?"Se cancelará esta solicitud. Una nueva ejecución solo puede cancelarse si aún no tiene digitación ni gestiones posteriores.":row.GeneratedExecutionId is null?"La prueba volverá a estar disponible para programación, de acuerdo con sus demás condiciones.":"Se finalizará el seguimiento de la nueva ejecución. La original conservará su historial.";
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=(state=="Cancelled"?"Cancelar solicitud":"Finalizar gestión")+" · "+row.DisplayJob,Content=PlanningUi.Stack(PlanningUi.Text(row.Test,14),PlanningUi.Text(message,13,true),reason,error),PrimaryButtonText="Confirmar",CloseButtonText="Volver",DefaultButton=ContentDialogButton.Close,IsPrimaryButtonEnabled=false};
        reason.TextChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(reason.Text);
        Guid requestId=Guid.Empty;string? lastReason=null;bool saved=false,saving=false;
        dialog.Closing+=(_,args)=>{if(saving)args.Cancel=true;};
        dialog.PrimaryButtonClick+=async(_,args)=>
        {
            var deferral=args.GetDeferral();args.Cancel=true;saving=true;dialog.IsPrimaryButtonEnabled=false;reason.IsEnabled=false;
            try
            {
                if(lastReason!=reason.Text){lastReason=reason.Text;requestId=Guid.NewGuid();}
                var response=await _api.DecideWorkflow(row.Id,new(requestId,row.Version,state,reason.Text),CancellationToken.None);
                if(response.IsSuccess){saved=true;args.Cancel=false;}else{error.Message=response.Error??"No se confirmó el cambio. Conserve el motivo y reintente.";error.IsOpen=true;}
            }
            finally{saving=false;reason.IsEnabled=true;dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(reason.Text);deferral.Complete();}
        };
        try{await dialog.ShowAsync();}finally{_deciding=false;}
        if(saved){await Load();if(Changed is{} changed)await changed();}
    }
    public void Clear(){_request.Cancel();_table.SetItems(null);_selected=null;_detail.Visibility=Visibility.Collapsed;_message.Text="";foreach(var text in _counts)text.Text="—";}
    public void Dispose(){if(_disposed)return;_disposed=true;Clear();_request.Dispose();}
}
