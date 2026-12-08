using System.Runtime.InteropServices;
using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace Lims.Desktop.Physical;

public sealed class PhysicalScannerWindow:Window,IDisposable
{
    private readonly PlanningApiClient _api;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Action<PhysicalRow> _updated;
    private readonly ComboBox _mode=new(){Header="Modo de trabajo",MinWidth=280};
    private readonly TextBox _input=PlanningUi.Field("Escanee y termine con Enter",max:200);
    private readonly TextBlock _feedback=PlanningUi.Text("Listo para escanear",18),_count=PlanningUi.Text("0 operaciones confirmadas",12,true);
    private readonly ListView _history=new(){SelectionMode=ListViewSelectionMode.None};private readonly CancellationTokenSource _lifetime=new();
    private readonly Queue<PhysicalScan> _queue=new();private bool _processing;private int _confirmed;private PhysicalScan? _failed;
    private readonly List<Window> _children=[];
    private bool _disposed;
    private static readonly (string Key,string Label)[] Modes=[("Stickers","Generar stickers"),("Cut","Corte"),("Laundry","Lavandería"),("Forms","Generar formatos"),("Prepare","Preparación"),("Verify","Verificación")];
    private (string Key,string Label)[] _allowed=[];
    private static string ModePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LIMS","physical-last-mode.txt");
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    public PhysicalScannerWindow(PlanningApiClient api,Func<IReadOnlyList<string>> permissions,Action<PhysicalRow> updated)
    {
        _api=api;_permissions=permissions;_updated=updated;Title="LIMS · Escaneo físico";ConsultationVisuals.FitWindow(this,760,640);
        _allowed=Modes.Where(m=>permissions().Contains(PhysicalPermissions.ForMode(m.Key),StringComparer.Ordinal)).ToArray();_mode.ItemsSource=_allowed.Select(m=>m.Label).ToArray();
        string? remembered=null;try{if(File.Exists(ModePath))remembered=File.ReadAllText(ModePath);}catch(IOException){ }catch(UnauthorizedAccessException){ }
        _mode.SelectedIndex=Math.Max(0,Array.FindIndex(_allowed,m=>m.Key==remembered));_input.IsEnabled=_allowed.Length>0;
        _mode.SelectionChanged+=(_,_)=>{try{if(_mode.SelectedIndex>=0&&_mode.SelectedIndex<_allowed.Length){Directory.CreateDirectory(Path.GetDirectoryName(ModePath)!);File.WriteAllText(ModePath,_allowed[_mode.SelectedIndex].Key);}}catch(IOException){ }catch(UnauthorizedAccessException){ }Focus();};
        var layout=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star));layout.Padding=new Thickness(20);layout.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(layout,PlanningUi.Row(_mode,PlanningUi.Button("Reintentar última solicitud",Retry)),0);PlanningUi.Place(layout,_input,1);PlanningUi.Place(layout,PlanningUi.Stack(_feedback,_count),2);PlanningUi.Place(layout,_history,3);Content=layout;
        _input.KeyDown+=async(_,e)=>{if(e.Key!=VirtualKey.Enter)return;e.Handled=true;if(_allowed.Length==0||_mode.SelectedIndex<0||string.IsNullOrWhiteSpace(_input.Text))return;
            if(_queue.Count>=100){_feedback.Text="Cola de lectura llena. Espere la confirmación del servidor.";return;}
            _queue.Enqueue(new(Guid.NewGuid(),_allowed[_mode.SelectedIndex].Key,_input.Text,Environment.MachineName));_input.Text="";await Process();};
        layout.Loaded+=(_,_)=>Focus();Activated+=(_,e)=>{if(e.WindowActivationState!=WindowActivationState.Deactivated)Focus();};Closed+=(_,_)=>Dispose();
    }
    private void Focus()=>_input.DispatcherQueue.TryEnqueue(()=>_input.Focus(FocusState.Programmatic));
    private async Task Retry(){if(_failed is not {} failed)return;var pending=_queue.ToArray();_queue.Clear();_queue.Enqueue(failed);foreach(var item in pending)_queue.Enqueue(item);_failed=null;await Process();}
    private async Task Process()
    {
        if(_processing||_failed is not null)return;_processing=true;
        try
        {
            while(_queue.TryDequeue(out var request))
            {
                if(!_permissions().Contains(PhysicalPermissions.ForMode(request.Mode),StringComparer.Ordinal)){_feedback.Text="El permiso cambió. Vuelva a abrir la ventana.";continue;}
                var result=await _api.Physical<PhysicalScanResult>(HttpMethod.Post,"scan",request,_lifetime.Token);
                var success=result.IsSuccess&&result.Value is {};var value=result.Value;var text=success?value!.Message:result.Error??"No se confirmó la operación.";
                _feedback.Text=text;_feedback.Foreground=PlanningSheetGrid.Color(!success?"#FF8F8F":value!.Outcome=="Duplicate"?"#FFD078":"#73DFC1");
                MessageBeep(!success?0x10u:value!.Outcome=="Duplicate"?0x30u:0x40u);
                if(success&&value!.Outcome!="Duplicate")_confirmed++;_count.Text=$"{_confirmed} operaciones confirmadas · Cola {_queue.Count}";
                _history.Items.Insert(0,$"{DateTime.Now:HH:mm:ss} · {Modes.First(m=>m.Key==request.Mode).Label} · {value?.Row?.Job??request.Code} · {value?.Row?.Test} · {text}");while(_history.Items.Count>50)_history.Items.RemoveAt(50);
                if(!success&&result.StatusCode==0){_failed=request;_feedback.Text=text+$" · {_queue.Count+1} lecturas pendientes; use Reintentar.";break;}
                if(value?.Row is {} row)
                {
                    _updated(row);
                    if(value.Outcome=="Open")
                    {
                        var window=new PhysicalWorkWindow(_api,row,_permissions,_updated);_children.Add(window);window.Closed+=(_,_)=>_children.Remove(window);PlanningUi.Track(window);window.Activate();
                    }
                }
            }
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }
        finally{_processing=false;if(!_lifetime.IsCancellationRequested)Focus();}
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_queue.Clear();_lifetime.Cancel();foreach(var window in _children.ToArray()){if(window is PhysicalWorkWindow editor)editor.ForceClose();else window.Close();}_lifetime.Dispose();GC.SuppressFinalize(this);}
}
