using System.Globalization;
using Lims.Contracts.Authentication;
using Lims.Contracts.Physical;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalProgrammingView:Grid,IDisposable
{
    private static readonly string[] Tabs=["General","Cut","Laundry","Prepare","Verify","Unconfigured"];
    private readonly IPhysicalPrintTransport? _worksheetTransport;
    private readonly PlanningApiClient _api;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Func<UserProfile?> _profile;
    private readonly PlanningSheetGrid _sheet=new(true,"Tabla de Programación Física",29,34,12){ShowHeaderFilters=false,ShowHeaderSort=false,RespectHandledEnter=true,OpenFromAnyCell=true,SingleCellContextSelection=true};
    private readonly TextBox _search=PlanningUi.Field("",max:200),_test=PlanningUi.Field("",max:200);
    private readonly TextBox _customerFilter=PlanningUi.Field("Cliente",max:200),_priorityFilter=PlanningUi.Field("Prioridad",max:200);
    private readonly TextBlock _status=PlanningUi.Text("Solo lectura",11),_user=PlanningUi.Text("",11),_role=PlanningUi.Text("",11),_reader=PlanningUi.Text("USB teclado en espera",11),_receipt=PlanningUi.Text("",12),_totalText=PlanningUi.Text("Consultando…",12),_pageText=PlanningUi.Text("",12);
    private readonly InfoBar _notice=new(){IsClosable=false,IsOpen=false};private readonly StackPanel _empty=PlanningUi.Stack(PlanningUi.Text("Consultando programación",18),PlanningUi.Text("",13,true));
    private readonly Dictionary<string,Button> _tabButtons=new(StringComparer.Ordinal);private Dictionary<string,int>? _counts;
    private readonly ComboBox _shift=new(){ItemsSource=new[]{"Diurno","Nocturno"},SelectedIndex=0,MinWidth=105};
    private readonly ProgressBar _progress=new(){Height=2,IsIndeterminate=true,Visibility=Visibility.Collapsed};
    private Button _previous=null!,_next=null!;private Border _header=null!;private MenuFlyout _actions=null!;
    private readonly List<Window> _windows=[];private List<PhysicalRow> _rows=[];
    private string _activeTab="General";private string? _actionMode;private int _page=1,_total;private double _layoutWidth;private bool _includeInactive,_loading,_trackingReady,_disposed,_tableOnly;
    private readonly DispatcherTimer _searchDelay=new(){Interval=TimeSpan.FromMilliseconds(350)};
    private CancellationTokenSource? _query;private readonly CancellationTokenSource _lifetime=new();
    public PhysicalProgrammingView(PlanningApiClient api,Func<IReadOnlyList<string>> permissions,Func<UserProfile?>? profile=null,IReportScanner? scanner=null,IPhysicalPrintTransport? worksheetTransport=null)
    {
        _api=api;_worksheetTransport=worksheetTransport;_permissions=permissions;_profile=profile??(()=>null);_serial=scanner??new ReportScanner();BuildLayout();ConfigureScanner();
        _sheet.Model.DisplayValue=(i,key)=>i<_rows.Count?Value(_rows[i],key):"";
        _sheet.RowTone=i=>i<_rows.Count?PhysicalWipPresentation.Tone(_rows[i],_activeTab):null;
        _sheet.CellForegroundResource=(i,key)=>key=="Priority"&&i<_rows.Count&&string.Equals(_rows[i].Priority?.Trim(),"VENCIDO",StringComparison.OrdinalIgnoreCase)?"LimsWarningBrush":null;
        _sheet.ProgressValue=i=>i<_rows.Count?PhysicalWipPresentation.Progress(_rows[i]):null;
        _sheet.ProgressColor=i=>i<_rows.Count?(_rows[i].States.GetValueOrDefault("Verify")=="Done"?"#249c65":_rows[i].States.GetValueOrDefault("Prepare")=="Done"?"#7960dc":_rows[i].States.GetValueOrDefault("Cut")=="Done"?"#ed971d":"#2496cf"):null;
        _sheet.OpenRequested+=OpenSelected;
        _sheet.CellMenu.Items.Clear();
        _openStation=new MenuFlyoutItem{Text="Abrir preparación"};_openStation.Click+=async(_,_)=>await OpenSelected();_sheet.CellMenu.Items.Add(_openStation);
        var copy=new MenuFlyoutItem{Text="Copiar selección"};copy.Click+=(_,_)=>{var data=new Windows.ApplicationModel.DataTransfer.DataPackage();data.SetText(_sheet.Model.Copy());Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);};_sheet.CellMenu.Items.Add(copy);
        _search.TextChanged+=(_,_)=>{_searchDelay.Stop();if(_visible&&!_disposed&&_actionMode!="Stickers")_searchDelay.Start();};
        _searchDelay.Tick+=async(_,_)=>{_searchDelay.Stop();_page=1;await Load();};
        _sheet.SizeChanged+=(_,e)=>{if(Math.Abs(e.NewSize.Width-_layoutWidth)>10){_layoutWidth=e.NewSize.Width;ConfigureColumns();}};
        _search.KeyDown+=async(_,e)=>{if(e.Key==VirtualKey.Enter&&PhysicalBarcode.StickerId(_search.Text) is null&&PhysicalBarcode.FormId(_search.Text) is null){e.Handled=true;_page=1;await Load();}};
        Loaded+=(_,_)=>{_visible=true;StartReader();UpdateCommands();};Unloaded+=(_,_)=>{_visible=false;StopReader();if(!_disposed)_query?.Cancel();};
        var f8=new KeyboardAccelerator{Key=VirtualKey.F8};f8.Invoked+=(_,e)=>{e.Handled=true;RestartReader();};KeyboardAccelerators.Add(f8);KeyboardAcceleratorPlacementMode=KeyboardAcceleratorPlacementMode.Hidden;
        ConfigureColumns();UpdateCommands();
    }
    private bool Has(string permission)=>_permissions().Contains(permission,StringComparer.Ordinal);
    private string? ScanMode=>_actionMode??(_activeTab is "General" or "Unconfigured"?null:_activeTab);
    private bool CanScan=>!_disposed&&_trackingReady&&ScanMode is {} mode&&Has(PhysicalPermissions.ForMode(mode));
    private async Task SelectTab(string tab)
    {
        if(tab==_activeTab)return;_activeTab=tab;_actionMode=null;_page=1;_keyboard.Clear();ConfigureColumns();UpdateCommands();await Load();FocusScanner();
    }
    public async Task Load()
    {
        if(_disposed)return;_searchDelay.Stop();_query?.Cancel();_query?.Dispose();_query=new();var ct=_query.Token;_loading=true;_progress.Visibility=Visibility.Visible;UpdateCommands();
        var query=$"programming?Page={_page}&PageSize=500&Tab={_activeTab}&Search={Uri.EscapeDataString(_search.Text)}&Test={Uri.EscapeDataString(_test.Text)}&Customer={Uri.EscapeDataString(_customerFilter.Text)}&Priority={Uri.EscapeDataString(_priorityFilter.Text)}&IncludeInactive={_includeInactive}";
        try
        {
            var result=await _api.Physical<PhysicalPage>(HttpMethod.Get,query,null,ct);if(ct.IsCancellationRequested)return;
            if(!result.IsSuccess||result.Value is not {} page)
            {_trackingReady=false;Notice("No se pudo cargar la programación",result.Error??"Vuelva a intentar la consulta.",InfoBarSeverity.Error);Empty("La consulta no se completó","Pulse Actualizar para volver a consultar.",_rows.Count==0);return;}
            _trackingReady=(page.Availability?.TrackingReady??true)&&page.Counts is not null;_counts=page.Counts?.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);_total=page.Total;_rows=page.Counts is null&&_activeTab!="General"?[]:page.Items.ToList();
            _sheet.Model.Rows.ReplaceWith(_rows.Select(ShellRow));_sheet.Paint();_notice.IsOpen=false;
            if(page.Counts is null)Notice("Servicio WIP pendiente de actualizar","Puede consultar General. Actualice la API para habilitar las pestañas, sus contadores y el escaneo integrado.",InfoBarSeverity.Warning);
            else if(!_trackingReady)Notice("Seguimiento pendiente de activar",page.Availability?.Message??"Puede consultar General. El registro de etapas requiere habilitación del servidor.",InfoBarSeverity.Warning);
            else if(page.Availability is {DocumentStorageConfigured:false})Notice("Reportes pendientes de configurar","El almacenamiento de reportes requiere configuración del servidor.",InfoBarSeverity.Informational);
            Empty("No hay pruebas para estos filtros","Revise el buscador o los filtros de la pestaña.",_rows.Count==0);UpdatePager();
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){ }
        finally{if(!ct.IsCancellationRequested){_loading=false;_progress.Visibility=Visibility.Collapsed;UpdateCommands();_ = Drain();}}
    }
    private void UpdatePager()
    {_totalText.Text=$"{(_total==0?0:(_page-1)*500+1):N0} a {Math.Min((_page-1)*500+_rows.Count,_total):N0} de {_total:N0} filas · 500 por página";_pageText.Text=$"Página {_page} de {Math.Max(1,(_total+499)/500)}";}
    private void Updated(PhysicalRow row)
    {
        var index=_rows.FindIndex(r=>r.ExecutionId==row.ExecutionId);
        if(index>=0)
        {
            var old=_rows[index];if(_counts is not null)foreach(var tab in Tabs)_counts[tab]=Math.Max(0,_counts.GetValueOrDefault(tab)+(PhysicalWipPresentation.Contains(row,tab)?1:0)-(PhysicalWipPresentation.Contains(old,tab)?1:0));
            _rows[index]=row;_sheet.Model.Rows[index]=ShellRow(row);
        }
        else if(_page==1&&PhysicalWipPresentation.Contains(row,_activeTab)&&MatchesSearch(row))
        {
            var position=_rows.FindIndex(r=>StringComparer.OrdinalIgnoreCase.Compare(r.Job.Trim(),row.Job.Trim())>0||string.Equals(r.Job.Trim(),row.Job.Trim(),StringComparison.OrdinalIgnoreCase)&&StringComparer.Ordinal.Compare(r.ExecutionId.ToString(),row.ExecutionId.ToString())>0);
            if(position<0)position=_rows.Count;
            _rows.Insert(position,row);_sheet.Model.Rows.Insert(position,ShellRow(row));if(_rows.Count>500){_rows.RemoveAt(500);_sheet.Model.Rows.RemoveAt(500);}
        }
        _sheet.Paint();Empty("","",_rows.Count==0);UpdateCommands();
    }
    private bool MatchesSearch(PhysicalRow row)=>string.Join(' ',row.DisplayJob,row.Test,row.Buyer,row.Vendor,row.Customer,row.Priority,row.Schedule).Contains(_search.Text.Trim(),StringComparison.OrdinalIgnoreCase)&&row.Test.Contains(_test.Text.Trim(),StringComparison.OrdinalIgnoreCase)&&(row.Customer??"").Contains(_customerFilter.Text.Trim(),StringComparison.OrdinalIgnoreCase)&&(row.Priority??"").Contains(_priorityFilter.Text.Trim(),StringComparison.OrdinalIgnoreCase);
    private void Notice(string title,string message,InfoBarSeverity severity){_notice.Title=title;_notice.Message=message;_notice.Severity=severity;_notice.IsOpen=true;}
    private void Empty(string title,string message,bool visible){((TextBlock)_empty.Children[0]).Text=title;((TextBlock)_empty.Children[1]).Text=message;_empty.Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
    private string Value(PhysicalRow row,string key)
    {
        var stamp=row.Stamps?.GetValueOrDefault(_activeTab);
        return key switch{
            "Job"=>row.DisplayJob,"Test"=>row.Test,"DueDate"=>row.DueDate?.ToString("dd/MM/yyyy",CultureInfo.InvariantCulture)??"—","Schedule"=>row.Schedule??"—","Priority"=>row.Priority??"—","Customer"=>row.Customer??"—","Buyer"=>row.Buyer??"—","Service"=>row.Service??"—",
            "Admin"=>row.OnHold?"ON HOLD":row.AdministrativeState??"—","Progress"=>PhysicalWipPresentation.ProgressLabel(row),"StationState"=>PhysicalStations.State(row.States.GetValueOrDefault(_activeTab)??"Unavailable"),
            "Actor"=>stamp?.ActorName??"—","Date"=>stamp?.At.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy",CultureInfo.InvariantCulture)??"—","Time"=>stamp?.At.ToOffset(TimeSpan.FromHours(-6)).ToString("HH:mm:ss",CultureInfo.InvariantCulture)??"—","Shift"=>stamp?.Shift??"—",
            _=>row.States.TryGetValue(key,out var state)?PhysicalStations.State(state):"—"};
    }
    private static PlanningRow ShellRow(PhysicalRow r)=>new(r.EpisodeId,r.ExecutionId,r.Job,r.InDate,r.DueDate,r.Test,r.Test,"PHYSICAL",r.Service,null,null,"",null,null,"Native",r.Buyer,r.Vendor,false);
    private Task OpenSelected()
    {
        var index=_sheet.Model.Active.Row;if(index<0||index>=_rows.Count)return Task.CompletedTask;
        var row=_rows[index];
        if(_activeTab=="Unconfigured")ConfigureRoute(row);
        else if(_activeTab=="Prepare"&&row.RunId is not null&&Has(PhysicalPermissions.Prepare))
            Notify(row.DisplayJob,"Preparación","Escanee el sticker de la muestra para abrir la preparación y elegir cuántas hojas necesita.",InfoBarSeverity.Informational);
        else if(_activeTab=="Verify"&&row.RunId is not null)OpenWork(row,false);
        return Task.CompletedTask;
    }
    private void OpenWorksheet(string code)
    {
        if(!Has(PhysicalPermissions.Stickers)){Notify(code,"Worksheet","Su usuario necesita permiso para generar e imprimir stickers físicos.",InfoBarSeverity.Warning);return;}
        _actionMode=null;if(_activeTab!="Cut")_ = SelectTab("Cut");
        Show("worksheet:"+code.Trim().ToUpperInvariant(),()=>new PhysicalWorksheetWindow(_api,code,_permissions,Track,()=>Load(),_worksheetTransport));
    }
    private void ConfigureRoute(PhysicalRow row)
    {
        if(!Has(PhysicalPermissions.Configure)){Notify(row.Job,row.Test,"Esta prueba requiere configurar su ruta. Solicite a un administrador las estaciones que corresponden.",InfoBarSeverity.Warning);return;}
        Show("route:"+row.Test,()=>new PhysicalRouteWindow(_api,row.Test,()=>Load()));
    }
    private void OpenPreparation(PhysicalRow row)=>Show("prepare:"+row.RunId,()=>new PhysicalPreparationWindow(_api,row,_permissions,Track));
    private void Show(string key,Func<Window> create)=>PlanningUi.ShowWindow("physical:"+key,create,Track);
    private void OpenWork(PhysicalRow row,bool create,Guid? formId=null)
    {
        PlanningUi.ShowWindow("physical:work:"+row.ExecutionId,()=>new PhysicalWorkWindow(_api,row,_permissions,Updated,create,formId),Track,
            window=>_ = ((PhysicalWorkWindow)window).Reopen(row,formId));
    }
    private void Track(Window window){_windows.Add(window);_keyboard.Clear();UpdateCommands();PlanningUi.Track(window);window.Closed+=(_,_)=>{_windows.Remove(window);if(!_disposed){UpdateCommands();if(_windows.Count==0)FocusScanner();}};PlanningUi.Activate(window);}
    public void Clear()
    {
        _searchDelay.Stop();_query?.Cancel();_trackingReady=false;_actions.Hide();_filterFlyout.Hide();_readerFlyout.Hide();StopReader();_queue.Clear();_failed=null;_notifications.ClearMessages();_rows.Clear();_sheet.Model.Rows.Clear();_counts=null;_total=0;
        foreach(var window in _windows.ToArray()){if(window is PhysicalWorkWindow editor)editor.ForceClose();else window.Close();}UpdateCommands();
    }
    public void Dispose(){if(_disposed)return;Clear();_disposed=true;_query?.Dispose();_query=null;_lifetime.Cancel();_lifetime.Dispose();_serial.Dispose();_notifications.Dispose();GC.SuppressFinalize(this);}
}
