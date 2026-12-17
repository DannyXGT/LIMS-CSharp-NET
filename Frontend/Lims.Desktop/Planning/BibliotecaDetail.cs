using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed partial class BibliotecaView
{
    private static Border Section(string title,string caption,UIElement content)
    {
        var stack=PlanningUi.Stack(Label(title,15,true),Label(caption,12),content);stack.Margin=new Thickness(18);stack.Spacing=10;return Card(stack);
    }
    private static string Read(string json,params string[] keys)
    {
        try{using var doc=JsonDocument.Parse(json);if(doc.RootElement.ValueKind!=JsonValueKind.Object)return json;foreach(var key in keys)if(doc.RootElement.TryGetProperty(key,out var value)&&value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)&&!string.IsNullOrWhiteSpace(value.ToString()))return value.ToString();return "";}catch(JsonException){return json;}
    }
    private static UIElement CasTable(IReadOnlyList<BibliotecaCas> items)
    {
        if(items.Count==0)return Label("No hay CAS individuales documentados para este ensayo.",13);
        var rows=PlanningUi.Stack();rows.Spacing=0;
        var header=Columns(new(135),new(1,GridUnitType.Star),new(135));header.Padding=new Thickness(12,8,12,8);header.Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush");Put(header,Eyebrow("CAS"),0);Put(header,Eyebrow("SUSTANCIA / IDENTIDAD"),1);Put(header,Eyebrow("EVIDENCIA"),2);rows.Children.Add(header);
        foreach(var cas in items)
        {
            var row=Columns(new(135),new(1,GridUnitType.Star),new(135));row.Padding=new Thickness(12,10,12,10);row.BorderBrush=PlanningUi.Brush("LimsBorderBrush");row.BorderThickness=new Thickness(0,0,0,1);var identity=Text(cas.Cas);Put(row,identity,0);Put(row,Text(cas.Name),1);Put(row,Label(cas.Category=="IDENTIDAD_SOLO"?"Identidad":cas.Category=="OBSERVADO"?"Observado":"Documentada",12),2);rows.Children.Add(row);
        }
        return rows;
    }
    private async Task EditDetail(BibliotecaEntry entry)
    {
        var response=await _api.BibliotecaDetail(entry.Code,CancellationToken.None);if(!response.IsSuccess||response.Value is not{} detail){_feedback.Severity=InfoBarSeverity.Error;_message.Text=response.Error??"No se pudo abrir el ensayo.";return;}entry=detail.Entry;
        var planning=PlanningUi.Field("Nombre de Planificación",entry.PlanningName);var laboratory=PlanningUi.Field("Laboratorio",entry.Laboratory);var reason=PlanningUi.Field("Motivo y fuente del cambio",max:2000);reason.AcceptsReturn=true;reason.MinHeight=80;planning.IsReadOnly=!CanEdit;laboratory.IsReadOnly=!CanEdit;reason.IsReadOnly=!CanEdit;
        var fields=Columns(new(2,GridUnitType.Star),new(1,GridUnitType.Star));Put(fields,planning,0);Put(fields,laboratory,1);
        var validation=new InfoBar{IsOpen=false,IsClosable=false,Severity=InfoBarSeverity.Error};
        var general=PlanningUi.Stack(validation,Section("Clasificación operativa","Este nombre y laboratorio se utilizan en Planificación y Report List.",PlanningUi.Stack(fields,reason)),
            Section("Publicación y trazabilidad","Cada cambio crea una versión y conserva sus valores anteriores.",Label("La publicación se aplica a nuevas solicitudes. Para modificar registros existentes utiliza Actualizar JOB abiertos y revisa las diferencias. Los cerrados se conservan.",13)));
        if(CanEdit)
        {
            var commands=new StackPanel{Spacing=8};commands.Children.Add(Action("Añadir CAS o alias verificado",LimsIconKind.Add,Alias));commands.Children.Add(Action("Crear versión de panel",LimsIconKind.Edit,()=>Panel(detail)));commands.Children.Add(Action("Definir regla por contexto",LimsIconKind.Filter,()=>Rule(entry)));
            general.Children.Add(Section("Reglas e identidad química","Las decisiones requieren un motivo y su evidencia.",commands));
        }
        var methods=PlanningUi.Stack();foreach(var json in detail.Methods)
        {
            var method=Read(json,"metodo_literal","metodo","method","metodo_resumen");var source=Read(json,"fuente_evidencia","fuente","source");methods.Children.Add(Section(method.Length>0?method:"Método documentado",source.Length>0?source:"Se conserva la edición y el literal de la fuente.",Label(Read(json,"observaciones","normativa","edition"),12)));
        }
        if(methods.Children.Count==0)methods.Children.Add(Section("Sin método documentado","Aún no hay un método acreditado para este ensayo.",Label("La clasificación operativa no confirma un método analítico.",13)));
        var panels=PlanningUi.Stack();foreach(var group in detail.Observations.GroupBy(o=>string.Join(';',o.Cas.Select(c=>c.Cas).Order(StringComparer.Ordinal))))
        {
            var reports=group.Select(o=>BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).Count();var contexts=string.Join(" · ",group.Select(o=>string.Join(" / ",new[]{o.Context.Buyer,o.Context.TestMethod,o.Context.Matrix}.Where(s=>!string.IsNullOrWhiteSpace(s)))).Distinct(StringComparer.Ordinal));
            panels.Children.Add(Section($"{group.First().Cas.Count} CAS · panel observado",$"{reports} reportes independientes · {group.Count()} observaciones · {contexts}",CasTable(group.First().Cas)));
        }
        foreach(var reference in detail.ReferencePanels??[])panels.Children.Add(Section($"Referencia · {reference.Code}",string.Join(" · ",new[]{reference.Context.Buyer,reference.Context.TestMethod,"Sin aprobación técnica"}.Where(s=>!string.IsNullOrWhiteSpace(s))),CasTable(reference.Cas)));
        foreach(var decision in detail.Decisions)panels.Children.Add(Section("Decisión · "+decision.Decision,decision.Reason,Label(string.Join(" · ",new[]{decision.Buyer,decision.Method,decision.Matrix}.Where(s=>!string.IsNullOrWhiteSpace(s))),12)));
        if(panels.Children.Count==0)panels.Children.Add(Section("Sin panel acreditado","No hay un conjunto de CAS documentado para este contexto.",Label("Incorpora evidencia histórica o una confirmación del laboratorio para añadir un panel.",13)));
        var evidence=PlanningUi.Stack();foreach(var observation in detail.Observations)
        {
            var context=observation.Context;var source=observation.SourceType switch{"RESULTADO_AFIRM"=>"Resultados AFIRM","PARAMETROS_TIPS"=>"Parámetros TIPS","CONFIRMACION_LAB"=>"Confirmación del laboratorio",_=>observation.SourceType};
            var facts=PlanningUi.Stack(Label($"Muestra {context.LineId} · {observation.Cas.Count} CAS · {context.TestMethod??"Método sin acreditar"}",13),Label(string.Join(" · ",new[]{context.Buyer,context.Vendor,context.Matrix,context.PackageCode}.Where(s=>!string.IsNullOrWhiteSpace(s))),12));
            if(!string.IsNullOrWhiteSpace(observation.SourceRow))facts.Children.Add(new Expander{Header="Consultar fila de origen",HorizontalAlignment=HorizontalAlignment.Stretch,Content=new ScrollViewer{MaxHeight=200,Content=Text(observation.SourceRow)}});evidence.Children.Add(Section(context.ReportNo,source,facts));
        }
        if(evidence.Children.Count==0)evidence.Children.Add(Section("Sin observaciones históricas","El catálogo operativo y las observaciones de laboratorio se documentan por separado.",Label("Puedes incorporar nuevos AFIRM, parámetros TIPS o confirmaciones acreditadas desde Administrar.",13)));
        var changes=PlanningUi.Stack();foreach(var change in detail.History)
        {
            var action=Read(change,"accion","action","type");var title=action switch{"CatalogueImported"=>"Catálogo publicado","ClassificationPublished"=>"Clasificación actualizada","Activation"=>"Estado operativo actualizado","AliasVerified"=>"Alias verificado",_=>action.Length>0?action:"Versión publicada"};
            var date=Read(change,"fecha","created_at","at");if(DateTimeOffset.TryParse(date,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var timestamp))date=timestamp.ToString("dd/MM/yyyy HH:mm",System.Globalization.CultureInfo.CurrentCulture);
            var actor=Read(change,"usuario","actor","actor_id");var explanation=Read(change,"motivo","reason");var facts=PlanningUi.Stack(Label(explanation.Length>0?explanation:"Se conservan la versión y la evidencia de origen.",13));
            var beforeData=Read(change,"antes","before");var afterData=Read(change,"despues","after");var before=beforeData.StartsWith('{')?Read(beforeData,"planningName","PlanningName"):"";var after=afterData.StartsWith('{')?Read(afterData,"planningName","PlanningName"):"";if(before.Length>0||after.Length>0)facts.Children.Add(Label($"{before} → {after}",13,true));
            changes.Children.Add(Section(title,string.Join(" · ",new[]{date,actor.Length>0?"Usuario "+actor:""}.Where(s=>s.Length>0)),facts));
        }
        if(changes.Children.Count==0)changes.Children.Add(Label("No hay cambios posteriores documentados.",13));
        var pivot=new Pivot{Margin=new Thickness(-12,0,-12,0)};
        void Tab(string title,UIElement content)=>pivot.Items.Add(new PivotItem{Header=Label(title,13,true),Content=new ScrollViewer{Content=content,Padding=new Thickness(0,12,8,12),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        Tab("General",general);Tab("Métodos",methods);Tab("Analitos / CAS",Section($"{detail.Cas.Count} identidades documentadas","La identidad química no confirma sustancias solicitadas ni resultados medidos.",CasTable(detail.Cas)));Tab("Paneles",panels);Tab("Evidencia",evidence);Tab("Cambios",changes);
        var heading=PlanningUi.Stack(Eyebrow($"{entry.Code}  /  VERSIÓN {entry.Version}"),Label(entry.TestName,22,true));heading.Spacing=6;
        var width=Math.Max(560,Math.Min(1100,XamlRoot.Size.Width-96));var height=Math.Max(300,Math.Min(570,XamlRoot.Size.Height-260));pivot.Width=width-48;pivot.Height=height;
        var dialog=new ContentDialog{XamlRoot=XamlRoot,Title=heading,Content=pivot,CloseButtonText="Cerrar",PrimaryButtonText=CanEdit?"Publicar clasificación":"",MaxWidth=width};dialog.Resources["ContentDialogMaxWidth"]=width;ThemeDialog(dialog);
        var published=false;
        dialog.PrimaryButtonClick+=async(_,args)=>
        {
            var deferral=args.GetDeferral();args.Cancel=true;dialog.IsPrimaryButtonEnabled=false;
            try
            {
                if(string.IsNullOrWhiteSpace(planning.Text)||string.IsNullOrWhiteSpace(laboratory.Text)||string.IsNullOrWhiteSpace(reason.Text))
                {validation.Message="Completa el nombre, el laboratorio y el motivo con su fuente antes de publicar.";validation.IsOpen=true;pivot.SelectedIndex=0;return;}
                var result=await _api.PublishBiblioteca(entry.Code,new(entry.Version,planning.Text,laboratory.Text,reason.Text),CancellationToken.None);
                if(result.IsSuccess){published=true;args.Cancel=false;}else{validation.Message=result.Error??"No se pudo publicar. Los campos se conservan para corregir o reintentar.";validation.IsOpen=true;pivot.SelectedIndex=0;}
            }
            finally{dialog.IsPrimaryButtonEnabled=CanEdit;deferral.Complete();}
        };
        await dialog.ShowAsync();if(published){_feedback.Severity=InfoBarSeverity.Success;_message.Text="Clasificación publicada. Puedes revisar ahora la actualización de JOB abiertos.";_feedback.IsOpen=true;await Load();}
    }
}
