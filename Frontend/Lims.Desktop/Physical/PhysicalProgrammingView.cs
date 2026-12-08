using System.Globalization;
using Lims.Contracts.Physical;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Lims.Desktop.Physical;

public sealed class PhysicalProgrammingView:Grid,IDisposable
{
    private static readonly string[] StationPlaceholder=["Todas las estaciones"];
    private readonly PlanningApiClient _api;private readonly Func<IReadOnlyList<string>> _permissions;
    private readonly PlanningSheetGrid _sheet=new(true,"Tabla de Programación Física"){ShowHeaderFilters=false,ShowHeaderSort=false};
    private readonly TextBox _search=PlanningUi.Field("Buscar en toda la programación",max:200),_test=PlanningUi.Field("Prueba",max:200);
    private readonly ComboBox _station=new(){Header="Pendiente en",MinWidth=170};
    private readonly CheckBox _history=new(){Content="Incluir retirados / retenidos",VerticalAlignment=VerticalAlignment.Bottom};
    private readonly TextBlock _message=PlanningUi.Text("",12,true);private readonly List<Window> _windows=[];
    private List<PhysicalRow> _rows=[];private int _page=1,_total;private CancellationTokenSource? _query;
    public PhysicalProgrammingView(PlanningApiClient api,Func<IReadOnlyList<string>> permissions)
    {
        _api=api;_permissions=permissions;RowSpacing=8;Padding=new Thickness(16,8,16,12);
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})RowDefinitions.Add(new(){Height=height});
        _station.ItemsSource=StationPlaceholder.Concat(PhysicalStations.All.Select(PhysicalStations.Label)).ToArray();_station.SelectedIndex=0;
        var toolbar=PlanningUi.Row(PlanningUi.Text("Programación Física",22),PlanningUi.Button("Escaneo · F8",OpenScanner,true),PlanningUi.Button("Formatos / Verificación",OpenSelected),PlanningUi.Button("Impresión",OpenPrint));
        PlanningUi.Place(this,toolbar,0);PlanningUi.Place(this,PlanningUi.Row(_search,_test,_station,_history,PlanningUi.Button("Buscar",async()=>{_page=1;await Load();})),1);PlanningUi.Place(this,_message,2);PlanningUi.Place(this,_sheet,3);
        PlanningUi.Place(this,PlanningUi.Row(PlanningUi.Button("Anterior",async()=>{if(_page>1){_page--;await Load();}}),PlanningUi.Button("Siguiente",async()=>{if(_page*500<_total){_page++;await Load();}}),PlanningUi.Button("Actualizar",Load)),4);
        _sheet.Model.Columns.Clear();_sheet.Model.Columns.AddRange(new SheetColumn[]{new("Job","JOB",165),new("Test","Prueba",170),new("Cut","Corte",104),new("Laundry","Lavandería",110),new("Prepare","Preparación",120),new("Verify","Verificación",120),new("DueDate","Due date",105),new("Schedule","Horario",100),new("Priority","Prioridad",120),new("Customer","Cliente",150),new("Service","Servicio",112),new("Buyer","Buyer",160),new("Vendor","Vendor",170),new("InDate","Ingreso",105),new("Admin","Estado administrativo",160),new("Run","Ejecución",100)});
        _sheet.Model.DisplayValue=(i,key)=>i<_rows.Count?Value(_rows[i],key):"";
        _sheet.CellForegroundResource=(i,key)=>i<_rows.Count&&_rows[i].States.TryGetValue(key,out var state)?state switch{"Done"=>"LimsSuccessBrush","Partial"=>"LimsWarningBrush","NA"=>"LimsTextSecondaryBrush",_=>"LimsTextPrimaryBrush"}:null;
        _sheet.RebuildColumns();_sheet.OpenRequested+=OpenSelected;
        _search.KeyDown+=async(_,e)=>{if(e.Key==VirtualKey.Enter){_page=1;await Load();}};
        KeyboardAccelerators.Add(new(){Key=VirtualKey.F8});KeyboardAccelerators[0].Invoked+=async(_,e)=>{e.Handled=true;await OpenScanner();};
        Unloaded+=(_,_)=>_query?.Cancel();
    }
    private static string Value(PhysicalRow row,string key)=>key switch {
        "Job"=>row.Job,"Test"=>row.Test,"DueDate"=>row.DueDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"","InDate"=>row.InDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"",
        "Schedule"=>row.Schedule??"","Priority"=>row.Priority??"","Service"=>row.Service??"","Customer"=>row.Customer??"","Buyer"=>row.Buyer??"","Vendor"=>row.Vendor??"","Admin"=>row.OnHold?"On Hold":row.AdministrativeState??"","Run"=>row.RunNumber.ToString(CultureInfo.InvariantCulture),
        _=>row.States.TryGetValue(key,out var state)?PhysicalStations.State(state):""};
    private static PlanningRow ShellRow(PhysicalRow r)=>new(r.EpisodeId,r.ExecutionId,r.Job,r.InDate,r.DueDate,r.Test,r.Test,"PHYSICAL",r.Service,null,null,"",null,null,"Native",r.Buyer,r.Vendor,false);
    public async Task Load()
    {
        _query?.Cancel();_query?.Dispose();_query=new();var ct=_query.Token;
        var query=$"programming?Page={_page}&PageSize=500&Search={Uri.EscapeDataString(_search.Text)}&Test={Uri.EscapeDataString(_test.Text)}&IncludeInactive={_history.IsChecked==true}";
        if(_station.SelectedIndex>0)query+="&PendingStation="+PhysicalStations.All[_station.SelectedIndex-1];
        try
        {
            _message.Text="Consultando Planificación…";var result=await _api.Physical<PhysicalPage>(HttpMethod.Get,query,null,ct);if(ct.IsCancellationRequested)return;
            if(!result.IsSuccess||result.Value is not {} page){_message.Text=result.Error??"No se pudo consultar.";return;}
            _rows=page.Items.ToList();_total=page.Total;_sheet.Model.Rows.ReplaceWith(_rows.Select(ShellRow));_sheet.Paint();
            _message.Text=$"{_total:N0} registros · Página {_page} de {Math.Max(1,(_total+499)/500)} · 500 por página · PHYSICAL · N/A no representa trabajo pendiente";
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){ }
    }
    private void Updated(PhysicalRow row)
    {
        var index=_rows.FindIndex(r=>r.ExecutionId==row.ExecutionId);if(index<0)return;_rows[index]=row;_sheet.Model.Rows[index]=ShellRow(row);_sheet.Paint();
    }
    private void Track(Window window){_windows.Add(window);PlanningUi.Track(window);window.Closed+=(_,_)=>_windows.Remove(window);window.Activate();}
    private Task OpenScanner(){Track(new PhysicalScannerWindow(_api,_permissions,Updated));return Task.CompletedTask;}
    private Task OpenPrint(){if(_permissions().Contains(PhysicalPermissions.Stickers,StringComparer.Ordinal))Track(new PhysicalPrintWindow(_api));return Task.CompletedTask;}
    private Task OpenSelected()
    {
        var index=_sheet.Model.Active.Row;if(index>=_rows.Count)return Task.CompletedTask;var row=_rows[index];
        if(row.RunId is null){_message.Text="Genere primero el sticker de la worksheet desde Escaneo.";return Task.CompletedTask;}
        Track(new PhysicalWorkWindow(_api,row,_permissions,Updated));return Task.CompletedTask;
    }
    public void Clear(){_query?.Cancel();_rows.Clear();_sheet.Model.Rows.Clear();foreach(var window in _windows.ToArray()){if(window is PhysicalWorkWindow editor)editor.ForceClose();else window.Close();}}
    public void Dispose(){Clear();_query?.Dispose();_query=null;GC.SuppressFinalize(this);}
}
