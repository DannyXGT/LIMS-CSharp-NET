using System.Globalization;
using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.System;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalWorkWindow:Window,IDisposable
{
    private static readonly string[] TemplatePlaceholder=["Sin plantilla oficial · captura parcial"];
    private static readonly string[] GradeOptions=["","1","1-2","2","2-3","3","3-4","4","4-5","5"];
    private static readonly string[] GradeOptionsWithNA=[..GradeOptions,"N/A"];
    private static readonly string[] ProvisionalFields=["Dry Staining · Warp","Wet Staining · Warp","Dry Staining · Fill","Wet Staining · Fill","Condición (As Received / After Wash)","Pesos de algodón (captura manual)","Acondicionamiento (captura manual)","Equipo","Material de referencia","Responsable","Fecha del ensayo","Observaciones"];
    private static string StateLabel(string value)=>value switch{"Draft"=>"En captura","Issued"=>"Emitido","Voided"=>"Anulado","Pending"=>"Sin reporte","Stored"=>"Almacenado","Failed"=>"Error de generación",_=>value};
    private readonly PlanningApiClient _api;private PhysicalRow _row;private readonly Func<IReadOnlyList<string>> _permissions;private readonly Action<PhysicalRow> _updated;
    private bool _disposed;private readonly PhysicalNotifications _notifications=new();
    private readonly CancellationTokenSource _lifetime=new();private readonly ListView _forms=new(){SelectionMode=ListViewSelectionMode.Extended,MinWidth=210};
    private readonly Button _saveButton,_issueButton,_printButton,_add,_verifyButton;
    private readonly Guid? _initialFormId;
    private readonly StackPanel _editor=new(){Spacing=8},_reports=new(){Spacing=6};private readonly TextBlock _message=PlanningUi.Text("",12,true),_summary=PlanningUi.Text("",13,true);
    private readonly ComboBox _family=new(){Header="Familia",ItemsSource=new[]{"ISO","AATCC"},MinWidth=105},_template=new(){Header="Plantilla / método confirmado",MinWidth=240};
    private readonly TextBox _method=PlanningUi.Field("Método normativo de la worksheet",max:150),_component=PlanningUi.Field("Componente examinado",max:150),_reason=PlanningUi.Field("Motivo de reimpresión / corrección",max:2000);
    private readonly NumberBox _quantity=new(){Header="Cantidad",Value=1,Minimum=1,Maximum=100,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact,Width=100};
    private readonly ComboBox _runSelector=new(){Header="Ejecución / historial",MinWidth=220};private IReadOnlyList<PhysicalRunSummary> _runs=[];private Guid _viewRun;private bool _loadingRuns;
    private readonly ComboBox _sticker=new(){Header="Identificación a reimprimir",MinWidth=150};private IReadOnlyList<PhysicalSticker> _stickers=[];
    private readonly Dictionary<string,Func<string>> _values=new(StringComparer.Ordinal);private IReadOnlyList<PhysicalTemplate> _templates=[];private IReadOnlyList<PhysicalForm> _items=[];private PhysicalForm? _selected;private bool _dirty,_selecting;
    public PhysicalWorkWindow(PlanningApiClient api,PhysicalRow row,Func<IReadOnlyList<string>> permissions,Action<PhysicalRow> updated,bool startWithNewForm=false,Guid? initialFormId=null)
    {
        _api=api;_row=row;_initialFormId=initialFormId;_viewRun=row.RunId!.Value;_permissions=permissions;_updated=updated;Title=$"{row.Test} · {row.Job}";ConsultationVisuals.FitWindow(this,1240,780);
        var layout=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);layout.Padding=new Thickness(14);layout.RowSpacing=10;layout.Background=PlanningUi.Brush("LimsBackgroundBrush");
        _runSelector.Header=null;_runSelector.MinWidth=180;
        var heading=PlanningUi.Rows(GridLength.Auto,GridLength.Auto);heading.RowSpacing=5;PlanningUi.Place(heading,PlanningUi.Split(PhysicalVisuals.Identity($"{row.Job} · {row.Test}"),_runSelector),0);PlanningUi.Place(heading,_summary,1);PlanningUi.Place(layout,PhysicalVisuals.Panel(heading),0);
        var add=Action("Agregar formatos…",()=>Task.CompletedTask,PhysicalPermissions.Forms);_add=add;
        _template.Header="Método indicado en la worksheet";_quantity.Header="Hojas por parte";_component.Header="Identificación de la parte";
        var manual=new Expander{Header="Otro método · captura parcial",Content=PlanningUi.Stack(_family,_method),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var formPanel=PlanningUi.Stack(PlanningUi.Text("Generar hojas del ensayo",18),_template,_specimenChoices,_component,_quantity,manual,Action("Generar hojas",Create,PhysicalPermissions.Forms));formPanel.Width=430;
        add.Flyout=new Flyout{Content=new ScrollViewer{Content=formPanel,MaxHeight=510}};
        add.Content="Agregar";var split=new Grid{ColumnSpacing=10};split.ColumnDefinitions.Add(new(){Width=new(245)});split.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        var left=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);left.RowSpacing=8;PlanningUi.Place(left,PlanningUi.Split(PlanningUi.Text("Formatos",16),add),0);PlanningUi.Place(left,_forms,1);
        var extras=PhysicalVisuals.Command("Más acciones",()=>Task.CompletedTask);
        var extraPanel=PlanningUi.Stack(_reason,_sticker,Action("Reimprimir sticker",ReprintSticker,PhysicalPermissions.Stickers),Action("Sticker adicional",AdditionalSticker,PhysicalPermissions.Stickers),Action("Anular formato sin usar",Void,PhysicalPermissions.Correct),Action("Repetir ensayo",Repeat,PhysicalPermissions.Correct));extraPanel.Width=310;extras.Flyout=new Flyout{Content=extraPanel};
        PlanningUi.Place(left,PlanningUi.Stack(Action("Marcar preparados",Prepare,PhysicalPermissions.Prepare),PlanningUi.Row(PhysicalVisuals.IconButton(LimsIconKind.Traceability,"Historial del ensayo",History),PhysicalVisuals.IconButton(LimsIconKind.Refresh,"Actualizar ensayo",Load),extras)),2);split.Children.Add(PhysicalVisuals.Panel(left,new Thickness(10)));
        var right=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star));right.RowSpacing=10;
        var tabs=new LimsTabStrip();tabs.Items.Add(new LimsTabItem{Label="Resultados"});tabs.Items.Add(new LimsTabItem{Label="Datos del ensayo"});tabs.Items.Add(new LimsTabItem{Label="Documentos"});PlanningUi.Place(right,tabs,0);
        _saveButton=Action("Guardar parcial",Save,PhysicalPermissions.Verify,CanEdit);_issueButton=Action("Emitir reporte",Issue,PhysicalPermissions.Verify,CanIssue);_printButton=Action("Imprimir formato",PrintForm,PhysicalPermissions.Forms,()=>_selected is {State:not "Voided",TemplateId.Length:>0});
        _issueButton.Style=(Style)Application.Current.Resources["LimsPrimaryButtonStyle"];
        _verifyButton=Action("Guardar y verificar",Verify,PhysicalPermissions.Verify,CanVerify);
        _verifyButton.Style=(Style)Application.Current.Resources["LimsPrimaryButtonStyle"];
        var operationsMenu=PhysicalVisuals.Command("Acciones del ensayo",()=>Task.CompletedTask);operationsMenu.Flyout=new Flyout{Content=PlanningUi.Stack(_issueButton,_printButton,Action("Vincular plantilla seleccionada",BindTemplate,PhysicalPermissions.Correct))};
        var operations=PlanningUi.Row(_saveButton,_verifyButton,operationsMenu);operations.Spacing=8;PlanningUi.Place(right,operations,1);
        var editorScroll=new ScrollViewer{Content=_editor,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};var documentScroll=new ScrollViewer{Content=_reports,Visibility=Visibility.Collapsed};var detailScroll=new ScrollViewer{Content=_details,Visibility=Visibility.Collapsed,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};var content=new Grid();content.Children.Add(editorScroll);content.Children.Add(detailScroll);content.Children.Add(documentScroll);PlanningUi.Place(right,content,2);
        tabs.SelectionChanged+=(_,_)=>{editorScroll.Visibility=tabs.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;detailScroll.Visibility=tabs.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;documentScroll.Visibility=tabs.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;};
        var rightPanel=PhysicalVisuals.Panel(right);Grid.SetColumn(rightPanel,1);split.Children.Add(rightPanel);PlanningUi.Place(layout,split,1);
        _message.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>{if(!string.IsNullOrWhiteSpace(_message.Text))_notifications.Show(_row.Job,"Captura de resultados",_message.Text,_message.Text.Contains("no ",StringComparison.OrdinalIgnoreCase)?InfoBarSeverity.Warning:InfoBarSeverity.Informational);});var overlay=new Grid();overlay.Children.Add(layout);overlay.Children.Add(_notifications);Content=overlay;
        var itemStyle=new Style(typeof(ListViewItem));itemStyle.Setters.Add(new Setter(ListViewItem.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));itemStyle.Setters.Add(new Setter(ListViewItem.PaddingProperty,new Thickness(8)));itemStyle.Setters.Add(new Setter(ListViewItem.MinHeightProperty,80d));_forms.ItemContainerStyle=itemStyle;
        _family.SelectedIndex=-1;
        _runSelector.SelectionChanged+=async(_,_)=>{if(_loadingRuns||_runSelector.SelectedIndex<0)return;if(_dirty){_message.Text="Guarde los cambios antes de cambiar de ejecución.";_loadingRuns=true;_runSelector.SelectedIndex=_runs.ToList().FindIndex(r=>r.Id==_viewRun);_loadingRuns=false;return;}_viewRun=_runs[_runSelector.SelectedIndex].Id;_selected=null;await Load();};
        _template.SelectionChanged+=(_,_)=>{if(_template.SelectedIndex>0){var selected=_templates[_template.SelectedIndex-1];_family.SelectedItem=selected.Family;_method.Text=selected.Method;}};
        _forms.SelectionChanged+=async(_,_)=>
        {
            if(_selecting)return;var index=_forms.SelectedIndex;if(index<0||index>=_items.Count)return;
            if(_dirty&&!await PlanningUi.Confirm(layout.XamlRoot,"Cambiar de formato","Hay resultados sin guardar. ¿Descartar estos cambios?")){_selecting=true;_forms.SelectedIndex=_items.ToList().FindIndex(f=>f.Id==_selected?.Id);_selecting=false;return;}
            _selected=_items[index];_dirty=false;BuildEditor();await LoadReports();
        };
        layout.Loaded+=async(_,_)=>{await Load();if(startWithNewForm)OpenNewForms();else if(!_disposed)_notifications.Show(_row.Job,"Captura de resultados","Seleccione la hoja de la parte que va a evaluar.",InfoBarSeverity.Informational);};
        AppWindow.Closing+=(sender,args)=>{if(!_dirty)return;args.Cancel=true;_=Safe(ConfirmClose);};Closed+=(_,_)=>Dispose();
    }
    private async Task ConfirmClose(){if(Content?.XamlRoot is {} root&&await PlanningUi.Confirm(root,"Cerrar editor","Hay resultados sin guardar. ¿Descartarlos y cerrar?")){_dirty=false;Close();}}
    private Button Action(string text,Func<Task> action,string permission,Func<bool>? eligible=null){bool Enabled()=>_permissions().Contains(permission,StringComparer.Ordinal)&&(eligible?.Invoke()??true);var button=PhysicalVisuals.Command(text,async()=>{if(Enabled())await Safe(action);else _message.Text="La operación no está disponible para este formato.";},enabledAfter:Enabled);button.IsEnabled=Enabled();return button;}
    private bool CanEdit()=>_selected is {Prepared:true,State:not "Voided"} form&&_viewRun==_row.RunId&&_permissions().Contains(PhysicalPermissions.Verify,StringComparer.Ordinal)&&(form.State!="Issued"||_permissions().Contains(PhysicalPermissions.Correct,StringComparer.Ordinal));
    private bool CanVerify()=>_selected is {Prepared:true,State:"Draft",TemplateId.Length:>0}&&_viewRun==_row.RunId&&_permissions().Contains(PhysicalPermissions.Verify,StringComparer.Ordinal);
    private bool CanIssue()=>CanEdit()&&!_dirty&&_selected is {Version:>0,DocumentState:not "Stored"};
    private void Edited(){_dirty=true;UpdateCommands();}
    private void UpdateCommands(){_verifyButton.IsEnabled=CanVerify();_verifyButton.Content=_selected?.DocumentState=="Failed"?"Reintentar verificación":"Guardar y verificar";_saveButton.IsEnabled=CanEdit();_issueButton.IsEnabled=CanIssue();_issueButton.Content=_selected?.DocumentState=="Failed"?"Reintentar reporte":"Emitir reporte";_printButton.IsEnabled=_selected is {State:not "Voided",TemplateId.Length:>0}&&_permissions().Contains(PhysicalPermissions.Forms,StringComparer.Ordinal);}
    private async Task Safe(Func<Task> operation){if(_disposed)return;try{await operation();}catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }catch(ObjectDisposedException)when(_disposed){ }}
    private Task Load()=>Safe(LoadCore);
    private async Task LoadCore()
    {
        var runs=await _api.Physical<IReadOnlyList<PhysicalRunSummary>>(HttpMethod.Get,$"executions/{_row.ExecutionId}/runs",null,_lifetime.Token);_runs=runs.Value??[];_loadingRuns=true;_runSelector.ItemsSource=_runs.Select(r=>$"Ejecución {r.Number} · {r.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd}").ToArray();_runSelector.SelectedIndex=_runs.ToList().FindIndex(r=>r.Id==_viewRun);_loadingRuns=false;
        var stickers=await _api.Physical<IReadOnlyList<PhysicalSticker>>(HttpMethod.Get,$"runs/{_viewRun}/stickers",null,_lifetime.Token);_stickers=stickers.Value??[];_sticker.ItemsSource=_stickers.Select(s=>s.Barcode).ToArray();_sticker.SelectedIndex=_stickers.Count==1?0:-1;
        var templates=await _api.Physical<IReadOnlyList<PhysicalTemplate>>(HttpMethod.Get,"templates",null,_lifetime.Token);_templates=templates.Value??[];
        _template.ItemsSource=TemplatePlaceholder.Concat(_templates.Select(t=>$"{t.Code} · {t.Revision} · {t.Method}")).ToArray();_template.SelectedIndex=0;
        await LoadSpecimens();
        var result=await _api.Physical<IReadOnlyList<PhysicalForm>>(HttpMethod.Get,$"runs/{_viewRun}/forms",null,_lifetime.Token);
        if(!result.IsSuccess){_message.Text=result.Error??"No se pudieron cargar los formatos.";return;}
        var previous=_selected?.Id??_initialFormId;_items=result.Value??[];if(previous is null&&_items.Count==1)previous=_items[0].Id;_selecting=true;_forms.ItemsSource=_items.Select(FormItem).ToArray();_forms.SelectedIndex=previous is {} previousId?_items.ToList().FindIndex(f=>f.Id==previousId):-1;_selecting=false;
        _summary.Text=$"{_items.Count(f=>f.State!="Voided")} formatos activos · {_items.Count(f=>f.DocumentState=="Stored")} con reporte almacenado";
        if(previous is {} id&&_items.Any(f=>f.Id==id)){_selected=_items.Single(f=>f.Id==id);BuildEditor();await LoadReports();}
        else{_selected=null;_editor.Children.Clear();_details.Children.Clear();_editor.Children.Add(PlanningUi.Text("Seleccione un formato",18));_editor.Children.Add(PlanningUi.Text("Elija el componente en la lista para consultar sus resultados. Use Agregar si necesita otro formato.",13,true));_reports.Children.Clear();UpdateCommands();}
        await RefreshRow();
    }
    private async Task RefreshRow()
    {
        var page=await _api.Physical<PhysicalPage>(HttpMethod.Get,$"programming?IncludeInactive=true&ExecutionId={_row.ExecutionId}",null,_lifetime.Token);
        if(page.Value?.Items is {Count:>0} rows){var row=rows[0];_row=row;_updated(row);}
    }
    private static FrameworkElement FormItem(PhysicalForm form)
    {
        var title=PlanningUi.Text(form.Component,14);title.MaxLines=2;
        var method=PlanningUi.Text(form.Method,11,true);method.MaxLines=1;method.TextTrimming=TextTrimming.CharacterEllipsis;ToolTipService.SetToolTip(method,form.Method);
        var status=PlanningUi.Text($"{(form.Prepared?"Preparado":"Preparación pendiente")} · {StateLabel(form.DocumentState)}",11,true);
        if(form.DocumentState=="Stored")status.Foreground=PlanningUi.Brush("LimsSuccessBrush");
        var item=PlanningUi.Stack(title,method,status);item.Spacing=3;ToolTipService.SetToolTip(item,$"{form.Id}\n{form.TemplateId} · {form.TemplateRevision}");return item;
    }
    private async Task Save()
    {
        if(_selected is not {} form){_message.Text="Seleccione un formato.";return;}
        var values=_values.ToDictionary(p=>p.Key,p=>p.Value(),StringComparer.Ordinal);var request=new PhysicalResultSave(Guid.NewGuid(),form.Version,values,_reason.Text);
        var result=await _api.Physical<PhysicalForm>(HttpMethod.Put,$"forms/{form.Id}/results",request,_lifetime.Token);_message.Text=result.IsSuccess?"Resultados persistidos en el servidor.":result.Error??"No se guardó.";
        if(result.Value is {} saved){_selected=saved;_dirty=false;await Load();}
    }
    private async Task Verify()
    {
        if(!CanVerify())return;
        if(_dirty||_selected is {Version:0})
        {
            if(_selected is not {} form)return;
            var values=_values.ToDictionary(p=>p.Key,p=>p.Value(),StringComparer.Ordinal);
            var saved=await _api.Physical<PhysicalForm>(HttpMethod.Put,$"forms/{form.Id}/results",new PhysicalResultSave(Guid.NewGuid(),form.Version,values),_lifetime.Token);
            if(!saved.IsSuccess||saved.Value is not {} persisted){_message.Text=saved.Error??"No se guardaron los resultados; no se verificó la hoja.";return;}
            _selected=persisted;_dirty=false;
        }
        await Issue();
    }
    private async Task Issue()
    {
        if(_dirty){_message.Text="Guarde los resultados antes de emitir.";return;}if(_selected is not {} form)return;
        var result=await _api.Physical<PhysicalReport>(HttpMethod.Post,$"forms/{form.Id}/issue",new PhysicalFormAction(Guid.NewGuid(),form.Version,_reason.Text),_lifetime.Token);
        _message.Text=result.IsSuccess?result.Value?.State=="Stored"?"Resultado verificado y reporte almacenado.":result.Value?.Error??"Generación pendiente.":result.Error??"No se emitió.";if(result.IsSuccess)await Load();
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
        if(!response.IsSuccess){_reports.Children.Add(PlanningUi.Text(response.Error??"No se pudieron consultar los documentos.",13,true));return;}
        if(response.Value is not {Count:>0}){_reports.Children.Add(PlanningUi.Text("Todavía no hay un reporte emitido",18));_reports.Children.Add(PlanningUi.Text("Guarde los resultados y complete los campos requeridos antes de emitir el reporte. Cada revisión se conservará en este historial.",13,true));return;}
        foreach(var report in response.Value??[])
        {
            var label=PlanningUi.Text($"Revisión {report.Revision} · resultados v{report.ResultVersion} · {StateLabel(report.State)} · {report.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd HH:mm}",12,true);
            _reports.Children.Add(report.State=="Stored"?PlanningUi.Stack(label,PlanningUi.Row(PhysicalVisuals.Command("Abrir PDF",()=>OpenReport(report,false)),PhysicalVisuals.Command("Abrir XLSX",()=>OpenReport(report,true)))):PlanningUi.Stack(label,PlanningUi.Text(report.Error??"El archivo aún no está disponible.",12,true)));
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
        var ids=_forms.SelectedItems.Cast<FrameworkElement>().Select(label=>_forms.Items.IndexOf(label)).Where(i=>i>=0&&i<_items.Count).Select(i=>_items[i].Id).ToArray();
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
    public void OpenNewForms(){if(!_disposed&&_permissions().Contains(PhysicalPermissions.Forms,StringComparer.Ordinal))_add.Flyout?.ShowAt(_add);}
    public void ForceClose(){_dirty=false;Close();}
    public void Dispose(){if(_disposed)return;_disposed=true;_lifetime.Cancel();_lifetime.Dispose();_notifications.Dispose();GC.SuppressFinalize(this);}
}
