using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

/// <summary>Scanning a worksheet starts identification and its scoped print submission without another generate command.</summary>
public sealed class PhysicalWorksheetWindow:Window,IDisposable
{
    private readonly PlanningApiClient _api;private readonly string _code;private readonly Func<IReadOnlyList<string>> _permissions;
    private readonly Action<Window> _track;private readonly Func<Task> _refresh;private readonly IPhysicalPrintTransport? _transport;
    private readonly CancellationTokenSource _lifetime=new();private readonly Guid _request=Guid.NewGuid();
    private readonly TextBlock _message=PlanningUi.Text("Leyendo worksheet…",15,true),_generated=PlanningUi.Text("1. Consultar y generar identificaciones",13),_sending=PlanningUi.Text("2. Reservar y enviar stickers",13),_verified=PlanningUi.Text("3. Verificar el envío en el servidor",13);
    private readonly ProgressBar _progress=new(){IsIndeterminate=true,Height=4};private readonly Button _retry;
    private readonly DispatcherTimer _finish=new(){Interval=TimeSpan.FromSeconds(2)};
    private PhysicalPrintWindow? _print;private bool _busy,_closed,_completed;
    public PhysicalWorksheetWindow(PlanningApiClient api,string code,Func<IReadOnlyList<string>> permissions,Action<Window> track,Func<Task> refresh,IPhysicalPrintTransport? transport=null)
    {
        _api=api;_code=code;_permissions=permissions;_track=track;_refresh=refresh;_transport=transport;
        Title="Worksheet · Generando e imprimiendo stickers";ConsultationVisuals.FitWindow(this,740,460);
        _retry=PhysicalVisuals.Command("Reintentar",Start,true,()=>!_busy&&!_completed);_retry.Visibility=Visibility.Collapsed;
        var content=PlanningUi.Stack(PhysicalVisuals.Identity(code),_progress,_message,_generated,_sending,_verified,
            PlanningUi.Text("Corte se registra después, al escanear el sticker de cada prueba. El envío a Windows no confirma que el papel haya salido de la impresora.",12,true),_retry);
        content.Spacing=16;Content=new Border{Child=content,Padding=new Thickness(24),Background=PlanningUi.Brush("LimsBackgroundBrush"),RequestedTheme=ElementTheme.Dark};
        content.Loaded+=async(_,_)=>await Start();_finish.Tick+=(_,_)=>{_finish.Stop();_print?.Close();Close();};Closed+=(_,_)=>Dispose();
    }
    private void Failed(string message)
    {
        _message.Text=message;_progress.IsIndeterminate=false;_retry.Visibility=Visibility.Visible;
    }
    private async Task Start()
    {
        if(_closed||_busy||_completed)return;
        if(_print is not null){_progress.IsIndeterminate=true;_retry.Visibility=Visibility.Collapsed;PlanningUi.Activate(_print);await _print.RetryWorksheetAsync();return;}
        if(!_permissions().Contains(PhysicalPermissions.Stickers,StringComparer.Ordinal)){Failed("Su usuario necesita permiso para generar e imprimir stickers físicos.");return;}
        _busy=true;_retry.Visibility=Visibility.Collapsed;_progress.IsIndeterminate=true;_message.Text="Generando las identificaciones de la worksheet…";
        try
        {
            var result=await _api.Physical<PhysicalScanResult>(HttpMethod.Post,"scan",new PhysicalScan(_request,"Stickers",_code,Environment.MachineName),_lifetime.Token);
            if(_closed)return;if(!result.IsSuccess||result.Value is not {} generated){Failed(result.Error??"No se pudieron generar los stickers. No se envió nada a imprimir.");return;}
            _generated.Text=generated.Stickers.Count>0?$"✓ {generated.Stickers.Count} stickers generados; Corte pendiente":"✓ Identificaciones existentes; verificando solicitudes pendientes sin duplicarlas";
            var page=await _api.Physical<PhysicalPage>(HttpMethod.Get,"worksheet?code="+Uri.EscapeDataString(_code),null,_lifetime.Token);
            if(_closed)return;
            if(!page.IsSuccess||page.Value is not {Total:>0 and <=500} worksheet){Failed(page.Error??"No se pudieron verificar los ensayos de la worksheet. Sus stickers permanecen en la cola.");return;}
            var runs=worksheet.Items.Where(r=>r.RunId is not null).Select(r=>r.RunId!.Value).Distinct().ToArray();
            if(runs.Length!=worksheet.Items.Count){Failed("Hay ensayos sin identificación. No se inició un envío incompleto; actualice la worksheet.");return;}
            _print=new PhysicalPrintWindow(_api,runs,true,_transport);_print.ProgressChanged+=Progress;
            _print.Closed+=(_,_)=>{_print=null;if(!_closed&&!_completed)Failed("Se cerró la impresión. Corte sigue pendiente. Reintente para revisar las solicitudes de esta worksheet.");};
            _track(_print);await _refresh();
        }
        catch(OperationCanceledException)when(_closed){ }
        finally{_busy=false;if(!_closed)_retry.IsEnabled=!_completed;}
    }
    private void Progress(PhysicalPrintProgress progress)
    {
        if(_closed)return;_message.Text=progress.Message;
        if(progress.State is "Reserving" or "Opening")_sending.Text="2. "+progress.Message;
        if(progress.State is "Submitted" or "AlreadySubmitted" or "NoPending")
        {
            _completed=true;_progress.IsIndeterminate=false;_progress.Value=100;_sending.Text=progress.State=="Submitted"?$"✓ {progress.Count} stickers enviados a Windows":"✓ Sin nuevos envíos ni duplicados";
            _verified.Text=progress.State=="Submitted"?"✓ Estado Enviado verificado en el servidor":"✓ Estado de la cola consultado";
            _message.Text=progress.Message+" Vuelva a Corte y escanee el sticker de la prueba que cortó.";_finish.Start();
        }
        else if(progress.State is "Failed" or "Unverified" or "Reserved"){_verified.Text="3. Envío pendiente de resolver";Failed(progress.Message);}
    }
    public void Dispose(){if(_closed)return;_closed=true;_finish.Stop();if(_print is not null)_print.ProgressChanged-=Progress;_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
}
