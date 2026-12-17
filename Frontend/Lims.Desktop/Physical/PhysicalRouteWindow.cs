using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

/// <summary>Configure missing test routes using actual laboratory choices, never a Crocking fallback.</summary>
public sealed class PhysicalRouteWindow:Window,IDisposable
{
    private readonly CancellationTokenSource _lifetime=new();private bool _closed;
    public PhysicalRouteWindow(PlanningApiClient api,string test,Func<Task> refresh)
    {
        Title="Configurar ruta · "+test;ConsultationVisuals.FitWindow(this,620,540);
        var choices=PhysicalStations.All.Select(s=>(Stage:s,Check:new CheckBox{Content=PhysicalStations.Label(s),IsChecked=s=="Verify",IsEnabled=s!="Verify"})).ToArray();
        var reason=PlanningUi.Field("Motivo / referencia del procedimiento",max:2000);var message=PlanningUi.Text("",12,true);
        var panel=PlanningUi.Stack(PhysicalVisuals.Identity(test),PlanningUi.Text("Seleccione las estaciones que requiere esta prueba según su procedimiento. Se recorren en el orden mostrado. Verificación es obligatoria.",13,true));
        foreach(var choice in choices)panel.Children.Add(choice.Check);
        panel.Children.Add(reason);panel.Children.Add(message);
        var save=PhysicalVisuals.Command("Guardar ruta",async()=>
        {
            if(reason.Text.Trim().Length<3){message.Text="Indique el motivo o procedimiento para registrar la configuración.";return;}
            var route=new PhysicalRoute(test,null,1,choices.Where(c=>c.Check.IsChecked==true).Select(c=>c.Stage).ToArray());
            try
            {
                var result=await api.Physical<PhysicalRoute>(HttpMethod.Post,"routes",new{RequestId=Guid.NewGuid(),Route=route,Reason=reason.Text},_lifetime.Token);
                if(_closed)return;if(!result.IsSuccess){message.Text=result.Error??"No se pudo guardar la ruta. Actualice la programación.";return;}
                await refresh();if(!_closed)Close();
            }
            catch(OperationCanceledException)when(_closed){ }
        },true);
        panel.Children.Add(save);Content=new ScrollViewer{Content=new Border{Child=panel,Padding=new Thickness(20),Background=PlanningUi.Brush("LimsBackgroundBrush"),RequestedTheme=ElementTheme.Dark}};
        Closed+=(_,_)=>Dispose();
    }
    public void Dispose(){if(_closed)return;_closed=true;_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
}
