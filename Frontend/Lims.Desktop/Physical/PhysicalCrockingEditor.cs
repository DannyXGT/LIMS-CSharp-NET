using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalWorkWindow
{
    private readonly StackPanel _details=new(){Spacing=14};
    private static readonly string[] AatccGrades=["receivedDry","receivedWet","washedDry","washedWet"],IsoGrades=["fabricDry","fabricWet","printDry","printWet"];
    private void BuildEditor()
    {
        _editor.Children.Clear();_details.Children.Clear();_values.Clear();if(_selected is not {} form){UpdateCommands();return;}
        foreach(var (key,value) in form.Results)_values[key]=()=>value;
        var template=_templates.FirstOrDefault(t=>t.Id==form.TemplateId&&t.Sha256==form.TemplateSha256);
        _correctionTemplates=_templates.Where(t=>t.Approved&&t.Family==form.Family&&t.Method==form.Method).ToArray();
        _correctionTemplate.ItemsSource=_correctionTemplates.Select(t=>$"{t.Code} · Rev. {t.Revision} · {t.Method}").ToArray();_correctionTemplate.SelectedIndex=-1;
        _editor.Children.Add(PlanningUi.Text(form.Component,20));
        _editor.Children.Add(PlanningUi.Text(form.Method+(template is null?" · Captura parcial":$" · {template.Code} / Rev. {template.Revision}"),12,true));
        if(!CanEdit())_editor.Children.Add(new InfoBar{IsOpen=true,IsClosable=false,Severity=InfoBarSeverity.Informational,Message=_viewRun!=_row.RunId?"Consulta de una ejecución anterior.":!form.Prepared?"Esta hoja está pendiente de preparación. Puede consultarla; la captura se habilita al completar Preparación.":"Hoja emitida. La modificación requiere permiso y motivo de corrección."});
        var fields=(template?.Fields??(template is null?ProvisionalFields:template.RequiredFields.Concat(template.GradeFields)).Select(k=>new PhysicalField(k,k,"Datos del ensayo",template?.GradeFields.Contains(k,StringComparer.Ordinal)==true?"Grade":"Text",4000)).ToArray()).ToList();
        var grades=fields.Where(f=>f.Kind=="Grade").ToDictionary(f=>f.Key,StringComparer.Ordinal);
        var witnesses=fields.Where(f=>f.Key.Equals("referenceMaterial",StringComparison.OrdinalIgnoreCase)||f.Key.StartsWith("mrc",StringComparison.OrdinalIgnoreCase)||f.Label.Contains("testigo",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(witnesses.Length>0)
        {
            var controls=PlanningUi.Stack(PlanningUi.Text("Testigos utilizados",17),PlanningUi.Text("Registre las referencias empleadas en esta hoja.",12,true));controls.Spacing=10;
            foreach(var field in witnesses)controls.Children.Add(EditorField(field,form));
            _editor.Children.Add(PhysicalVisuals.Panel(controls,new Thickness(18)));
        }
        if(AatccGrades.All(grades.ContainsKey))GradeMatrix(form,grades,[("Recibido","receivedDry","receivedWet"),("Después de lavado","washedDry","washedWet")]);
        else if(IsoGrades.All(grades.ContainsKey))
        {
            var surface=form.SpecimenId is {} id?_identifiedParts.GetValueOrDefault(id)?.Surface:null;
            if(surface=="Fabric")GradeMatrix(form,grades,[("Fabric","fabricDry","fabricWet")]);
            else if(surface=="Print")GradeMatrix(form,grades,[("Print","printDry","printWet")]);
            else GradeMatrix(form,grades,[("Fabric","fabricDry","fabricWet"),("Print","printDry","printWet")]);
        }
        else foreach(var field in grades.Values)_editor.Children.Add(EditorField(field,form));
        _editor.Children.Add(PlanningUi.Text("Califique únicamente lo evaluado. Use N/A cuando corresponda; los resultados permanecen asociados a esta parte y hoja.",12,true));
        foreach(var key in form.Results.Keys.Where(k=>fields.All(f=>f.Key!=k)))fields.Add(new(key,key,"Datos conservados",MaxLength:4000));
        foreach(var group in fields.Where(f=>f.Kind!="Grade"&&!witnesses.Any(w=>w.Key==f.Key)).GroupBy(f=>f.Group,StringComparer.Ordinal))
        {
            var grid=new Grid{ColumnSpacing=16,RowSpacing=12};grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});var index=0;
            foreach(var field in group){if(index%2==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});var input=EditorField(field,form);Grid.SetRow(input,index/2);Grid.SetColumn(input,index++%2);grid.Children.Add(input);}
            var section=PlanningUi.Stack(PlanningUi.Text(group.Key,16),grid);section.Spacing=12;_details.Children.Add(PhysicalVisuals.Panel(section,new Thickness(18)));
        }
        if(_details.Children.Count==0)_details.Children.Add(PlanningUi.Text("Esta hoja no tiene datos adicionales de ensayo.",13,true));
        _dirty=false;UpdateCommands();
    }
    private void GradeMatrix(PhysicalForm form,Dictionary<string,PhysicalField> grades,IReadOnlyList<(string Label,string Dry,string Wet)> rows)
    {
        var grid=new Grid{ColumnSpacing=18,RowSpacing=12};grid.ColumnDefinitions.Add(new(){Width=new(1.3,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new(){Height=GridLength.Auto});var labels=new[]{"Condición / superficie","Frote seco","Frote húmedo"};for(var column=0;column<labels.Length;column++){var label=PlanningUi.Text(labels[column],12,true);Grid.SetColumn(label,column);grid.Children.Add(label);}
        for(var index=0;index<rows.Count;index++)
        {
            grid.RowDefinitions.Add(new(){Height=GridLength.Auto});var row=rows[index];var label=PlanningUi.Text(row.Label,14);label.VerticalAlignment=VerticalAlignment.Center;Grid.SetRow(label,index+1);grid.Children.Add(label);
            var dry=EditorInput(grades[row.Dry],form);var wet=EditorInput(grades[row.Wet],form);Grid.SetRow(dry,index+1);Grid.SetColumn(dry,1);Grid.SetRow(wet,index+1);Grid.SetColumn(wet,2);grid.Children.Add(dry);grid.Children.Add(wet);
        }
        var title=PlanningUi.Text("Solidez al frote",17);var section=PlanningUi.Stack(title,grid);section.Spacing=16;_editor.Children.Add(PhysicalVisuals.Panel(section,new Thickness(16)));
    }
    private StackPanel EditorField(PhysicalField definition,PhysicalForm form)
    {var field=PlanningUi.Stack(PlanningUi.Text(definition.Label,12,true),EditorInput(definition,form));field.Spacing=4;return field;}
    private Control EditorInput(PhysicalField definition,PhysicalForm form)
    {
        var key=definition.Key;Control input;
        if(definition.Kind=="Grade"||definition.Options is not null)
        {
            var combo=new ComboBox{ItemsSource=definition.Kind=="Grade"?definition.AllowNotApplicable?GradeOptionsWithNA:GradeOptions:definition.Options,SelectedItem=form.Results.GetValueOrDefault(key)??"",HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=36,MinWidth=100};
            combo.SelectionChanged+=(_,_)=>Edited();_values[key]=()=>combo.SelectedItem as string??"";input=combo;
        }
        else{var text=PlanningUi.Field("",form.Results.GetValueOrDefault(key),definition.MaxLength);text.Header=null;text.MinWidth=100;text.TextChanged+=(_,_)=>Edited();_values[key]=()=>text.Text;input=text;}
        input.IsEnabled=CanEdit();Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(input,definition.Label);return input;
    }
}
