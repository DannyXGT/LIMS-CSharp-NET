using System.Globalization;
using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.System;

namespace Lims.Desktop.Physical;

public sealed class PhysicalWorkWindow:Window,IDisposable
{
    private static readonly string[] TemplatePlaceholder=["Sin plantilla oficial · captura parcial"];
    private static readonly string[] GradeOptions=["","1","1-2","2","2-3","3","3-4","4","4-5","5"];
    private static readonly string[] GradeOptionsWithNA=[..GradeOptions,"N/A"];
    private static readonly string[] ProvisionalFields=["Dry Staining · Warp","Wet Staining · Warp","Dry Staining · Fill","Wet Staining · Fill","Condición (As Received / After Wash)","Pesos de algodón (captura manual)","Acondicionamiento (captura manual)","Equipo","Material de referencia","Responsable","Fecha del ensayo","Observaciones"];
    private static string StateLabel(string value)=>value switch{"Draft"=>"En captura","Issued"=>"Emitido","Voided"=>"Anulado","Pending"=>"Sin reporte","Stored"=>"Almacenado","Failed"=>"Error de generación",_=>value};
    private readonly PlanningApiClient _api;private PhysicalRow _row;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Action<PhysicalRow> _updated;
    private bool _disposed;
    private readonly CancellationTokenSource _lifetime=new();private readonly ListView _forms=new(){SelectionMode=ListViewSelectionMode.Extended,MinWidth=260};
    private readonly StackPanel _editor=new(){Spacing=8},_reports=new(){Spacing=6};private readonly TextBlock _message=PlanningUi.Text("",12,true),_summary=PlanningUi.Text("",13,true);
    private readonly ComboBox _family=new(){Header="Familia",ItemsSource=new[]{"ISO","AATCC"},MinWidth=105},_template=new(){Header="Plantilla / método confirmado",MinWidth=240};
    private readonly TextBox _method=PlanningUi.Field("Método normativo de la worksheet",max:150),_component=PlanningUi.Field("Componente examinado",max:150),_reason=PlanningUi.Field("Motivo de reimpresión / corrección",max:2000);
    private readonly NumberBox _quantity=new(){Header="Cantidad",Value=1,Minimum=1,Maximum=100,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact,Width=100};
    private readonly ComboBox _runSelector=new(){Header="Ejecución / historial",MinWidth=220};private IReadOnlyList<PhysicalRunSummary> _runs=[];private Guid _viewRun;private bool _loadingRuns;
    private readonly ComboBox _sticker=new(){Header="Identificación a reimprimir",MinWidth=150};private IReadOnlyList<PhysicalSticker> _stickers=[];
    private readonly Dictionary<string,Func<string>> _values=new(StringComparer.Ordinal);private IReadOnlyList<PhysicalTemplate> _templates=[];private IReadOnlyList<PhysicalForm> _items=[];private PhysicalForm? _selected;private bool _dirty,_selecting;
    public PhysicalWorkWindow(PlanningApiClient api,PhysicalRow row,Func<IReadOnlyList<string>> permissions,Action<PhysicalRow> updated)
    {
        _api=api;_row=row;_viewRun=row.RunId!.Value;_permissions=permissions;_updated=updated;Title=$"CROCKING · {row.Job}";ConsultationVisuals.FitWindow(this,1240,780);
        var layout=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);layout.Padding=new Thickness(16);layout.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(layout,PlanningUi.Stack(PlanningUi.Text($"{row.Job} · {row.Test} · Ejecución {row.RunNumber}",21),_summary),0);
        var add=Action("Agregar formatos…",()=>Task.CompletedTask,PhysicalPermissions.Forms);
        var formPanel=PlanningUi.Stack(PlanningUi.Text("Generar formatos de CROCKING",18),PlanningUi.Row(_family,_quantity),_method,_template,_component,Action("Generar formatos",Create,PhysicalPermissions.Forms),Action("Vincular plantilla al formato seleccionado",BindTemplate,PhysicalPermissions.Correct));formPanel.Width=430;
        add.Flyout=new Flyout{Content=new ScrollViewer{Content=formPanel,MaxHeight=510}};
        PlanningUi.Place(layout,PlanningUi.Row(_runSelector,add),1);
        var split=new Grid{ColumnSpacing=16};split.ColumnDefinitions.Add(new(){Width=new(300)});split.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        var left=PlanningUi.Rows(new(1,GridUnitType.Star),GridLength.Auto);PlanningUi.Place(left,_forms,0);PlanningUi.Place(left,PlanningUi.Stack(Action("Preparar formatos seleccionados",Prepare,PhysicalPermissions.Prepare),PlanningUi.Button("Historial",History),_reason),1);split.Children.Add(left);
        var right=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));var operations=PlanningUi.Row(Action("Guardar parcial",Save,PhysicalPermissions.Verify),Action("Emitir / Reintentar reporte",Issue,PhysicalPermissions.Verify),Action("Imprimir formato",PrintForm,PhysicalPermissions.Forms),Action("Anular sin usar",Void,PhysicalPermissions.Correct));
        PlanningUi.Place(right,new ScrollViewer{Content=operations,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled},0);PlanningUi.Place(right,new ScrollViewer{Content=PlanningUi.Stack(_editor,PlanningUi.Text("Versiones documentales",16),_reports),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},1);Grid.SetColumn(right,1);split.Children.Add(right);PlanningUi.Place(layout,split,2);
        PlanningUi.Place(layout,PlanningUi.Stack(PlanningUi.Row(_sticker,Action("Reimprimir sticker",ReprintSticker,PhysicalPermissions.Stickers),Action("Sticker adicional",AdditionalSticker,PhysicalPermissions.Stickers),Action("Repetir ensayo",Repeat,PhysicalPermissions.Correct),PlanningUi.Button("Actualizar",Load)),_message),3);Content=layout;
        _family.SelectedIndex=-1;
        _runSelector.SelectionChanged+=async(_,_)=>{if(_loadingRuns||_runSelector.SelectedIndex<0)return;if(_dirty){_message.Text="Guarde los cambios antes de cambiar de ejecución.";_loadingRuns=true;_runSelector.SelectedIndex=_runs.ToList().FindIndex(r=>r.Id==_viewRun);_loadingRuns=false;return;}_viewRun=_runs[_runSelector.SelectedIndex].Id;_selected=null;await Load();};
        _template.SelectionChanged+=(_,_)=>{if(_template.SelectedIndex>0){var selected=_templates[_template.SelectedIndex-1];_family.SelectedItem=selected.Family;_method.Text=selected.Method;}};
        _forms.SelectionChanged+=async(_,_)=>
        {
            if(_selecting||_forms.SelectedItem is not string label)return;var index=_forms.Items.IndexOf(label);if(index<0||index>=_items.Count)return;
            if(_dirty&&!await PlanningUi.Confirm(layout.XamlRoot,"Cambiar de formato","Hay resultados sin guardar. ¿Descartar estos cambios?")){_selecting=true;_forms.SelectedIndex=_items.ToList().FindIndex(f=>f.Id==_selected?.Id);_selecting=false;return;}
            _selected=_items[index];_dirty=false;BuildEditor();await LoadReports();
        };
        layout.Loaded+=async(_,_)=>await Load();
        AppWindow.Closing+=(sender,args)=>{if(!_dirty)return;args.Cancel=true;_=Safe(ConfirmClose);};Closed+=(_,_)=>Dispose();
    }
    private async Task ConfirmClose(){if(Content?.XamlRoot is {} root&&await PlanningUi.Confirm(root,"Cerrar editor","Hay resultados sin guardar. ¿Descartarlos y cerrar?")){_dirty=false;Close();}}
    private Button Action(string text,Func<Task> action,string permission){var button=PlanningUi.Button(text,async()=>{if(_permissions().Contains(permission,StringComparer.Ordinal))await Safe(action);else _message.Text="Permiso revocado.";});button.IsEnabled=_permissions().Contains(permission,StringComparer.Ordinal);return button;}
    private async Task Safe(Func<Task> operation){if(_disposed)return;try{await operation();}catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }catch(ObjectDisposedException)when(_disposed){ }}
    private Task Load()=>Safe(LoadCore);
    private async Task LoadCore()
    {
        var runs=await _api.Physical<IReadOnlyList<PhysicalRunSummary>>(HttpMethod.Get,$"executions/{_row.ExecutionId}/runs",null,_lifetime.Token);_runs=runs.Value??[];_loadingRuns=true;_runSelector.ItemsSource=_runs.Select(r=>$"Ejecución {r.Number} · {r.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd}").ToArray();_runSelector.SelectedIndex=_runs.ToList().FindIndex(r=>r.Id==_viewRun);_loadingRuns=false;
        var stickers=await _api.Physical<IReadOnlyList<PhysicalSticker>>(HttpMethod.Get,$"runs/{_viewRun}/stickers",null,_lifetime.Token);_stickers=stickers.Value??[];_sticker.ItemsSource=_stickers.Select(s=>s.Barcode).ToArray();_sticker.SelectedIndex=_stickers.Count==1?0:-1;
        var templates=await _api.Physical<IReadOnlyList<PhysicalTemplate>>(HttpMethod.Get,"templates",null,_lifetime.Token);_templates=templates.Value??[];
        _template.ItemsSource=TemplatePlaceholder.Concat(_templates.Select(t=>$"{t.Code} · {t.Revision} · {t.Method}")).ToArray();_template.SelectedIndex=0;
        var result=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Get,$"runs/{_viewRun}/forms",null,_lifetime.Token);
        if(!result.IsSuccess){_message.Text=result.Error??"No se pudieron cargar los formatos.";return;}
        var previous=_selected?.Id;_items=result.Value??[];_selecting=true;_forms.ItemsSource=_items.Select(f=>$"{f.Component} · {f.Family} · {f.Method}\n{f.Id.ToString("N")[..8]} · {StateLabel(f.State)} · {(f.Prepared?"Preparado":"Pendiente")} · {StateLabel(f.DocumentState)}").ToArray();_forms.SelectedIndex=previous is {} previousId?_items.ToList().FindIndex(f=>f.Id==previousId):-1;_selecting=false;
        _summary.Text=$"{_items.Count(f=>f.State!="Voided")} formatos activos · {_items.Count(f=>f.DocumentState=="Stored")} con reporte almacenado · Seleccione explícitamente el formato";
        if(previous is {} id&&_items.Any(f=>f.Id==id)){_selected=_items.Single(f=>f.Id==id);BuildEditor();await LoadReports();}
        else{_selected=null;_editor.Children.Clear();_reports.Children.Clear();}
        await RefreshRow();
    }
    private async Task RefreshRow()
    {
        var page=await _api.Physical<PhysicalPage>(HttpMethod.Get,$"programming?IncludeInactive=true&ExecutionId={_row.ExecutionId}",null,_lifetime.Token);
        if(page.Value?.Items is {Count:>0} rows){var row=rows[0];_row=row;_updated(row);}
    }
    private async Task Create()
    {
        if(_family.SelectedItem is not string family){_message.Text="Seleccione la familia y el método consultando la worksheet.";return;}var run=_viewRun;
        var template=_template.SelectedIndex>0?_templates[_template.SelectedIndex-1].Id:"";
        var request=new PhysicalFormRequest(Guid.NewGuid(),run,family,_method.Text,template,_component.Text,(int)_quantity.Value);
        var response=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Post,"forms",request,_lifetime.Token);_message.Text=response.IsSuccess?"Formatos registrados. La preparación sigue pendiente.":response.Error??"No se guardó.";if(response.IsSuccess)await Load();
    }
    private void BuildEditor()
    {
        _editor.Children.Clear();_values.Clear();if(_selected is not {} form)return;
        _editor.Children.Add(PlanningUi.Text($"{form.Family} · {form.Method} · {form.Component} · Rev. resultados {form.Version}",16));
        var template=_templates.FirstOrDefault(t=>t.Id==form.TemplateId&&t.Sha256==form.TemplateSha256);
        if(template is null)_editor.Children.Add(PlanningUi.Text("Captura parcial: falta confirmar el formato oficial y sus requisitos. No se permite emitir un reporte definitivo.",12,true));
        var keys=(template is null?ProvisionalFields:template.Fields is {} defined?defined.Select(f=>f.Key):template.RequiredFields.Concat(template.GradeFields)).Concat(form.Results.Keys).Distinct(StringComparer.Ordinal);
        var matrix=new Grid{ColumnSpacing=12,RowSpacing=6};matrix.ColumnDefinitions.Add(new(){Width=new(270)});matrix.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});int index=0;
        string? group=null;
        foreach(var key in keys)
        {
            var definition=template?.Fields?.FirstOrDefault(f=>f.Key==key);
            if(definition is not null&&group!=definition.Group){group=definition.Group;matrix.RowDefinitions.Add(new(){Height=GridLength.Auto});var heading=PlanningUi.Text(group,15);heading.Margin=new Thickness(0,8,0,2);Grid.SetRow(heading,index++);Grid.SetColumnSpan(heading,2);matrix.Children.Add(heading);}
            matrix.RowDefinitions.Add(new(){Height=GridLength.Auto});var label=PlanningUi.Text(definition?.Label??key,13);Grid.SetRow(label,index);matrix.Children.Add(label);FrameworkElement field;
            if(template?.GradeFields.Contains(key,StringComparer.Ordinal)==true||template is null&&key.StartsWith("Dry Staining",StringComparison.Ordinal)||template is null&&key.StartsWith("Wet Staining",StringComparison.Ordinal))
            {
                var combo=new ComboBox{ItemsSource=definition?.AllowNotApplicable==true?GradeOptionsWithNA:GradeOptions,SelectedItem=form.Results.GetValueOrDefault(key)??"",MinWidth=150};combo.SelectionChanged+=(_,_)=>_dirty=true;_values[key]=()=>combo.SelectedItem as string??"";field=combo;
            }
            else if(definition?.Options is {} options){var combo=new ComboBox{ItemsSource=options,SelectedItem=form.Results.GetValueOrDefault(key)??"",MinWidth=150};combo.SelectionChanged+=(_,_)=>_dirty=true;_values[key]=()=>combo.SelectedItem as string??"";field=combo;}
            else{var input=PlanningUi.Field("",form.Results.GetValueOrDefault(key),definition?.MaxLength??4000);input.TextChanged+=(_,_)=>_dirty=true;_values[key]=()=>input.Text;field=input;}
            field.IsHitTestVisible=_permissions().Contains(PhysicalPermissions.Verify,StringComparer.Ordinal);Grid.SetRow(field,index++);Grid.SetColumn(field,1);matrix.Children.Add(field);
        }
        _editor.Children.Add(matrix);var custom=PlanningUi.Field("Campo adicional de la worksheet",max:100);
        _editor.Children.Add(PlanningUi.Row(custom,PlanningUi.Button("Añadir campo",()=>{if(!string.IsNullOrWhiteSpace(custom.Text)&&!_values.ContainsKey(custom.Text)){var key=custom.Text;var input=PlanningUi.Field(key,max:4000);input.TextChanged+=(_,_)=>_dirty=true;_values[key]=()=>input.Text;_editor.Children.Insert(_editor.Children.Count-1,input);_dirty=true;}return Task.CompletedTask;})));
        _dirty=false;
    }
    private async Task Save()
    {
        if(_selected is not {} form){_message.Text="Seleccione un formato.";return;}
        var values=_values.ToDictionary(p=>p.Key,p=>p.Value(),StringComparer.Ordinal);var request=new PhysicalResultSave(Guid.NewGuid(),form.Version,values,_reason.Text);
        var result=await _api.Physical<PhysicalForm>(HttpMethod.Put,$"forms/{form.Id}/results",request,_lifetime.Token);_message.Text=result.IsSuccess?"Resultados persistidos en el servidor.":result.Error??"No se guardó.";
        if(result.Value is {} saved){_selected=saved;_dirty=false;await Load();}
    }
    private async Task Issue()
    {
        if(_dirty){_message.Text="Guarde los resultados antes de emitir.";return;}if(_selected is not {} form)return;
        var result=await _api.Physical<PhysicalReport>(HttpMethod.Post,$"forms/{form.Id}/issue",new PhysicalFormAction(Guid.NewGuid(),form.Version,_reason.Text),_lifetime.Token);
        _message.Text=result.IsSuccess?result.Value?.State=="Stored"?"Reporte almacenado y huella verificada.":result.Value?.Error??"Generación pendiente.":result.Error??"No se emitió.";if(result.IsSuccess)await Load();
    }
    private async Task BindTemplate()
    {
        if(_selected is not {} form||_template.SelectedIndex<1){_message.Text="Seleccione un formato y su plantilla aprobada.";return;}
        var result=await _api.Physical<PhysicalForm>(HttpMethod.Post,$"forms/{form.Id}/template",new PhysicalTemplateBind(Guid.NewGuid(),form.Version,_templates[_template.SelectedIndex-1].Id,_reason.Text),_lifetime.Token);
        _message.Text=result.IsSuccess?"Plantilla vinculada con auditoría; se conservaron los resultados.":result.Error??"No se vinculó.";if(result.IsSuccess){_selected=result.Value;await Load();}
    }
    private Task LoadReports()=>Safe(LoadReportsCore);
    private async Task LoadReportsCore()
    {
        _reports.Children.Clear();if(_selected is not {} form)return;
        var response=await _api.Physical<IReadOnlyList<PhysicalReport>>(HttpMethod.Get,$"forms/{form.Id}/reports",null,_lifetime.Token);
        foreach(var report in response.Value??[])
        {
            var label=PlanningUi.Text($"Revisión {report.Revision} · resultados v{report.ResultVersion} · {StateLabel(report.State)} · {report.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd HH:mm}",12,true);
            _reports.Children.Add(PlanningUi.Stack(label,PlanningUi.Row(PlanningUi.Button("Abrir PDF existente",()=>OpenReport(report,false)),PlanningUi.Button("Abrir XLSX existente",()=>OpenReport(report,true)))));
        }
    }
    private async Task OpenReport(PhysicalReport report,bool xlsx)
    {var result=await _api.PhysicalFile($"reports/{report.Id}/file?xlsx={xlsx}",null,_lifetime.Token);await OpenFile(result,$"{report.Id:N}."+(xlsx?"xlsx":"pdf"));}
    private async Task OpenFile(PlanningCall<byte[]> result,string name)
    {
        if(!result.IsSuccess||result.Value is not {} bytes){_message.Text=result.Error??"Archivo no disponible.";return;}
        var directory=Path.Combine(Path.GetTempPath(),"LIMS-physical-documents");Directory.CreateDirectory(directory);var path=Path.Combine(directory,name);await File.WriteAllBytesAsync(path,bytes,_lifetime.Token);await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path));
    }
    private async Task PrintForm()
    {if(_selected is not {} form)return;var result=await _api.PhysicalFile($"forms/{form.Id}/print",new PhysicalFormAction(Guid.NewGuid(),form.Version,_reason.Text),_lifetime.Token);await OpenFile(result,$"Formato-{form.Id:N}.pdf");}
    private async Task Prepare()
    {
        var ids=_forms.SelectedItems.Cast<string>().Select(label=>_forms.Items.IndexOf(label)).Where(i=>i>=0&&i<_items.Count).Select(i=>_items[i].Id).ToArray();
        if(ids.Length==0){_message.Text="Seleccione los componentes físicamente terminados.";return;}
        // Resolve identity through the dedicated server endpoint; preparation does not require printing permission.
        var response=await _api.Physical<PhysicalScanResult>(HttpMethod.Post,$"runs/{_viewRun}/prepare",new PhysicalPrepareRequest(Guid.NewGuid(),Environment.MachineName,ids),_lifetime.Token);
        _message.Text=response.IsSuccess?response.Value?.Message??"Preparación registrada.":response.Error??"No se registró.";if(response.IsSuccess)await Load();
    }
    private async Task Void(){if(_selected is not {} form)return;var result=await _api.Physical<PhysicalForm>(HttpMethod.Post,$"forms/{form.Id}/void",new PhysicalFormAction(Guid.NewGuid(),form.Version,_reason.Text),_lifetime.Token);_message.Text=result.IsSuccess?"Formato anulado con auditoría.":result.Error??"No se anuló.";if(result.IsSuccess)await Load();}
    private async Task History()
    {
        var result=await _api.Physical<IReadOnlyList<PhysicalEvent>>(HttpMethod.Get,$"runs/{_viewRun}/history",null,_lifetime.Token);var window=new Window{Title=$"Historial físico · {_row.Job}"};
        var text=string.Join("\n\n",(result.Value??[]).Select(e=>$"{e.At.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd HH:mm:ss} · {e.ActorName} · {e.Station}\n{e.Action} · {e.Reason}\nAntes: {e.Before}\nDespués: {e.After}"));
        window.Content=new ScrollViewer{Content=new TextBlock{Text=result.IsSuccess?text:result.Error,IsTextSelectionEnabled=true,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20)}};ConsultationVisuals.FitWindow(window,980,700);PlanningUi.Track(window);window.Activate();
    }
    private async Task ReprintSticker()=>await Sticker(false);
    private async Task AdditionalSticker()=>await Sticker(true);
    private async Task Sticker(bool additional)
    {if(_viewRun!=_row.RunId){_message.Text="Seleccione la ejecución vigente para crear o reimprimir identificaciones.";return;}if(!additional&&_sticker.SelectedIndex<0){_message.Text="Seleccione la identificación a reimprimir.";return;}var response=await _api.Physical<PhysicalSticker>(HttpMethod.Post,"stickers",new PhysicalStickerAction(Guid.NewGuid(),_viewRun,_reason.Text,additional,additional?null:_stickers[_sticker.SelectedIndex].Id),_lifetime.Token);_message.Text=response.IsSuccess?"Solicitud agregada a la cola de impresión.":response.Error??"No se generó.";}
    private async Task Repeat()
    {if(_viewRun!=_row.RunId){_message.Text="Seleccione la ejecución vigente antes de solicitar una repetición.";return;}var result=await _api.Physical<PhysicalRow>(HttpMethod.Post,"runs/repeat",new PhysicalRunAction(Guid.NewGuid(),_viewRun,_row.Version,_reason.Text),_lifetime.Token);_message.Text=result.IsSuccess?"Nueva ejecución creada; la anterior conserva su historial y documentos.":result.Error??"No se repitió.";if(result.Value is {} row){_row=row;_viewRun=row.RunId!.Value;_updated(row);await Load();}}
    private sealed record PhysicalPrepareRequest(Guid RequestId,string Station,IReadOnlyList<Guid> CompletedForms);
    public void ForceClose(){_dirty=false;Close();}
    public void Dispose(){if(_disposed)return;_disposed=true;_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
}
