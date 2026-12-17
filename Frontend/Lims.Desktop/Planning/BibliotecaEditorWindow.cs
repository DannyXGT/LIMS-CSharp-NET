using System.Security.Cryptography;
using System.Text;
using Lims.Contracts.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed class BibliotecaEditorWindow : Window
{
    private readonly PlanningApiClient _api;private readonly string _kind;private readonly BibliotecaEntry? _entry;
    private readonly TextBox _cas=PlanningUi.Field("CAS individuales (una línea por CAS; opcional: CAS | nombre)",max:16000);
    private readonly TextBox _alias=PlanningUi.Field("Nombre / alias verificado");
    private readonly TextBox _method=PlanningUi.Field("Método literal y edición");private readonly TextBox _buyer=PlanningUi.Field("Buyer (opcional)");private readonly TextBox _matrix=PlanningUi.Field("Matriz (opcional)");private readonly TextBox _package=PlanningUi.Field("Paquete verificado (opcional)");
    private readonly TextBox _vendor=PlanningUi.Field("Vendor (opcional)");
    private readonly TextBox _name=PlanningUi.Field("Nombre de Planificación");private readonly TextBox _lab=PlanningUi.Field("Laboratorio");private readonly TextBox _report=PlanningUi.Field("Reporte exacto (opcional; restringe la regla)");
    private readonly TextBox _reason=PlanningUi.Field("Motivo y evidencia de la decisión",max:2000);private readonly CheckBox _verified=new(){Content="Correspondencia química comprobada para este CAS"};
    private readonly ComboBox _decision=new(){Header="Decisión sobre el panel",ItemsSource=new[]{"REFERENCIA","APROBADO","RECHAZADO","REVOCADO"},SelectedIndex=0};private readonly TextBlock _message=PlanningUi.Text("",13,true);
    public BibliotecaEditorWindow(PlanningApiClient api,string kind,BibliotecaEntry? entry,bool canEdit)
    {
        _api=api;_kind=kind;_entry=entry;Title="Biblioteca · "+kind;_cas.AcceptsReturn=true;_cas.MinHeight=200;_name.Text=entry?.PlanningName??"";_lab.Text=entry?.Laboratory??"";
        var fields=PlanningUi.Stack(PlanningUi.Text(kind,22),PlanningUi.Text(entry?.TestName??"Identidad por CAS exacto",14,true));
        if(entry is null){fields.Children.Add(_cas);fields.Children.Add(_alias);fields.Children.Add(_verified);}
        else
        {
            if(kind=="Regla de clasificación"){fields.Children.Add(_name);fields.Children.Add(_lab);fields.Children.Add(_report);fields.Children.Add(PlanningUi.Row(_vendor,_package));}else{fields.Children.Add(_cas);fields.Children.Add(_decision);fields.Children.Add(PlanningUi.Row(_vendor,_package));}
            fields.Children.Add(PlanningUi.Row(_method,_buyer,_matrix));
        }
        fields.Children.Add(_reason);var save=PlanningUi.Button("Guardar nueva versión / decisión",Save,true);save.IsEnabled=canEdit;fields.Children.Add(save);fields.Children.Add(_message);
        Content=new ScrollViewer{Content=fields,Padding=new Thickness(24)};ConsultationVisuals.FitWindow(this,1100,800);
    }
    private async Task Save()
    {
        PlanningCall<object> result;
        if(_entry is null)result=await _api.BibliotecaAlias(new(_cas.Text.Trim(),_alias.Text,_reason.Text,_verified.IsChecked==true),CancellationToken.None);
        else if(_kind=="Regla de clasificación")result=await _api.BibliotecaRule(new(_entry.TestName,_name.Text,_lab.Text,_reason.Text,PlanningUi.Optional(_method.Text),PlanningUi.Optional(_buyer.Text),PlanningUi.Optional(_matrix.Text),PlanningUi.Optional(_report.Text),Vendor:PlanningUi.Optional(_vendor.Text),PackageCode:PlanningUi.Optional(_package.Text)),CancellationToken.None);
        else
        {
            var cas=_cas.Text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(line=>line.Split('|',2,StringSplitOptions.TrimEntries))
                .Select(parts=>new BibliotecaCas(parts[0],parts.Length>1?parts[1]:parts[0],_reason.Text,"CONFIRMACION_LAB")).DistinctBy(c=>c.Cas).OrderBy(c=>c.Cas,StringComparer.Ordinal).ToArray();
            var signature=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';',cas.Select(c=>c.Cas)))));
            var decision=new BibliotecaDecision(signature,_entry.TestName,PlanningUi.Optional(_buyer.Text),PlanningUi.Optional(_method.Text),PlanningUi.Optional(_matrix.Text),PlanningUi.Optional(_package.Text),(string)_decision.SelectedItem,_reason.Text,Vendor:PlanningUi.Optional(_vendor.Text));
            result=await _api.BibliotecaPanel(new(decision,cas),CancellationToken.None);
        }
        _message.Text=result.IsSuccess?"Decisión guardada con usuario, fecha y evidencia. Los JOB existentes requieren recálculo explícito.":result.Error??"No se pudo guardar. Revise los datos.";
    }
}
