using System.Globalization;
using System.Text;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Lims.DesignSystem.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Lims.Desktop.Planning;

/// <summary>The mandatory review uses the persisted reconciliation plan. It never applies local simulated state.</summary>
public sealed partial class PlanningImportReviewWindow : Window
{
    private readonly PlanningApiClient _api;
    private readonly Func<Task<PlanningImportInspection?>> _reload;
    private readonly Func<PlanningImportInspection,Task<PlanningCall<PlanningImportResult>>> _confirm;
    private readonly Func<Guid,Task> _open;
    private readonly bool _canClassify;
    private PlanningImportInspection _data;
    private readonly Grid _layout=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);
    private readonly TextBlock _metrics=PlanningUi.Text("",14),_message=PlanningUi.Text("",12,true),_footer=PlanningUi.Text("",12,true);
    private readonly Grid _cards=new(){ColumnSpacing=12};
    private readonly ContentControl _overview=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly Grid _reviewBody=new();
    private readonly CheckBox _defer=new(){Content="Dejar equivalencias faltantes pendientes"};
    private readonly ComboBox _section=new(){ItemsSource=new[]{"Emergencias nuevas","Summary sin Report List","Report List sin Summary","Buyer y Vendor","Pruebas sin nombre asignado","Admisión al trabajo activo","Reglas de negocio aplicadas","Diferencias entre fuentes","Resumen del lote"},SelectedIndex=8,MinWidth=280};
    private readonly TextBox _search=PlanningUi.Field("Buscar JOB o prueba",max:2000);
    private readonly ListView _rows=new(){SelectionMode=ListViewSelectionMode.Extended,IsMultiSelectCheckBoxEnabled=false};
    private readonly Grid _table=PlanningUi.Rows(new GridLength(36),new(1,GridUnitType.Star));
    private readonly ContentControl _tableHeader=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private string? _tableCategory;
    private readonly Button _save,_classify,_dossier;
    private readonly ProgressBar _progress=new(){Height=2,Visibility=Visibility.Collapsed,IsIndeterminate=true};
    private bool _busy;
    private PlanningImportInspectionRow[] _visible=[];
    private readonly List<Button> _overviewActions=[];
    private readonly List<Action<bool>> _compactSections=[];
    private bool _compactReview;
    public PlanningImportReviewWindow(PlanningApiClient api,PlanningImportInspection data,bool canClassify,Func<Task<PlanningImportInspection?>> reload,
        Func<PlanningImportInspection,Task<PlanningCall<PlanningImportResult>>> confirm,Func<Guid,Task> open)
    {
        _api=api;_data=data;_canClassify=canClassify;_reload=reload;_confirm=confirm;_open=open;
        _message.Visibility=Visibility.Collapsed;
        _message.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>_message.Visibility=string.IsNullOrWhiteSpace(_message.Text)?Visibility.Collapsed:Visibility.Visible);
        Title="Revisa antes de agregar";_layout.Padding=new(18);_layout.Background=PlanningUi.Brush("LimsBackgroundBrush");_layout.RowSpacing=8;
        var heading=PlanningImportVisuals.Heading(LimsIconKind.Import,"Revisa antes de agregar","Comprueba las novedades del lote y los casos que necesitan atención.",size:24);
        var title=PlanningUi.Stack(heading,_cards,_metrics);title.Spacing=14;
        PlanningUi.Place(_layout,title,0);
        _section.Style=(Style)Application.Current.Resources["LimsCompactComboBoxStyle"];AutomationProperties.SetName(_section,"Sección de revisión previa");
        _search.Header=null;_search.PlaceholderText="Buscar JOB o prueba";_search.Width=230;AutomationProperties.SetName(_search,"Buscar en revisión previa");
        Button export=PlanningImportVisuals.Action("Exportar",LimsIconKind.Export,Export);
        _classify=PlanningImportVisuals.Action("Asignar equivalencia",LimsIconKind.Equivalences,Classify);_dossier=PlanningImportVisuals.Action("Completar datos / expediente",LimsIconKind.ViewDetail,OpenDossier);
        var controls=PlanningUi.Row(_section,_search,export,_classify,_dossier);controls.Spacing=8;
        PlanningUi.Place(_layout,new ScrollViewer{Content=controls,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled},1);
        PlanningUi.Place(_layout,PlanningUi.Stack(_progress,_message),2);
        _table.RowSpacing=0;_table.HorizontalAlignment=HorizontalAlignment.Left;
        _rows.ItemContainerStyle=(Style)Application.Current.Resources["LimsDataRowStyle"];
        AutomationProperties.SetName(_rows,"Registros de revisión antes de agregar");PlanningUi.Place(_table,_tableHeader,0);PlanningUi.Place(_table,_rows,1);
        _reviewBody.Children.Add(PlanningUi.Surface(new ScrollViewer{Content=_table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalContentAlignment=VerticalAlignment.Stretch}));
        _reviewBody.Children.Add(_overview);PlanningUi.Place(_layout,_reviewBody,3);
        _save=PlanningImportVisuals.Action("Confirmar importación",LimsIconKind.Check,Confirm,true,CanConfirm);AutomationProperties.SetName(_save,"Confirmar importación");
        var cancel=PlanningImportVisuals.Action("Cancelar",LimsIconKind.Cancel,()=>{Close();return Task.CompletedTask;});
        var buttons=PlanningUi.Row(cancel,_save);buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var footnote=PlanningUi.Stack(_defer,_footer);footnote.Spacing=3;
        var footer=PlanningUi.Split(footnote,buttons);footer.ColumnSpacing=14;_footer.MaxLines=2;_footer.VerticalAlignment=VerticalAlignment.Center;_footer.MaxWidth=650;
        PlanningUi.Place(_layout,SurfaceCompact(footer),4);Content=_layout;
        ConsultationVisuals.FitWindow(this,1500,900);AppWindow.SetIcon("Assets/Branding/LIMS.ico");
        _section.SelectionChanged+=(_,_)=>Filter();_search.TextChanged+=(_,_)=>Filter();_rows.SelectionChanged+=(_,_)=>Actions();
        _rows.DoubleTapped+=async(_,_)=>{if(_section.SelectedIndex==4&&_canClassify)await Classify();};
        _defer.Checked+=(_,_)=>Actions();_defer.Unchecked+=(_,_)=>Actions();
        _rows.KeyDown+=async(_,e)=>{if(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)){if(e.Key==Windows.System.VirtualKey.C){await Copy();e.Handled=true;}else if(e.Key==Windows.System.VirtualKey.A){_rows.SelectAll();e.Handled=true;}}};
        _layout.Loaded+=(_,_)=>{if(Motion.Enabled)Motion.Enter(_layout,y:4,milliseconds:140);};Paint();
        _layout.SizeChanged+=(_,e)=>
        {
            _compactReview=e.NewSize.Height<610;
            if(heading.Tag is Action<bool> compactHeading)compactHeading(_compactReview);
            foreach(var cards in _cards.Children.OfType<FrameworkElement>())if(cards.Tag is Action<bool> compactCards)compactCards(_compactReview);
            foreach(var compactSection in _compactSections)compactSection(_compactReview);
        };
    }
    private static Border SurfaceCompact(UIElement content){var surface=PlanningUi.Surface(content);surface.Padding=new(12);return surface;}
    private void Filter()
    {
        var overview=_section.SelectedIndex==8;
        _reviewBody.Children[0].Visibility=overview?Visibility.Collapsed:Visibility.Visible;_overview.Visibility=overview?Visibility.Visible:Visibility.Collapsed;
        _search.Visibility=overview?Visibility.Collapsed:Visibility.Visible;
        if(overview){_visible=_data.Items.ToArray();_rows.ItemsSource=null;Actions();return;}
        var category=_section.SelectedIndex switch{1=>"SummaryWithoutReport",2=>"ReportWithoutSummary",3=>"MissingParty",4=>"MissingEquivalence",5=>"Admission",6=>"BusinessRule",7=>"SourceConflict",_=>"Emergency"};
        BuildRows(category);
        _visible=_data.Items.Where(r=>(r.Category==category||category=="MissingParty"&&r.Category=="PartyComplemented")&&((r.Job+" "+r.OriginalTest+" "+r.Equivalence+" "+r.Explanation).Contains(_search.Text,StringComparison.OrdinalIgnoreCase))).ToArray();
        _rows.ItemsSource=_visible;_message.Text=$"{_visible.Length:N0} registros";Actions();
    }
    private void BuildRows(string category)
    {
        if(_tableCategory==category)return;_tableCategory=category;
        (string Key,string Label,int Width)[] columns=category switch
        {
            "MissingEquivalence"=>[("OriginalTest","Prueba original del archivo",320),("RelatedJobs","JOBs",65),("Job","JOBs relacionados",420),("Explanation","Decisión pendiente",470)],
            "Emergency"=>[("Job","JOB",210),("PlanningTest","Prueba",300),("Service","Servicio de emergencia",230),("InDateText","Ingreso",120),("DueDateText","Due Date",120),("Explanation","Procedencia",380)],
            "MissingParty"=>[("Job","JOB",205),("Buyer","Buyer",220),("Vendor","Vendor",220),("Service","Servicio",120),("Explanation","Faltante / procedencia verificada",520)],
            _=>[("Job","JOB",205),("InDateText","Fecha ingreso",115),("DueDateText","Due Date",115),("Buyer","Buyer",210),("Vendor","Vendor",210),("Service","Servicio",120),("Usd","USD",90),("OfficialState","Estado fuente",150),("Explanation","Cobertura / motivo",450)]
        };
        var header=new Grid{Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush")};
        foreach(var (_,label,width) in columns){var i=header.ColumnDefinitions.Count;header.ColumnDefinitions.Add(new(){Width=new(width)});var text=PlanningUi.Text(label,12,true);text.Margin=new(8,0,0,0);text.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(text,i);header.Children.Add(text);}
        var defs=string.Concat(columns.Select(c=>$"<ColumnDefinition Width='{c.Width}'/>"));
        var cells=string.Concat(columns.Select((c,i)=>$"<TextBlock Grid.Column='{i}' Text=\"{{Binding {c.Key}, TargetNullValue='No informado'}}\" ToolTipService.ToolTip='{{Binding {c.Key}}}' TextTrimming='CharacterEllipsis' Margin='8,5' VerticalAlignment='Center' FontSize='13' Foreground='{{ThemeResource LimsTextPrimaryBrush}}'/>"));
        _rows.ItemTemplate=(DataTemplate)XamlReader.Load($"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid MinHeight='34'><Grid.ColumnDefinitions>{defs}</Grid.ColumnDefinitions>{cells}</Grid></DataTemplate>");
        _table.Width=columns.Sum(c=>c.Width);_tableHeader.Content=header;
    }
    private void Actions()
    {
        _save.IsEnabled=CanConfirm();
        foreach(var action in _overviewActions)action.IsEnabled=!_busy&&(action.Tag is not string original||_canClassify&&!string.IsNullOrWhiteSpace(original));
        _dossier.Visibility=_section.SelectedIndex==8?Visibility.Collapsed:Visibility.Visible;
        _classify.Visibility=_section.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;_classify.IsEnabled=!_busy&&_canClassify&&_rows.SelectedItems.Count==1&&_rows.SelectedItem is PlanningImportInspectionRow{OriginalTest:not null};
        _dossier.IsEnabled=!_busy&&_rows.SelectedItems.Count==1&&_rows.SelectedItem is PlanningImportInspectionRow{EpisodeId:not null};
    }
    private bool CanConfirm()=>!_busy&&_data.Preview.Status=="Preview"&&!_data.Preview.Issues.Any(i=>i.Blocking)&&(_data.PendingEquivalences==0||_defer.IsChecked==true);
    private async Task Confirm()
    {
        if(!CanConfirm())return;_busy=true;_progress.Visibility=Visibility.Visible;Actions();
        _message.Text="Guardando la importación. Esta ventana se cerrará cuando el servidor confirme el resultado…";
        try
        {
            var result=await _confirm(_data);
            if(result.IsSuccess&&result.Value is{Status:"Applied"})Close();
            else _message.Text=result.Error??"El servidor no confirmó la importación. Conserva esta revisión y consulta el historial antes de reintentar.";
        }
        finally{_busy=false;_progress.Visibility=Visibility.Collapsed;Actions();}
    }
    private Task Copy()
    {
        var selected=_rows.SelectedItems.Cast<PlanningImportInspectionRow>().ToArray();if(selected.Length==0)return Task.CompletedTask;
        var package=new DataPackage();package.SetText(string.Join("\r\n",selected.Select(r=>string.Join('\t',Values(r).Select(v=>(v??"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' '))))));Clipboard.SetContent(package);Clipboard.Flush();return Task.CompletedTask;
    }
    private static string?[] Values(PlanningImportInspectionRow r)=>[r.Job,r.OriginalTest,r.Equivalence,r.Laboratory,r.Service,r.InDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),r.DueDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),r.Buyer,r.Vendor,r.Usd?.ToString(CultureInfo.InvariantCulture),r.OfficialState,r.Explanation];
    private async Task Export()
    {
        var csv=new StringBuilder("\uFEFFJOB,Prueba original,Equivalencia,Laboratorio,Servicio,Ingreso,Due Date,Buyer,Vendor,USD,Estado fuente,Motivo\r\n");
        foreach(var row in _visible)csv.AppendLine(string.Join(',',Values(row).Select(PlanningReviewExport.Cell)));
        try{var path=await PlanningUi.PickFile(_layout.XamlRoot,true);if(path is not null)await File.WriteAllTextAsync(path,csv.ToString(),new UTF8Encoding(false));}catch(Exception e)when(e is IOException or UnauthorizedAccessException){_message.Text=e.Message;}
    }
    private async Task OpenDossier()
    {
        if(_rows.SelectedItem is not PlanningImportInspectionRow{EpisodeId:{} id})return;
        var existing=await _api.Dossier(id,CancellationToken.None);
        if(existing.IsSuccess)await _open(id);else _message.Text="JOB nuevo del lote: el expediente y la edición auditada estarán disponibles después de confirmar la importación.";
    }
    private async Task Classify()
    {
        if(_rows.SelectedItem is not PlanningImportInspectionRow{OriginalTest:{} original}||!_canClassify)return;
        await ClassifyOriginal(original);
    }
    private async Task ClassifyOriginal(string original)
    {
        if(_busy||!_canClassify)return;
        _busy=true;Actions();_progress.Visibility=Visibility.Visible;
        try
        {
            var result=await PlanningEquivalenceEditor.Show(_api,_layout.XamlRoot,original);if(!result)return;
            var refreshed=await _reload();if(refreshed is not null){_data=refreshed;_defer.IsChecked=false;Paint();}else _message.Text="Clasificación guardada. Cierra y vuelve a validar los archivos antes de confirmar.";
        }
        finally{_busy=false;_progress.Visibility=Visibility.Collapsed;Actions();}
    }
}

internal static class PlanningReviewExport
{
    public static string Cell(string? value){var text=value??"";if(text.Length>0&&"=+-@\t\r".Contains(text[0],StringComparison.Ordinal))text="'"+text;return "\""+text.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";}
}

internal static class PlanningEquivalenceEditor
{
    private sealed record Choice(PlanningEquivalence Map,string Label);
    public static async Task<bool> Show(PlanningApiClient api,XamlRoot root,string original)
    {
        var result=await api.Equivalences(CancellationToken.None);if(!result.IsSuccess||result.Value is null)return false;
        var current=result.Value.FirstOrDefault(m=>m.OriginalTest.Equals(original,StringComparison.OrdinalIgnoreCase));
        var search=new LimsSearchSelect{PlaceholderText="Buscar clasificación del catálogo",DisplayMemberPath=nameof(Choice.Label),ItemsSource=result.Value.Where(m=>!m.NoProgram).Select(m=>new Choice(m,$"{m.OriginalTest} · {m.Equivalence} · {m.Laboratory}")).ToArray()};
        TextBox eq=PlanningUi.Field("Nombre de Planificación",current?.Equivalence),lab=PlanningUi.Field("Laboratorio",current?.Laboratory),reason=PlanningUi.Field("Motivo y fuente verificable",max:1000);
        AutomationProperties.SetName(eq,"Nombre de Planificación");AutomationProperties.SetName(lab,"Laboratorio de equivalencia");AutomationProperties.SetName(reason,"Motivo de clasificación");
        var no=new CheckBox{Content="NO PROGRAMAR",IsChecked=current?.NoProgram==true};
        search.SelectionChanged+=(_,_)=>{if(search.SelectedItem is Choice{Map:{} map}){eq.Text=map.Equivalence??"";lab.Text=map.Laboratory??"";}};
        var message=PlanningUi.Text("",12,true);var body=PlanningUi.Stack(PlanningUi.Text(original,15),search,eq,lab,no,reason,message);
        var dialog=new ContentDialog{XamlRoot=root,Title="Asignar nombre de Planificación",Content=new ScrollViewer{Content=body,MaxHeight=470},PrimaryButtonText="Guardar clasificación",CloseButtonText="Dejar pendiente",DefaultButton=ContentDialogButton.Close};
        var saved=false;
        dialog.PrimaryButtonClick+=async(_,e)=>{e.Cancel=true;var deferral=e.GetDeferral();dialog.IsPrimaryButtonEnabled=false;try{var response=await api.SaveEquivalence(new(original,eq.Text,lab.Text,no.IsChecked==true,current?.Version,reason.Text),CancellationToken.None);if(response.IsSuccess){saved=true;dialog.Hide();}else message.Text=response.Error??"No se guardó.";}finally{dialog.IsPrimaryButtonEnabled=true;deferral.Complete();}};
        await dialog.ShowAsync();return saved;
    }
}

public sealed class PlanningImportSummaryWindow : Window
{
    public PlanningImportSummaryWindow(PlanningImportInspection data,Func<Guid,Task> jobs,Func<Guid,Task> reviews)
    {
        Title="Resumen de importación";var p=data.Preview;var layout=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);layout.Padding=new(24);layout.Background=PlanningUi.Brush("LimsBackgroundBrush");
        var heading=PlanningImportVisuals.Heading(LimsIconKind.Check,"Importación guardada",$"{p.Cut.Day:yyyy-MM-dd} · {data.ActorName??"Usuario no informado"}",PlanningUi.Brush("LimsSuccessBrush"),24);
        var source=PlanningUi.Text($"Lote {p.Id} · {data.AppliedAt?.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd HH:mm:ss} · corte {p.Cut.Window}",12,true);
        PlanningUi.Place(layout,PlanningUi.Stack(heading,source),0);
        var metrics=PlanningImportVisuals.Metrics(
            PlanningImportVisuals.Metric("JOBs nuevos",p.Operational?.NewJobs??p.NewJobs,"JOBs nuevos en la tabla activa","NewJobs"),
            PlanningImportVisuals.Metric("Nuevos JOB + prueba",p.Operational?.NewTests??p.NewTests,"Combinaciones de la carga incremental","NewTests"),
            PlanningImportVisuals.Metric("JOBs actualizados",p.UpdatedJobs,"Datos de fuente actualizados","Admission"),
            PlanningImportVisuals.Metric("Pruebas existentes",data.ExistingTests,"Historial conservado","ExistingTests"));
        var body=PlanningUi.Stack(metrics,
            PlanningUi.Text($"{p.UnchangedJobs:N0} JOBs existentes sin cambios",13,true),
            PlanningUi.Text($"{p.Changes.Where(c=>c.Entity=="WIP"&&c.Action=="UpdateSource").Select(c=>c.EpisodeId).Distinct().Count():N0} cambios de WIP · {p.LinkedManualTests:N0} vínculos manuales · {p.PendingReview:N0} observaciones de revisión del lote",14),
            PlanningUi.Text("Las novedades pueden coincidir en un JOB; no son categorías sumables ni equivalen a pendientes actuales.",12,true),
            PlanningUi.Text($"Inventario de episodios: {data.JobsBefore:N0} antes → {data.JobsAfter:N0} después · ejecuciones: {data.TestsBefore:N0} → {data.TestsAfter:N0}",13),
            PlanningImportVisuals.Heading(LimsIconKind.Preparations,"Distribución por laboratorio","Pruebas nuevas y existentes del lote seleccionado.",size:17));body.Spacing=12;
        foreach(var lab in data.Laboratories)
        {
            var label=PlanningUi.Text(lab.Laboratory,14);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            body.Children.Add(PlanningUi.Surface(PlanningUi.Split(PlanningUi.Row(new LimsIcon{Icon=LimsIconKind.Preparations,Size=18},label),PlanningUi.Text($"{lab.NewTests:N0} nuevas · {lab.ObservedTests:N0} existentes · {lab.NoProgram:N0} NO PROGRAMAR (incluidas)",12,true))));
        }
        var notices=PlanningUi.Stack(PlanningImportVisuals.Heading(LimsIconKind.Alerts,"Avisos del lote",$"{p.Issues.Count(i=>!i.Blocking):N0} avisos · {p.Issues.Count(i=>i.Blocking):N0} errores críticos",PlanningUi.Brush("LimsWarningBrush"),17));
        foreach(var issue in p.Issues)notices.Children.Add(PlanningUi.Text($"{issue.File} · {issue.Message}",12,true));
        body.Children.Add(PlanningUi.Surface(notices));
        PlanningUi.Place(layout,new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new(6,18,6,18)},1);
        Button open=PlanningImportVisuals.Action("Ver registros importados",LimsIconKind.Jobs,async()=>{await jobs(p.Id);Close();},true),pending=PlanningImportVisuals.Action("Revisar pendientes",LimsIconKind.ReviewQueue,async()=>{await reviews(p.Id);Close();}),close=PlanningImportVisuals.Action("Cerrar",LimsIconKind.Cancel,()=>{Close();return Task.CompletedTask;});
        var actions=PlanningUi.Row(close,pending,open);actions.HorizontalAlignment=HorizontalAlignment.Right;
        PlanningUi.Place(layout,PlanningUi.Surface(actions),2);Content=layout;ConsultationVisuals.FitWindow(this,1100,790);AppWindow.SetIcon("Assets/Branding/LIMS.ico");
        layout.Loaded+=(_,_)=>{if(Motion.Enabled)Motion.Enter(layout,y:4,milliseconds:140);};
    }
}
