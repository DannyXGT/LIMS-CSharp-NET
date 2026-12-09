using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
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
    private UIElement? _inputRoot;private DateTimeOffset _lastCharacter;
    private TypedEventHandler<UIElement,CharacterReceivedRoutedEventArgs> _characterHandler=null!;private KeyEventHandler _terminatorHandler=null!;
    private void ConfigureScanner()
    {
        _characterHandler=OnCharacter;_terminatorHandler=OnTerminator;
        _serial.Status+=state=>DispatcherQueue.TryEnqueue(()=>{if(!_visible)return;_reader.Text=state.Connected?"COM: "+state.Port:"COM no detectado · USB teclado";});
        _serial.Received+=code=>DispatcherQueue.TryEnqueue(()=>Receive(code));_keyboardIdle.Tick+=(_,_)=>FlushKeyboard();
    }
    private void StartReader()
    {
        if(_inputRoot is not null)return;_inputRoot=XamlRoot?.Content;_inputRoot?.AddHandler(CharacterReceivedEvent,_characterHandler,true);_inputRoot?.AddHandler(PreviewKeyDownEvent,_terminatorHandler,true);
        if(PhysicalStations.All.Any(s=>Has(PhysicalPermissions.ForMode(s)))||Has(PhysicalPermissions.Stickers)||Has(PhysicalPermissions.Forms))_serial.Connect();
    }
    private void StopReader(){_serial.Disconnect();_keyboardIdle.Stop();_keyboard.Clear();_inputRoot?.RemoveHandler(CharacterReceivedEvent,_characterHandler);_inputRoot?.RemoveHandler(PreviewKeyDownEvent,_terminatorHandler);_inputRoot=null;}
    private static bool Modifier(VirtualKey key)=>(InputKeyboardSource.GetKeyStateForCurrentThread(key)&CoreVirtualKeyStates.Down)!=0;
    private void OnCharacter(UIElement sender,CharacterReceivedRoutedEventArgs e)
    {
        if(!CanCapture||e.Character<32||Modifier(VirtualKey.Control)||Modifier(VirtualKey.Menu))return;
        var now=DateTimeOffset.UtcNow;if(now-_lastCharacter>TimeSpan.FromMilliseconds(650))_keyboard.Clear();_lastCharacter=now;
        _keyboard.Append(char.ConvertFromUtf32((int)e.Character));_keyboardIdle.Stop();_keyboardIdle.Start();
    }
    private void OnTerminator(object sender,KeyRoutedEventArgs e){if(e.Key is VirtualKey.Enter or VirtualKey.Tab&&CanCapture&&FlushKeyboard())e.Handled=true;}
    private bool FlushKeyboard()
    {
        _keyboardIdle.Stop();var code=_keyboard.Flush();if(code is null||!CanCapture)return false;
        if(ScanMode!="Stickers"&&PhysicalBarcode.StickerId(code) is null)return false;
        if(FocusManager.GetFocusedElement(XamlRoot) is TextBox field&&field.Text.EndsWith(code,StringComparison.OrdinalIgnoreCase))field.Text=field.Text[..^code.Length];
        _reader.Text="USB teclado activo";Receive(code);return true;
    }
    private void FocusScanner(){if(CanCapture)DispatcherQueue.TryEnqueue(()=>{if(CanCapture){_sheet.FocusTable(false);if(_queue.Count>0)_ = Drain();}});}
    private void Receive(string code)
    {
        if(!CanCapture||string.IsNullOrWhiteSpace(code))return;
        if(_queue.Count>=100){Notify(code,PhysicalStations.Label(ScanMode!),"Espere: hay 100 lecturas pendientes de confirmar.",InfoBarSeverity.Warning);return;}
        _queue.Enqueue(new(Guid.NewGuid(),ScanMode!,code,Environment.MachineName,Shift:_shift.SelectedItem as string));_ = Drain();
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
                if(confirmed.Outcome=="Open"&&confirmed.Row is {} work)OpenWork(work,scan.Mode=="Forms");
                UpdateCommands();
            }
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }
        finally{_processing=false;if(!_disposed){UpdateCommands();if(_windows.Count==0)FocusScanner();}}
    }
}
