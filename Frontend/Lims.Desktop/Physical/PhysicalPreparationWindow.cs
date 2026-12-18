using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

/// <summary>Choose the part and format, then open Windows printing in one action.</summary>
public sealed class PhysicalPreparationWindow:Window,IDisposable
{
    private readonly PlanningApiClient _api;private readonly PhysicalRow _row;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Action<Window> _track;
    private readonly CancellationTokenSource _lifetime=new();private readonly StackPanel _choices=new(){Spacing=10};
    private readonly ComboBox _part=new(){Header="Parte que va a ensayar",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly TextBox _component=PlanningUi.Field("Componente de la muestra",max:150),_reason=PlanningUi.Field("Motivo de reimpresión",max:2000);
    private readonly TextBlock _message=PlanningUi.Text("Consultando formatos y trabajo existente…",13,true);
    private IReadOnlyList<PhysicalSpecimen> _parts=[];private IReadOnlyList<PhysicalForm> _forms=[];private IReadOnlyList<PhysicalTemplate> _templates=[];
    private bool _busy,_disposed;
    public PhysicalPreparationWindow(PlanningApiClient api,PhysicalRow row,Func<IReadOnlyList<string>> permissions,Action<Window> track)
    {
        _api=api;_row=row;_permissions=permissions;_track=track;Title="Imprimir formato · "+row.DisplayJob;ConsultationVisuals.FitWindow(this,780,690);
        var root=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(22);root.RowSpacing=16;root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(root,PhysicalVisuals.Panel(PhysicalVisuals.Identity(row.DisplayJob+" · "+row.Test)),0);
        PlanningUi.Place(root,PlanningUi.Stack(PlanningUi.Text("Seleccione el formato para imprimir",20),PlanningUi.Text("Escriba los resultados en la hoja. Al terminar, escanee su código en Preparación para enviarla a verificación.",13,true),_part,_component),1);
        PlanningUi.Place(root,new ScrollViewer{Content=_choices,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},2);PlanningUi.Place(root,_message,3);Content=root;
        _part.SelectionChanged+=(_,_)=>BuildChoices();_component.TextChanged+=(_,_)=>BuildChoices();root.Loaded+=async(_,_)=>await Load();Closed+=(_,_)=>Dispose();
    }
    private async Task Load()
    {
        try
        {
            var parts=await _api.Physical<PhysicalSpecimenSet>(HttpMethod.Get,$"runs/{_row.RunId}/specimens",null,_lifetime.Token);
            var forms=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Get,$"runs/{_row.RunId}/forms",null,_lifetime.Token);
            var templates=await _api.Physical<IReadOnlyList<PhysicalTemplate>>(HttpMethod.Get,"templates",null,_lifetime.Token);
            if(!parts.IsSuccess||!forms.IsSuccess||!templates.IsSuccess){_message.Text=parts.Error??forms.Error??templates.Error??"No se pudo consultar el trabajo. Actualice antes de imprimir.";return;}
            _parts=parts.Value?.Items??[];_forms=forms.Value??[];_templates=templates.Value??[];
            _part.ItemsSource=_parts.Select(p=>p.Label).ToArray();_part.Visibility=_parts.Count>0?Visibility.Visible:Visibility.Collapsed;_component.Visibility=_parts.Count==0?Visibility.Visible:Visibility.Collapsed;
            _part.SelectedIndex=_parts.Count==1?0:-1;BuildChoices();
            _message.Text=_forms.Any(f=>f.State!="Voided")?"Ya hay hojas para este ensayo. Las existentes no se duplican; una reimpresión conserva su código.":"Seleccione el formato indicado para el ensayo. No se registrará como terminado al imprimir.";
        }
        catch(OperationCanceledException)when(_disposed){ }
    }
    private PhysicalSpecimen? SelectedPart=>_part.SelectedIndex>=0&&_part.SelectedIndex<_parts.Count?_parts[_part.SelectedIndex]:null;
    private string Component=>SelectedPart?.Label??_component.Text.Trim();
    private bool MatchesPart(PhysicalForm form)=>SelectedPart is {} part?form.SpecimenId==part.Id:form.Component.Trim().Equals(Component,StringComparison.OrdinalIgnoreCase);
    private void BuildChoices()
    {
        if(_reason.Parent is Panel previous)previous.Children.Remove(_reason);
        _choices.Children.Clear();
        if(!_row.Test.Equals("CROCKING",StringComparison.OrdinalIgnoreCase)){_choices.Children.Add(PlanningUi.Text("Esta prueba todavía no tiene un formato especializado disponible. Solicite su plantilla; no se utilizará la de otra prueba.",13,true));return;}
        foreach(var template in _templates.Where(t=>t.Approved))
        {
            var existing=_forms.FirstOrDefault(f=>f.State!="Voided"&&MatchesPart(f)&&f.Method==template.Method&&f.Family==template.Family);
            var label=existing is null?"Imprimir este formato":existing.DocumentState=="Stored"?"Ya verificado":existing.Prepared?"Ya enviado a verificación":"Trabajo ya iniciado";
            var button=PhysicalVisuals.Command(label,()=>CreateAndPrint(template),true,()=>!_busy&&existing is null);button.IsEnabled=!_busy&&existing is null;
            _choices.Children.Add(PhysicalVisuals.Panel(PlanningUi.Stack(PlanningUi.Text(template.Code+" · Rev. "+template.Revision,16),PlanningUi.Text(template.Method,13,true),button)));
        }
        var pending=_forms.Where(f=>f.State!="Voided"&&!f.Prepared&&MatchesPart(f)).ToArray();
        if(pending.Length>0)
        {
            var recovery=PlanningUi.Stack(_reason);foreach(var form in pending)recovery.Children.Add(PhysicalVisuals.Command("Reimprimir "+form.Method,()=>Print(form,true),enabledAfter:()=>!_busy));
            _choices.Children.Add(new Expander{Header="Reimprimir una hoja existente",Content=recovery,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch});
        }
        if(_choices.Children.Count==0)_choices.Children.Add(PlanningUi.Text("No hay plantillas aprobadas para esta prueba.",13,true));
    }
    private async Task CreateAndPrint(PhysicalTemplate template)
    {
        if(_busy)return;if(!_permissions().Contains(PhysicalPermissions.Forms,StringComparer.Ordinal)){_message.Text="Su usuario necesita permiso para generar formatos.";return;}
        if(_parts.Count>0&&SelectedPart is null||string.IsNullOrWhiteSpace(Component)){_message.Text="Seleccione la parte o indique el componente de la muestra.";return;}
        _busy=true;BuildChoices();
        try
        {
            var part=SelectedPart;var request=new PhysicalFormRequest(Guid.NewGuid(),_row.RunId!.Value,template.Family,template.Method,template.Id,Component,1,part is null?null:[part.Id]);
            var result=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Post,"forms",request,_lifetime.Token);
            if(result.IsSuccess&&result.Value is {Count:1} created)await PrintCore(created[0],false);else _message.Text=result.Error??"No se generó otra hoja.";
        }
        catch(OperationCanceledException)when(_disposed){ }
        finally{_busy=false;if(!_disposed){var feedback=_message.Text;await Load();_message.Text=feedback;}}
    }
    private async Task Print(PhysicalForm form,bool reprint)
    {
        if(_busy)return;if(reprint&&string.IsNullOrWhiteSpace(_reason.Text)){_message.Text="Indique el motivo para reimprimir la misma hoja.";return;}
        _busy=true;try{await PrintCore(form,reprint);}catch(OperationCanceledException)when(_disposed){ }finally{_busy=false;}
    }
    private async Task PrintCore(PhysicalForm form,bool reprint)
    {
        var file=await _api.PhysicalFile($"forms/{form.Id}/print",new PhysicalFormAction(Guid.NewGuid(),form.Version,reprint?_reason.Text:""),_lifetime.Token);
        if(!file.IsSuccess||file.Value is not {} bytes){_message.Text=file.Error??"No se pudo obtener la hoja. Reintente con la misma identificación.";return;}
        if(_disposed)return;var window=new PhysicalFormPrintWindow(bytes,_row.DisplayJob+" · "+form.Component);
        window.Submitted+=()=>{window.Close();if(!_disposed)Close();};_track(window);
        _message.Text="Hoja generada. Continúe con la impresora de Windows; el ensayo sigue pendiente.";
    }
    public void Dispose(){if(_disposed)return;_disposed=true;_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
}
