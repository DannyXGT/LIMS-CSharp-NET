using System.Security.Cryptography;
using System.Text;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Text;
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
    private readonly InfoBar _feedback=new(){IsOpen=false};
    public BibliotecaEditorWindow(PlanningApiClient api,string kind,BibliotecaEntry? entry,bool canEdit)
    {
        _api=api;_kind=kind;_entry=entry;Title="Biblioteca · "+kind;_cas.AcceptsReturn=entry is not null;_cas.MinHeight=entry is null?40:160;_name.Text=entry?.PlanningName??"";_lab.Text=entry?.Laboratory??"";_reason.AcceptsReturn=true;_reason.MinHeight=90;
        var layout=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);layout.Padding=new Thickness(24);layout.RowSpacing=16;layout.Background=PlanningUi.Brush("LimsBackgroundBrush");
        var eyebrow=PlanningUi.Text("BIBLIOTECA MAESTRA  /  NUEVA DECISIÓN",11,true);eyebrow.CharacterSpacing=60;
        var heading=PlanningUi.Text(kind,24);heading.FontWeight=FontWeights.SemiBold;PlanningUi.Place(layout,PlanningUi.Stack(eyebrow,heading,PlanningUi.Text(entry?.TestName??"Documenta una identidad química y su fuente verificable.",13,true)),0);_feedback.Content=_message;PlanningUi.Place(layout,_feedback,1);
        Grid Pair(FrameworkElement left,FrameworkElement right){var grid=new Grid{ColumnSpacing=16};grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});grid.Children.Add(left);Grid.SetColumn(right,1);grid.Children.Add(right);return grid;}
        Border Section(string title,params UIElement[] controls){var text=PlanningUi.Text(title,15);text.FontWeight=FontWeights.SemiBold;var stack=PlanningUi.Stack(text);foreach(var control in controls)stack.Children.Add(control);return PlanningUi.Surface(stack);}
        var fields=PlanningUi.Stack();
        if(entry is null){_cas.Header="CAS exacto";fields.Children.Add(Section("Identidad y alias",Pair(_cas,_alias),_verified));}
        else
        {
            if(kind=="Regla de clasificación")fields.Children.Add(Section("Clasificación de Planificación",Pair(_name,_lab),_report));
            else fields.Children.Add(Section("Composición del panel",_cas,_decision));
            fields.Children.Add(Section("Contexto de aplicación",Pair(_method,_matrix),Pair(_buyer,_vendor),_package,PlanningUi.Text("Completa solo el contexto acreditado por la fuente. Un campo vacío no establece un paquete ni una matriz.",12,true)));
        }
        fields.Children.Add(Section("Motivo y evidencia",_reason));fields.IsHitTestVisible=canEdit;PlanningUi.Place(layout,new ScrollViewer{Content=fields,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,8,0)},2);
        var save=PlanningUi.Button("Guardar decisión",Save,true);save.IsEnabled=canEdit;var cancel=PlanningUi.Button("Cerrar",()=>{Close();return Task.CompletedTask;});var footer=PlanningUi.Split(PlanningUi.Row(new LimsIcon{Icon=LimsIconKind.Traceability,Size=16},PlanningUi.Text("Se conservan el usuario, la fecha y la versión anterior.",12,true)),PlanningUi.Row(cancel,save));PlanningUi.Place(layout,footer,3);
        Content=layout;ConsultationVisuals.FitWindow(this,1000,820);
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
        _feedback.Severity=result.IsSuccess?InfoBarSeverity.Success:InfoBarSeverity.Error;_message.Text=result.IsSuccess?"Decisión guardada con usuario, fecha y evidencia. Los JOB existentes requieren recálculo explícito.":result.Error??"No se pudo guardar. Revise los datos.";_feedback.IsOpen=true;
    }
}
