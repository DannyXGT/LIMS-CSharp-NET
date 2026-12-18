using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace Lims.Desktop.Physical;

/// <summary>Sticker entry: choose the official method and independently identified sheets.</summary>
public sealed class PhysicalPreparationWindow:Window,IDisposable
{
    private readonly PlanningApiClient _api;private readonly PhysicalRow _row;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Action<Window> _track;
    private readonly CancellationTokenSource _lifetime=new();private readonly StackPanel _choices=new(){Spacing=10};
    private readonly ComboBox _part=new(){Header="Parte de la muestra",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly ComboBox _format=new(){Header="Formato y método de la worksheet",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly NumberBox _quantity=new(){Header="Cantidad de hojas",Value=1,Minimum=1,Maximum=100,SmallChange=1,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline,Width=180,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly TextBox _component=PlanningUi.Field("Referencia de la muestra (opcional)",max:150),_reason=PlanningUi.Field("Motivo de reimpresión",max:2000);
    private readonly TextBlock _message=PlanningUi.Text("Consultando las hojas del ensayo…",12,true);
    private readonly Button _generate;private readonly Expander _recovery;
    private IReadOnlyList<PhysicalSpecimen> _parts=[];private IReadOnlyList<PhysicalForm> _forms=[];private PhysicalTemplate[] _templates=[];
    private PhysicalFormRequest? _pendingRequest;private bool _busy,_disposed,_loaded,_refreshing;
    public PhysicalPreparationWindow(PlanningApiClient api,PhysicalRow row,Func<IReadOnlyList<string>> permissions,Action<Window> track)
    {
        _api=api;_row=row;_permissions=permissions;_track=track;Title="Preparación · "+row.DisplayJob;ConsultationVisuals.FitWindow(this,900,790);
        _recovery=new Expander{Header="Recuperar impresión · conserva el código original",Content=PlanningUi.Stack(_reason),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(24);root.RowSpacing=18;root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(root,PhysicalVisuals.Panel(PhysicalVisuals.Identity(row.DisplayJob+" · "+row.Test,LimsIconKind.Preparations),new Thickness(18)),0);
        var intro=PlanningUi.Stack(PlanningUi.Text("Prepare las hojas del ensayo",24),PlanningUi.Text("Elija el método y cuántas hojas necesita. Cada hoja tendrá su propio código para conservar su trazabilidad.",13,true));intro.Spacing=6;
        _quantity.Width=160;var fields=new Grid{ColumnSpacing=16};fields.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});fields.ColumnDefinitions.Add(new(){Width=GridLength.Auto});fields.Children.Add(_format);Grid.SetColumn(_quantity,1);fields.Children.Add(_quantity);
        var setup=PlanningUi.Stack(PlanningUi.Text("1  ·  Formato y cantidad",17),fields,_part,_component);setup.Spacing=14;
        var existing=PlanningUi.Stack(PlanningUi.Text("2  ·  Hojas de esta ejecución",17),_choices);existing.Spacing=12;
        var body=PlanningUi.Stack(intro,PhysicalVisuals.Panel(setup,new Thickness(20)),PhysicalVisuals.Panel(existing,new Thickness(20)));body.Spacing=18;
        PlanningUi.Place(root,new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},1);
        _generate=PhysicalVisuals.Command("Generar e imprimir hojas",CreateAndPrint,true,()=>CanGenerate()||(!_busy&&_pendingRequest is not null));
        var footer=PlanningUi.Stack(PlanningUi.Text("Al terminar el ensayo, escanee cada hoja en Preparación para enviarla a Verificación.",12,true),_message,PlanningUi.Split(PhysicalVisuals.Command("Actualizar",Load,enabledAfter:()=>!_busy),_generate));footer.Spacing=10;
        PlanningUi.Place(root,footer,2);Content=root;
        AutomationProperties.SetName(_quantity,"Cantidad de hojas");
        _part.SelectionChanged+=(_,_)=>BuildChoices();_format.SelectionChanged+=(_,_)=>BuildChoices();_component.TextChanged+=(_,_)=>UpdateCommands();
        _quantity.ValueChanged+=(_,_)=>UpdateCommands();root.Loaded+=async(_,_)=>await Load();Closed+=(_,_)=>Dispose();UpdateCommands();
    }
    private async Task Load()
    {
        if(_busy||_disposed||_refreshing)return;_refreshing=true;_loaded=false;UpdateCommands();
        try
        {
            var parts=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Get,$"runs/{_row.RunId}/specimens",null,_lifetime.Token);
            var forms=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Get,$"runs/{_row.RunId}/forms",null,_lifetime.Token);
            var templates=await _api.Physical<IReadOnlyList<PhysicalTemplate>>(HttpMethod.Get,"templates",null,_lifetime.Token);
            if(!parts.IsSuccess||!forms.IsSuccess||!templates.IsSuccess){_message.Text=parts.Error??forms.Error??templates.Error??"No se pudo consultar el ensayo. Pulse Actualizar.";return;}
            var selected=SelectedTemplate?.Id;var partId=SelectedPart?.Id;
            _parts=parts.Value?.Items??[];_forms=forms.Value??[];
            _templates=_row.Test.Equals("CROCKING",StringComparison.OrdinalIgnoreCase)?(templates.Value??[]).Where(t=>t.Approved).ToArray():[];
            _format.ItemsSource=_templates.Select(t=>$"{t.Family} · {t.Method}  |  {t.Code} · Rev. {t.Revision}").ToArray();
            _format.SelectedIndex=selected is null?(_templates.Length==1?0:-1):_templates.ToList().FindIndex(t=>t.Id==selected);
            _part.ItemsSource=_parts.Select(p=>p.Label).ToArray();_part.Visibility=_parts.Count>0?Visibility.Visible:Visibility.Collapsed;_component.Visibility=_parts.Count==0?Visibility.Visible:Visibility.Collapsed;
            _part.SelectedIndex=partId is null?(_parts.Count==1?0:-1):_parts.ToList().FindIndex(p=>p.Id==partId);
            _loaded=true;BuildChoices();_message.Text=_templates.Length==0?"Esta prueba todavía no tiene un formato aprobado disponible. Solicite su plantilla.":"Los testigos y los resultados se registran en Verificación.";
        }
        catch(OperationCanceledException)when(_disposed){ }
        finally{_refreshing=false;if(!_disposed)UpdateCommands();}
    }
    private PhysicalSpecimen? SelectedPart=>_part.SelectedIndex>=0&&_part.SelectedIndex<_parts.Count?_parts[_part.SelectedIndex]:null;
    private PhysicalTemplate? SelectedTemplate=>_format.SelectedIndex>=0&&_format.SelectedIndex<_templates.Length?_templates[_format.SelectedIndex]:null;
    private string Component=>SelectedPart?.Label??(string.IsNullOrWhiteSpace(_component.Text)?"Muestra":_component.Text.Trim());
    private bool MatchesPart(PhysicalForm form)=>SelectedPart is {} part?form.SpecimenId==part.Id:form.SpecimenId is null&&form.Component.Trim().Equals(Component,StringComparison.OrdinalIgnoreCase);
    private bool HasExisting=>SelectedTemplate is {} template&&_forms.Any(f=>f.State!="Voided"&&MatchesPart(f)&&f.Method==template.Method&&f.Family==template.Family);
    private bool CanGenerate()=>_loaded&&!_busy&&_pendingRequest is null&&SelectedTemplate is not null&&(_parts.Count==0||SelectedPart is not null)&&double.IsFinite(_quantity.Value)&&_quantity.Value==Math.Truncate(_quantity.Value)&&_quantity.Value is >=1 and <=100&&!HasExisting&&_permissions().Contains(PhysicalPermissions.Forms,StringComparer.Ordinal);
    private void UpdateCommands()
    {
        _generate.IsEnabled=CanGenerate()||(!_busy&&_pendingRequest is not null);
        _generate.Content=_busy?"Preparando hojas…":_pendingRequest is not null?"Reintentar la misma solicitud":"Generar e imprimir hojas";
        _format.IsEnabled=_part.IsEnabled=_component.IsEnabled=_quantity.IsEnabled=_loaded&&!_busy&&_pendingRequest is null;
    }
    private void BuildChoices()
    {
        if(!_loaded)return;_choices.Children.Clear();var recovery=(StackPanel)_recovery.Content;
        while(recovery.Children.Count>1)recovery.Children.RemoveAt(1);
        var active=_forms.Where(f=>f.State!="Voided").ToArray();
        if(active.Length==0)_choices.Children.Add(PlanningUi.Text("Aún no hay hojas. Indique la cantidad y genere el juego de trabajo.",13,true));
        for(var index=0;index<active.Length;index++)
        {
            var form=active[index];var status=form.DocumentState=="Stored"?"Verificada":form.Prepared?"En Verificación":"Pendiente de completar";
            var text=PlanningUi.Stack(PlanningUi.Text($"Hoja {index+1:00} · {form.Component}",14),PlanningUi.Text(form.Method,12,true),PlanningUi.Text(status+" · "+PhysicalBarcode.Form(form.Id),11,true));text.Spacing=4;
            _choices.Children.Add(text);
        }
        var pending=active.Where(f=>!f.Prepared).ToArray();
        if(pending.Length>0)
        {
            foreach(var form in pending)recovery.Children.Add(PhysicalVisuals.Command("Reimprimir · "+PhysicalBarcode.Form(form.Id)[^8..],()=>Reprint(form),enabledAfter:()=>!_busy));
            _choices.Children.Add(_recovery);
        }
        UpdateCommands();
    }
    private async Task CreateAndPrint()
    {
        if(_busy||!_permissions().Contains(PhysicalPermissions.Forms,StringComparer.Ordinal))return;
        if(_pendingRequest is null)
        {
            if(!CanGenerate()||SelectedTemplate is not {} template)return;
            var part=SelectedPart;_pendingRequest=new(Guid.NewGuid(),_row.RunId!.Value,template.Family,template.Method,template.Id,Component,(int)_quantity.Value,part is null?null:[part.Id]);
        }
        _busy=true;UpdateCommands();
        try
        {
            var result=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Post,"forms",_pendingRequest,_lifetime.Token);
            if(result.IsSuccess&&result.Value is {Count:>0} created){_pendingRequest=null;await PrintCore(created,"");}
            else{if(result.StatusCode!=0)_pendingRequest=null;_message.Text=result.Error??"No se confirmaron las hojas. Reintente la misma solicitud.";}
        }
        catch(OperationCanceledException)when(_disposed){ }
        finally{_busy=false;if(!_disposed){var feedback=_message.Text;await Load();_message.Text=feedback;UpdateCommands();}}
    }
    private async Task Reprint(PhysicalForm form)
    {
        if(_busy)return;if(PlanningUi.TryActivateWindow("physical:form-print:"+form.Id)){_message.Text="La impresión de esta hoja ya está abierta.";return;}
        if(string.IsNullOrWhiteSpace(_reason.Text)){_message.Text="Indique el motivo para reimprimir la misma hoja.";return;}
        _busy=true;UpdateCommands();try{await PrintCore([form],_reason.Text);}catch(OperationCanceledException)when(_disposed){ }finally{_busy=false;if(!_disposed)UpdateCommands();}
    }
    private async Task PrintCore(IReadOnlyList<PhysicalForm> forms,string reason)
    {
        var key="physical:form-print:"+forms[0].Id;
        if(PlanningUi.TryActivateWindow(key)){_message.Text="La impresión de estas hojas ya está abierta.";return;}
        var documents=new List<byte[]>();
        foreach(var form in forms)
        {
            var file=await _api.PhysicalFile($"forms/{form.Id}/print",new PhysicalFormAction(Guid.NewGuid(),form.Version,reason),_lifetime.Token);
            if(!file.IsSuccess||file.Value is not {} bytes){_message.Text=file.Error??"No se obtuvo la hoja. Use Recuperar impresión con el mismo código.";return;}documents.Add(bytes);
        }
        if(_disposed)return;
        PlanningUi.ShowWindow(key,()=>
        {
            var window=new PhysicalFormPrintWindow(documents,_row.DisplayJob+" · "+_row.Test);
            window.Submitted+=()=>{window.Close();if(!_disposed)Close();};return window;
        },_track);
        _message.Text=$"{forms.Count} hojas generadas. Confirme el envío en la impresora de Windows.";
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
}
