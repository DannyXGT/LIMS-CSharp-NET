using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Lims.Contracts.Planning;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalProgrammingView
{
    private readonly IReportScanner _serial;private readonly ReportScannerInput _keyboard=new();
    private readonly DispatcherTimer _keyboardIdle=new(){Interval=TimeSpan.FromMilliseconds(500)};
    private readonly Queue<PhysicalScan> _queue=[];private PhysicalScan? _failed;private bool _processing,_visible,_scannerPaused;
    private bool CanCapture=>CanScan&&_visible&&!_scannerPaused&&_windows.Count==0&&_popupCount==0;
    private readonly TextBlock _readerDot=PlanningUi.Text("●",10,true),_readerSummary=PlanningUi.Text("USB teclado en espera",11,true),_readerActivity=PlanningUi.Text("Todavía no se han recibido datos del lector.",12,true);
    private Button _readerButton=null!;
    private string? _readerPort,_reportedPortError;
    private int _receivedScans;
    private int _readerBaud=int.TryParse(Environment.GetEnvironmentVariable("LIMS_SCANNER_BAUD"),out var baud)&&baud>0?baud:9600;
    private UIElement? _inputRoot;private DateTimeOffset _lastCharacter,_keyboardStarted;
    private TypedEventHandler<UIElement,CharacterReceivedRoutedEventArgs> _characterHandler=null!;private KeyEventHandler _terminatorHandler=null!;
    private void ConfigureScanner()
    {
        _characterHandler=OnCharacter;_terminatorHandler=OnTerminator;
        _serial.Status+=state=>DispatcherQueue.TryEnqueue(()=>
        {
            if(!_visible||_disposed)return;
            SetReaderConnection(state.Connected?"Puerto abierto · "+state.Port:state.Message,state.Connected);
            if(!state.Connected&&state.Message.Contains("ocupado",StringComparison.OrdinalIgnoreCase)&&_reportedPortError!=state.Message)
            {_reportedPortError=state.Message;Notify("Lector","Conexión",state.Message,InfoBarSeverity.Error);}
            if(state.Connected)_reportedPortError=null;
        });
        _serial.Received+=code=>DispatcherQueue.TryEnqueue(()=>Receive(code));_keyboardIdle.Tick+=(_,_)=>FlushKeyboard();
    }
    private void StartReader()
    {
        if(_inputRoot is not null)return;_inputRoot=XamlRoot?.Content;_inputRoot?.AddHandler(CharacterReceivedEvent,_characterHandler,true);_inputRoot?.AddHandler(PreviewKeyDownEvent,_terminatorHandler,true);
        RestartReader();
    }
    private void RestartReader()
    {
        _serial.Disconnect();_keyboard.Clear();_scannerPaused=false;
        if(!_visible||_disposed)return;
        if(_readerPort=="keyboard"||!(PhysicalStations.All.Any(s=>Has(PhysicalPermissions.ForMode(s)))||Has(PhysicalPermissions.Stickers)||Has(PhysicalPermissions.Forms)))
            SetReaderConnection("USB teclado en espera de lectura",false);
        else{SetReaderConnection("Buscando lector COM · USB teclado disponible",false);_serial.Connect(_readerPort,_readerBaud);}
        UpdateCommands();FocusScanner();
    }
    private void SetReaderConnection(string message,bool connected)
    {
        _reader.Text=message;_readerSummary.Text=message.Contains("ocupado",StringComparison.OrdinalIgnoreCase)?"Puerto ocupado":message.Contains("en espera",StringComparison.OrdinalIgnoreCase)?"USB teclado en espera":message;
        _readerDot.Foreground=PlanningUi.Brush(connected?"LimsSuccessBrush":"LimsWarningBrush");
        _readerSummary.Foreground=PlanningUi.Brush(message.Contains("ocupado",StringComparison.OrdinalIgnoreCase)?"LimsDangerBrush":"LimsTextSecondaryBrush");
        ToolTipService.SetToolTip(_readerButton,message);AutomationProperties.SetItemStatus(_readerButton,message);
    }
    private void StopReader(){_serial.Disconnect();_keyboardIdle.Stop();_keyboard.Clear();_inputRoot?.RemoveHandler(CharacterReceivedEvent,_characterHandler);_inputRoot?.RemoveHandler(PreviewKeyDownEvent,_terminatorHandler);_inputRoot=null;}
    private static bool Modifier(VirtualKey key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(key)&CoreVirtualKeyStates.Down)!=0;
    private void OnCharacter(UIElement sender,CharacterReceivedRoutedEventArgs e)
    {
        if(!_visible||_disposed||_windows.Count>0||_popupCount>0||e.Character<32||Modifier(VirtualKey.Control)||Modifier(VirtualKey.Menu))return;
        var now=DateTimeOffset.UtcNow;if(now-_lastCharacter>TimeSpan.FromMilliseconds(650)){_keyboard.Clear();_keyboardStarted=now;}if(_keyboardStarted==default)_keyboardStarted=now;_lastCharacter=now;
        _keyboard.Append(char.ConvertFromUtf32((int)e.Character));_keyboardIdle.Stop();_keyboardIdle.Start();
    }
    private void OnTerminator(object sender,KeyRoutedEventArgs e){if(e.Key is VirtualKey.Enter or VirtualKey.Tab&&FlushKeyboard())e.Handled=true;}
    private bool FlushKeyboard()
    {
        _keyboardIdle.Stop();var code=_keyboard.Flush();var fastWorksheet=_keyboardStarted!=default&&_lastCharacter-_keyboardStarted<TimeSpan.FromMilliseconds(300);_keyboardStarted=default;if(code is null||!_visible||_disposed||_windows.Count>0||_popupCount>0)return false;
        if(ScanMode!="Stickers"&&!(PhysicalBarcode.IsWorksheet(code)&&(FocusManager.GetFocusedElement(XamlRoot) is not TextBox||fastWorksheet))&&PhysicalBarcode.StickerId(code) is null&&PhysicalBarcode.FormId(code) is null&&!ReportBarcode.IsReportCandidate(code)&&!System.Text.RegularExpressions.Regex.IsMatch(code,@"^(?:\][A-Za-z][0-9])?PH[0-9]",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return false;
        if(FocusManager.GetFocusedElement(XamlRoot) is TextBox field&&field.Text.EndsWith(code,StringComparison.OrdinalIgnoreCase))field.Text=field.Text[..^code.Length];
        SetReaderConnection("USB teclado activo",true);Receive(code);return true;
    }
    private void FocusScanner(){if(CanCapture)DispatcherQueue.TryEnqueue(()=>{if(CanCapture){_sheet.FocusTable(false);if(_queue.Count>0)_ = Drain();}});}
    private void Receive(string code)
    {
        if(!_visible||_disposed||string.IsNullOrWhiteSpace(code))return;
        _searchDelay.Stop();_receivedScans++;var received=DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6));
        var printable=new string(code.Where(c=>!char.IsControl(c)).Take(100).ToArray());
        _readerActivity.Text=$"{_receivedScans:N0} lecturas recibidas · última {received:HH:mm:ss}\n{printable}";
        ToolTipService.SetToolTip(_readerButton,_reader.Text+"\n"+_readerActivity.Text);
        if((ScanMode=="Stickers"||PhysicalBarcode.IsWorksheet(code))&&_windows.Count==0&&_popupCount==0&&!_scannerPaused){if(_activeTab is "General" or "Cut"||ScanMode=="Stickers")OpenWorksheet(code);else Notify(printable,"Worksheet","Escanee la worksheet en Corte para generar e imprimir sus stickers.",InfoBarSeverity.Warning);return;}
        string? blocked=!_trackingReady?"El servidor aún no tiene habilitado el seguimiento físico.":_scannerPaused?"El lector está pausado. Pulse F8 para reactivar y vuelva a escanear.":_windows.Count>0?"La lectura no se registró. Cierre la ventana del ensayo antes de escanear en otra estación.":ScanMode is null?"General es de consulta. Seleccione Corte, Lavandería, Preparación o Verificación. En Corte, escanee la worksheet para generar e imprimir sus stickers.":!CanScan?"No tiene permiso para registrar lecturas en esta estación.":null;
        if(blocked is not null){Notify(printable,"Lectura recibida",blocked,InfoBarSeverity.Warning);return;}
        if(ScanMode!="Stickers"&&PhysicalBarcode.StickerId(code) is null&&PhysicalBarcode.FormId(code) is null)
        {Notify(printable,"Lectura recibida","Código no válido para esta estación. Escanee el sticker físico completo; para una worksheet vuelva a Corte y escanéela directamente.",InfoBarSeverity.Warning);return;}
        if(_queue.Count>=100){Notify(code,PhysicalStations.Label(ScanMode!),"Espere: hay 100 lecturas pendientes de confirmar.",InfoBarSeverity.Warning);return;}
        _queue.Enqueue(new(Guid.NewGuid(),ScanMode!,code,Environment.MachineName,Shift:_shift.SelectedItem as string));_ = Drain();
        if(_popupCount>0)Notify(printable,PhysicalStations.Label(ScanMode!),"Lectura en cola. Se confirmará al cerrar el menú.",InfoBarSeverity.Informational);
    }
    private async Task Retry(){if(_failed is not {} failed)return;var pending=_queue.ToArray();_queue.Clear();_queue.Enqueue(failed);foreach(var item in pending)_queue.Enqueue(item);_failed=null;await Drain();}
    private async Task Drain()
    {
        if(_processing||_failed is not null||_disposed||_loading||_scannerPaused||_windows.Count>0||_popupCount>0)return;_processing=true;
        try
        {
            while(!_scannerPaused&&_windows.Count==0&&_popupCount==0&&_queue.TryDequeue(out var scan))
            {
                if(!Has(PhysicalPermissions.ForMode(scan.Mode))){Notify(scan.Code,PhysicalStations.Label(scan.Mode),"Su permiso cambió. La lectura no se registró.",InfoBarSeverity.Error);continue;}
                _receipt.Text="Confirmando lectura con el servidor…";var result=await _api.Physical<PhysicalScanResult>(HttpMethod.Post,"scan",scan,_lifetime.Token);
                if(!result.IsSuccess||result.Value is not {} confirmed)
                {
                    if(result.StatusCode==0)_failed=scan;
                    Notify(scan.Code,PhysicalStations.Label(scan.Mode),result.Error??"No se confirmó la lectura.",InfoBarSeverity.Error,result.StatusCode==0?Retry:null);
                    if(result.StatusCode==0)break;continue;
                }
                if(confirmed.Row is {} row)Updated(row);
                if(confirmed.Counts is not null)_counts=confirmed.Counts.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                var stamp=confirmed.Row?.Stamps?.GetValueOrDefault(scan.Mode);
                var message=confirmed.Message+(stamp is null?"":$"\n{stamp.ActorName} · {stamp.At.ToOffset(TimeSpan.FromHours(-6)):dd/MM HH:mm:ss}");
                if(confirmed.Stickers.Count>0)foreach(var job in confirmed.Stickers.GroupBy(item=>item.Job,StringComparer.Ordinal))Notify(job.Key,"Generación de stickers",$"{job.Count()} identificaciones en cola. Corte sigue pendiente.");
                else if(confirmed.Outcome!="Open")Notify(confirmed.Row?.Job??scan.Code,PhysicalStations.Label(scan.Mode)+(confirmed.Row is {} detail?" · "+detail.Test:""),message,confirmed.Outcome=="Duplicate"?InfoBarSeverity.Warning:InfoBarSeverity.Success);
                if(confirmed.Outcome=="Open"&&confirmed.Row is {} work)
                {
                    if(scan.Mode is "Prepare" or "Forms"){_actionMode=null;Track(new PhysicalPreparationWindow(_api,work,_permissions,Track));}
                    else OpenWork(work,false,confirmed.FormId);
                }
                UpdateCommands();
            }
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }
        finally{_processing=false;if(!_disposed){UpdateCommands();if(_windows.Count==0)FocusScanner();}}
    }
}
