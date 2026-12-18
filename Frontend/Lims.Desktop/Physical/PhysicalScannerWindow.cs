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
    private readonly TextBlock _feedback=PlanningUi.Text("Listo para escanear",16),_count=PlanningUi.Text("0 operaciones confirmadas",12,true),_description=PlanningUi.Text("",12,true),_receipt=PlanningUi.Text("El lector está listo. Cada lectura se confirma con el servidor.",12,true);
    private readonly List<Button> _modeButtons=[];private readonly Button _retry;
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
        _api=api;_permissions=permissions;_updated=updated;Title="LIMS · Escaneo físico";ConsultationVisuals.FitWindow(this,900,740);
        _allowed=Modes.Where(m=>permissions().Contains(PhysicalPermissions.ForMode(m.Key),StringComparer.Ordinal)).ToArray();_mode.ItemsSource=_allowed.Select(m=>m.Label).ToArray();
        string? remembered=null;try{if(File.Exists(ModePath))remembered=File.ReadAllText(ModePath);}catch(IOException){ }catch(UnauthorizedAccessException){ }
        _mode.SelectedIndex=_allowed.Length==0?-1:Math.Max(0,Array.FindIndex(_allowed,m=>m.Key==remembered));_input.IsEnabled=_allowed.Length>0;
        _mode.SelectionChanged+=(_,_)=>{try{if(_mode.SelectedIndex>=0&&_mode.SelectedIndex<_allowed.Length){Directory.CreateDirectory(Path.GetDirectoryName(ModePath)!);File.WriteAllText(ModePath,_allowed[_mode.SelectedIndex].Key);}}catch(IOException){ }catch(UnauthorizedAccessException){ }UpdateMode();Focus();};
        var layout=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);layout.Padding=new Thickness(16);layout.RowSpacing=10;layout.Background=PlanningUi.Brush("LimsBackgroundBrush");layout.KeyboardAcceleratorPlacementMode=Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        PlanningUi.Place(layout,PlanningUi.Split(PhysicalVisuals.Identity("Escaneo físico"),_count),0);
        var modes=new Grid{ColumnSpacing=8,RowSpacing=8};for(var i=0;i<3;i++)modes.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});for(var i=0;i<2;i++)modes.RowDefinitions.Add(new(){Height=GridLength.Auto});
        for(var i=0;i<_allowed.Length;i++)
        {
            var index=i;var mode=_allowed[i];var label=PlanningUi.Stack(PlanningUi.Text(mode.Label,14),PlanningUi.Text(mode.Key=="Stickers"?"Worksheet":"Sticker de la muestra",11,true));label.Spacing=2;
            var button=PhysicalVisuals.Command(mode.Label,()=>{_mode.SelectedIndex=index;return Task.CompletedTask;});button.Content=label;button.HorizontalAlignment=HorizontalAlignment.Stretch;button.HorizontalContentAlignment=HorizontalAlignment.Left;button.MinHeight=56;Grid.SetRow(button,i/3);Grid.SetColumn(button,i%3);modes.Children.Add(button);_modeButtons.Add(button);
        }
        PlanningUi.Place(layout,modes,1);_input.Header=null;_input.PlaceholderText="Lea el código de barras y termine con Enter";_input.FontSize=20;_input.MinHeight=48;
        var entry=PlanningUi.Stack(_description,_input);entry.Spacing=7;PlanningUi.Place(layout,PhysicalVisuals.Panel(entry),2);
        var feedback=PlanningUi.Stack(_feedback,_receipt);feedback.Spacing=4;PlanningUi.Place(layout,PhysicalVisuals.Panel(feedback),3);
        var history=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));history.RowSpacing=4;PlanningUi.Place(history,PlanningUi.Text("Últimas lecturas",13,true),0);PlanningUi.Place(history,_history,1);PlanningUi.Place(layout,history,4);
        _retry=PhysicalVisuals.Command("Reintentar lecturas pendientes",Retry,enabledAfter:()=>_failed is not null&&!_processing);_retry.Visibility=Visibility.Collapsed;PlanningUi.Place(layout,PlanningUi.Split(PlanningUi.Text("El escaneo no confirma una impresión física.",11,true),_retry),5);Content=layout;UpdateMode();
        _input.KeyDown+=async(_,e)=>{if(e.Key!=VirtualKey.Enter)return;e.Handled=true;if(_allowed.Length==0||_mode.SelectedIndex<0||string.IsNullOrWhiteSpace(_input.Text))return;
            if(_queue.Count>=100){_feedback.Text="Cola de lectura llena. Espere la confirmación del servidor.";return;}
            _queue.Enqueue(new(Guid.NewGuid(),_allowed[_mode.SelectedIndex].Key,_input.Text,Environment.MachineName));_input.Text="";await Process();};
        layout.Loaded+=(_,_)=>Focus();Activated+=(_,e)=>{if(e.WindowActivationState!=WindowActivationState.Deactivated)Focus();};Closed+=(_,_)=>Dispose();
    }
    private void UpdateMode()
    {
        for(var i=0;i<_modeButtons.Count;i++)_modeButtons[i].Style=(Style)Application.Current.Resources[i==_mode.SelectedIndex?"LimsPrimaryButtonStyle":"LimsStandardsSecondaryButtonStyle"];
        _description.Text=_mode.SelectedIndex<0?"No tiene permisos de escaneo.":_allowed[_mode.SelectedIndex].Key switch{"Stickers"=>"Lea la worksheet para generar únicamente las identificaciones que faltan.","Cut"=>"Lea el sticker cuando haya terminado el corte de esa muestra.","Laundry"=>"Lea el sticker cuando el lavado requerido esté terminado.","Forms"=>"Lea el sticker para elegir el método y generar sus formatos.","Prepare"=>"Lea el sticker al terminar el ensayo. No se imprimen formatos.",_=>"Lea el sticker para abrir los formatos y registrar sus resultados."};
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
                if(success&&value!.Outcome!="Duplicate")_confirmed++;_count.Text=$"{_confirmed} confirmadas · {_queue.Count} en espera";
                _receipt.Text=$"{value?.Row?.Job??request.Code} · {value?.Row?.Test??Modes.First(m=>m.Key==request.Mode).Label}";
                var item=PlanningUi.Split(PlanningUi.Stack(PlanningUi.Text($"{value?.Row?.Job??request.Code} · {value?.Row?.Test}",13),PlanningUi.Text(text,11,true)),PlanningUi.Text($"{DateTime.Now:HH:mm:ss}\n{Modes.First(m=>m.Key==request.Mode).Label}",11,true));item.Padding=new Thickness(0,5,0,5);
                _history.Items.Insert(0,item);while(_history.Items.Count>50)_history.Items.RemoveAt(50);
                if(!success&&result.StatusCode==0){_failed=request;_feedback.Text=$"{_queue.Count+1} lecturas pendientes de confirmar";_receipt.Text=text;_retry.Visibility=Visibility.Visible;break;}
                if(value?.Row is {} row)
                {
                    _updated(row);
                    if(value.Outcome=="Open")
                    {
                        PlanningUi.ShowWindow("physical:work:"+row.ExecutionId,()=>new PhysicalWorkWindow(_api,row,_permissions,_updated,initialFormId:value.FormId),window=>{_children.Add(window);window.Closed+=(_,_)=>_children.Remove(window);PlanningUi.Track(window);},window=>_ = ((PhysicalWorkWindow)window).Reopen(row,value.FormId));
                    }
                }
            }
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }
        finally{_processing=false;_retry.Visibility=_failed is null?Visibility.Collapsed:Visibility.Visible;if(!_lifetime.IsCancellationRequested)Focus();}
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_queue.Clear();_lifetime.Cancel();foreach(var window in _children.ToArray()){if(window is PhysicalWorkWindow editor)editor.ForceClose();else window.Close();}_lifetime.Dispose();GC.SuppressFinalize(this);}
}
