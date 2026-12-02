using System.Globalization;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningImportsView
{
    private string? _summary,_report,_supplement;
    private bool _importingSide2;
    private int _step;
    private bool _updatingFlow;
    private readonly Grid _flowBody=new(){RowSpacing=8};
    private readonly ScrollViewer _flowScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch,MaxHeight=650};
    private readonly Grid _steps=new(){ColumnSpacing=12};
    private readonly ComboBox _window=new(){Header="Corte",ItemsSource=new[]{"Primera carga","Mediodía · 12:00","Última carga · 17:50"},SelectedIndex=0,MinWidth=190};
    private readonly CalendarDatePicker _day=new(){Header="Día",Date=DateTimeOffset.Now,DateFormat="{year.full}-{month.integer(2)}-{day.integer(2)}",MinWidth=170};
    private readonly CalendarDatePicker _targetInDate=new(){Header="Ingreso",DateFormat="{year.full}-{month.integer(2)}-{day.integer(2)}",MinWidth=170};
    private readonly TextBlock _summaryName=PlanningUi.Text("Sin archivo",13,true);
    private readonly TextBlock _reportName=PlanningUi.Text("Sin archivo",13,true);
    private readonly TextBlock _summaryCoverage=PlanningUi.Text("",12,true);
    private readonly TextBlock _reportCoverage=PlanningUi.Text("",12,true);
    private readonly TextBlock _side2Name=PlanningUi.Text("Sin archivo",13,true);
    private readonly TextBlock _side2Coverage=PlanningUi.Text("",12,true);
    private Button _importSide2=null!;
    private readonly ListView _fileIssues=new(){MaxHeight=85,SelectionMode=ListViewSelectionMode.None};
    private readonly TextBlock _validationSummary=PlanningUi.Text("",12,true);
    private readonly Expander _validationPanel=new(){Header="Validación",Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private Button _validate=null!,_toConfirmation=null!;
    private void BuildFlow()
    {
        _window.Style=(Style)Application.Current.Resources["LimsCompactComboBoxStyle"];
        AutomationProperties.SetName(_day,"Día operativo");AutomationProperties.SetName(_window,"Corte operativo");
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,GridLength.Auto,GridLength.Auto})_flowBody.RowDefinitions.Add(new(){Height=height});
        _steps.Visibility=Visibility.Collapsed;
        _validate=PlanningUi.Button("Importar Side 1",async()=>{_importingSide2=false;await Preview();},true,()=>!_busy&&_summary is not null&&_report is not null);
        LimsAction.SetIcon(_validate,LimsIconKind.Import);AutomationProperties.SetName(_validate,"Importar Side 1");
        _toConfirmation=Action("Revisar lote",LimsIconKind.ChevronRight,ReviewBeforeImport,true);
        _confirm=PlanningUi.Button("Confirmar lote revisado",Confirm,true,()=>!_busy&&_step==3&&_preview is{Status:"Preview"} p&&!p.Issues.Any(i=>i.Blocking));
        AutomationProperties.SetName(_confirm,"Confirmar lote revisado");LimsAction.SetIcon(_confirm,LimsIconKind.Save);
        var clear=Action("Limpiar",LimsIconKind.Cancel,()=>{BeginImport();return Task.CompletedTask;});
        var side1=PlanningUi.Stack(SourceHeading("01","Side 1 · Carga principal","Summary aporta los JOBs y sus datos. Report List aporta las pruebas."),
            FileCard("Report List",_reportName,_reportCoverage,()=>Pick(false)),FileCard("Summary",_summaryName,_summaryCoverage,()=>Pick(true)));side1.Spacing=8;
        var formActions=PlanningUi.Row(clear,_validate,_toConfirmation,_confirm);formActions.HorizontalAlignment=HorizontalAlignment.Right;
        var options=PlanningUi.Row(_window,_day,_targetInDate);options.Spacing=10;
        side1.Children.Add(formActions);
        var side1Surface=Surface(side1);
        _importSide2=PlanningUi.Button("Importar Side 2",async()=>{_importingSide2=true;await Preview();},true,()=>!_busy&&_supplement is not null);
        LimsAction.SetIcon(_importSide2,LimsIconKind.Import);AutomationProperties.SetName(_importSide2,"Importar Side 2");
        _importSide2.HorizontalAlignment=HorizontalAlignment.Right;
        var side2=PlanningUi.Stack(SourceHeading("02","Side 2 · Carga complementaria","Agrega las pruebas y fechas declaradas en tu archivo de planificación."),
            FileCard("Planificación",_side2Name,_side2Coverage,PickSupplement),_importSide2);side2.Spacing=8;
        var side2Surface=Surface(side2);
        var sources=new Grid{ColumnSpacing=16,RowSpacing=16};sources.ColumnDefinitions.Add(new(){Width=new(3,GridUnitType.Star)});sources.ColumnDefinitions.Add(new(){Width=new(2,GridUnitType.Star)});sources.RowDefinitions.Add(new(){Height=GridLength.Auto});sources.RowDefinitions.Add(new(){Height=GridLength.Auto});sources.Children.Add(side1Surface);sources.Children.Add(side2Surface);
        sources.SizeChanged+=(_,e)=>{var stacked=e.NewSize.Width<900;Grid.SetColumnSpan(side1Surface,stacked?2:1);Grid.SetColumn(side2Surface,stacked?0:1);Grid.SetRow(side2Surface,stacked?1:0);Grid.SetColumnSpan(side2Surface,stacked?2:1);};
        PlanningUi.Place(_flowBody,sources,0);
        var settings=new Expander{Header="Corte y fechas de la carga",HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=PlanningUi.Stack(options,PlanningUi.Text("Ingreso vacío: se utiliza el más reciente del WIP. Las pruebas ya asignadas se conservan.",12,true))};
        ToolTipService.SetToolTip(_targetInDate,"Vacío: ingreso más reciente");PlanningUi.Place(_flowBody,settings,2);
        var validation=PlanningUi.Stack(_validationSummary,_fileIssues);validation.Spacing=2;_validationPanel.Content=validation;PlanningUi.Place(_flowBody,_validationPanel,4);
        _fileIssues.ItemTemplate=TableTemplate([("File",95),("Code",180),("Message",740)]);
        _flowScroll.Content=_flowBody;_flow.Content=_flowScroll;_flowBody.Margin=new(0,0,0,4);_flowBody.HorizontalAlignment=HorizontalAlignment.Stretch;
        _flowScroll.SizeChanged+=(_,e)=>{if(e.NewSize.Width>0)_flowBody.MaxWidth=e.NewSize.Width;};SetStep(0);
        _window.SelectionChanged+=(_,_)=>InvalidateCut();_day.DateChanged+=(_,_)=>InvalidateCut();
        _targetInDate.DateChanged+=(_,_)=>InvalidateCut();
    }
    private static Grid SourceHeading(string number,string title,string description)
    {
        var badge=new Border{Width=34,Height=34,CornerRadius=new(8),Background=PlanningUi.Brush("LimsAccentSoftBrush"),Child=new TextBlock{Text=number,FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Foreground=PlanningUi.Brush("LimsAccentBrush"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        var caption=PlanningUi.Text(title,17);caption.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var detail=PlanningUi.Text(description,12,true);detail.TextWrapping=TextWrapping.Wrap;
        var text=PlanningUi.Stack(caption,detail);text.Spacing=3;
        var heading=new Grid{ColumnSpacing=12,Margin=new(2,2,2,10)};heading.ColumnDefinitions.Add(new(){Width=GridLength.Auto});heading.ColumnDefinitions.Add(new());heading.Children.Add(badge);Grid.SetColumn(text,1);heading.Children.Add(text);return heading;
    }
    private static Border FileCard(string label,TextBlock filename,TextBlock coverage,Func<Task> pick)
    {
        filename.MaxLines=2;filename.TextWrapping=TextWrapping.Wrap;filename.TextTrimming=TextTrimming.CharacterEllipsis;
        var button=Action("Seleccionar",LimsIconKind.Import,pick);AutomationProperties.SetName(button,"Seleccionar archivo "+label);var title=PlanningUi.Text(label,14);title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var row=new Grid{ColumnSpacing=10,RowSpacing=4,MinHeight=56};row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.RowDefinitions.Add(new(){Height=GridLength.Auto});row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        row.Children.Add(title);Grid.SetColumn(coverage,1);row.Children.Add(coverage);Grid.SetColumn(button,2);Grid.SetRowSpan(button,2);button.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(button);Grid.SetRow(filename,1);Grid.SetColumnSpan(filename,2);row.Children.Add(filename);
        return Surface(row,new Thickness(12,10,12,10));
    }
    private void InvalidateCut()
    {if(_updatingFlow||_busy||_preview?.Status!="Preview")return;InvalidatePreview();Message("El corte cambió. Vuelve a validar los archivos antes de confirmar.");}
    private void InvalidatePreview()
    {
        _preview=null;SetStep(0);_differencePanel.Visibility=Visibility.Collapsed;_changes.ItemsSource=null;
        _flow.Header="Archivos";_fileIssues.ItemsSource=null;_validationSummary.Text="";_validationPanel.Visibility=Visibility.Collapsed;Message("");
    }
    private void BeginImport()
    {
        if(_busy)return;_preview=null;_summary=_report=_supplement=null;_updatingFlow=true;
        _importingSide2=false;
        _day.Date=DateTimeOffset.Now;_targetInDate.Date=null;_window.SelectedIndex=0;_updatingFlow=false;
        _summaryName.Text=_reportName.Text=_side2Name.Text="Sin archivo";
        _summaryCoverage.Text=_reportCoverage.Text=_side2Coverage.Text="";_validationSummary.Text="";_fileIssues.ItemsSource=null;_validationPanel.Visibility=Visibility.Collapsed;
        _changes.ItemsSource=null;_differenceCount.Text="";_differencePanel.Visibility=Visibility.Collapsed;
        _flow.Header="Archivos";_flow.IsExpanded=true;_resultHost.Content=null;_previewTab.IsEnabled=true;_tabs.SelectedIndex=0;SetStep(0);Message("");
    }
    private void SetStep(int step)
    {
        _step=step;_steps.Children.Clear();_steps.ColumnDefinitions.Clear();var labels=new[]{"Archivos","Validación","Conciliación","Confirmación"};
        for(var i=0;i<labels.Length;i++)
        {
            _steps.ColumnDefinitions.Add(new());var complete=step>i;var active=step==i;var caption=PlanningUi.Text((complete?"✓ ":(i+1).ToString(CultureInfo.InvariantCulture)+"  ")+labels[i],13,!active&&!complete);
            if(active||complete)caption.Foreground=PlanningUi.Brush("LimsAccentBrush");if(active)caption.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            var border=new Border{Child=caption,Padding=new(4,4,4,7),BorderThickness=new(0,0,0,active?2:1),BorderBrush=PlanningUi.Brush(active?"LimsAccentBrush":"LimsBorderBrush")};
            AutomationProperties.SetName(border,labels[i]+(complete?" completada":active?" activa":" pendiente"));Grid.SetColumn(border,i);_steps.Children.Add(border);
        }
        _toConfirmation.Visibility=step==2&&_preview is{Status:"Preview"} p&&!p.Issues.Any(i=>i.Blocking)?Visibility.Visible:Visibility.Collapsed;
        _confirm.Visibility=step==3?Visibility.Visible:Visibility.Collapsed;_confirm.IsEnabled=step==3&&!_busy;
        _validate.Visibility=Visibility.Visible;
        _validate.Content=step==2?"Revalidar":"Importar Side 1";
        _validate.Style=(Style)Application.Current.Resources[step==2?"LimsStandardsSecondaryButtonStyle":"LimsPrimaryButtonStyle"];
        UpdateImportActions();
    }
    private void UpdateImportActions()
    {
        _validate.IsEnabled=!_busy&&_summary is not null&&_report is not null;
        if(_importSide2 is not null)_importSide2.IsEnabled=!_busy&&_supplement is not null;
    }
    private async Task Pick(bool summary)
    {
        if(_busy)return;
        try
        {
            var path=await PlanningUi.PickFile(XamlRoot);if(path is null)return;
            if(summary){_summary=path;_summaryName.Text=Path.GetFileName(path);_summaryCoverage.Text="Listo";ToolTipService.SetToolTip(_summaryName,path);}
            else{_report=path;_reportName.Text=Path.GetFileName(path);_reportCoverage.Text="Listo";ToolTipService.SetToolTip(_reportName,path);}
            InvalidatePreview();
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message(e.Message);}
    }
    private async Task Preview()
    {
        if(_busy)return;
        if(_importingSide2?_supplement is null:_summary is null||_report is null){Message(_importingSide2?"Selecciona el archivo de planificación de Side 2.":"Selecciona Summary y Report List para importar Side 1.");return;}
        if(_day.Date is not{} selected){Message("Selecciona el día operativo.");return;}
        _preview=null;SetStep(1);Busy(true,"Validando estructura y conciliando los archivos reales…");
        try
        {
            foreach(var path in (_importingSide2?new[]{_supplement}:new[]{_summary,_report}).OfType<string>())if(new FileInfo(path).Length>5*1024*1024){Message("Máximo 5 MiB por archivo.");SetStep(0);return;}
            var result=await RequestPreview(selected);
            if(!result.IsSuccess||result.Value is not{} preview){Message(result.Error??"No se pudo validar.");SetStep(0);return;}
            Show(preview);Message(preview.Status=="Applied"?"Este lote ya está confirmado; se conserva su identidad y no se duplica.":preview.Issues.Any(i=>i.Blocking)?"Hay errores de importación. Corrige los archivos antes de confirmar.":"Archivos validados. Revisa las diferencias antes de confirmar.");
            if(preview.Status=="Applied")await Summary(preview.Id);else await ReviewBeforeImport();
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message(e.Message);SetStep(0);}
        finally{Busy(false);}
    }
    private void UpdateFiles(PlanningImportPreview preview)
    {
        foreach(var file in preview.Files)
        {
            var name=_importingSide2?_side2Name:file.File=="Summary"?_summaryName:_reportName;var coverage=_importingSide2?_side2Coverage:file.File=="Summary"?_summaryCoverage:_reportCoverage;
            name.Text=file.Name;ToolTipService.SetToolTip(name,file.Name+"\nSHA256: "+file.Sha256);
            var range=file.Earliest is null?"Cobertura temporal no informada":$"{file.Earliest:yyyy-MM-dd} – {file.Latest:yyyy-MM-dd}";
            coverage.Text=$"{file.Rows:N0} filas";ToolTipService.SetToolTip(coverage,range+"\n"+file.CoverageBasis);
        }
        var errors=preview.Issues.Count(i=>i.Blocking);var notices=preview.Issues.Count-errors;
        _validationSummary.Text=$"{errors} errores · {notices} avisos";
        _validationPanel.Visibility=errors+notices>0?Visibility.Visible:Visibility.Collapsed;_validationPanel.Header=_validationSummary.Text;_validationPanel.IsExpanded=errors>0;
        _fileIssues.ItemsSource=preview.Issues;
    }
    private async Task Confirm()
    {
        await ReviewBeforeImport();
    }
    private async Task<PlanningImportInspection?> ReloadInspection()
    {
        if((_importingSide2?_supplement is null:_summary is null||_report is null)||_day.Date is not{} day)return null;
        var refreshed=await RequestPreview(day);
        if(refreshed.Value is not{} p){Message(refreshed.Error??"No se pudo recalcular.");return null;}_preview=p;Show(p);
        return (await _api.InspectImport(p.Id,CancellationToken.None)).Value;
    }
    private async Task ReviewBeforeImport()
    {
        if(_preview is not{} preview)return;
        var result=await _api.InspectImport(preview.Id,CancellationToken.None);
        if(result.Value is not{} data){Message(result.Error??"No se pudo abrir la revisión.");return;}
        TrackImportWindow(new PlanningImportReviewWindow(_api,data,_permissions().Contains(PlanningPermissions.Equivalences,StringComparer.Ordinal),ReloadInspection,ConfirmReviewed,_open));
    }
    private ImportCut CurrentCut(DateTimeOffset day)=>new(_window.SelectedIndex switch{1=>"Noon",2=>"Last",_=>"First"},
        DateOnly.FromDateTime(day.DateTime),"HtmlReact",_targetInDate.Date is{} target?DateOnly.FromDateTime(target.DateTime):null);
    private async Task<PlanningCall<PlanningImportPreview>> RequestPreview(DateTimeOffset day)
    {
        if(_importingSide2&&_supplement is{} file)return await _api.PreviewSupplement(Path.GetFileName(file),await File.ReadAllBytesAsync(file),DateOnly.FromDateTime(day.DateTime),CancellationToken.None);
        return await _api.Preview(Path.GetFileName(_summary!),await File.ReadAllBytesAsync(_summary!),Path.GetFileName(_report!),await File.ReadAllBytesAsync(_report!),CurrentCut(day),CancellationToken.None);
    }
    private async Task PickSupplement()
    {
        if(_busy)return;
        try
        {
            var path=await PlanningUi.PickFile(XamlRoot);if(path is null)return;
            _supplement=path;InvalidatePreview();
            _side2Name.Text=Path.GetFileName(path);_side2Coverage.Text="Listo";
            _fileIssues.ItemsSource=null;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Message(e.Message);}
    }
    private async Task<PlanningCall<PlanningImportResult>> ConfirmReviewed(PlanningImportInspection inspection)
    {
        var preview=inspection.Preview;if(_busy||preview.Status!="Preview"||preview.Issues.Any(i=>i.Blocking))return new(false,null,"No se puede confirmar esta revisión mientras hay otra operación o errores pendientes.",0);
        Busy(true,"Guardando la importación…");
        try
        {
            var result=await _api.Confirm(preview.Id,CancellationToken.None);
            if(!result.IsSuccess||result.Value is not{Status:"Applied"} saved)
            {Message(result.Error??"El servidor no devolvió la confirmación del lote.");return result.IsSuccess?new(false,null,_status.Text,result.StatusCode):result;}
            _preview=preview with{Status="Applied"};SetStep(4);_flow.IsExpanded=false;_tabs.SelectedIndex=2;
            var success=$"Importación guardada · {saved.NewJobs:N0} JOBs nuevos · {saved.NewTests:N0} pruebas nuevas. Lote {saved.Id:D}.";
            Message(success);
            // Refreshing other screens must never hold the confirmation window open after a committed import.
            DispatcherQueue.TryEnqueue(async()=>
            {
                try
                {
                    await LoadHistory(CancellationToken.None);
                    if(Applied is{} applied)await applied();
                    Message(success);
                }
                catch(Exception e)when(e is HttpRequestException or OperationCanceledException or IOException)
                {Message(success+" No se pudo actualizar la vista: "+e.Message);}
            });
            return result;
        }
        finally{Busy(false);}
    }
}
