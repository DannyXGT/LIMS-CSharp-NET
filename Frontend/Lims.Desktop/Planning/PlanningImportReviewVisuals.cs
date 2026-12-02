using System.Globalization;
using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningImportReviewWindow
{
    private void Paint()
    {
        var p=_data.Preview;
        var operational=p.Operational;
        _cards.Children.Clear();_cards.ColumnDefinitions.Clear();
        _cards.ColumnDefinitions.Add(new());
        _cards.Children.Add(PlanningImportVisuals.Metrics(
            PlanningImportVisuals.Metric("Nuevos JOB + prueba",operational?.NewTests??p.NewTests,"Combinaciones nuevas de la carga incremental","NewTests"),
            PlanningImportVisuals.Metric("JOBs nuevos",operational?.NewJobs??p.NewJobs,"JOBs que aún no están en la tabla activa","NewJobs"),
            PlanningImportVisuals.Metric("Pruebas existentes",_data.ExistingTests,"Ya registradas; conservan su historial","ExistingTests"),
            PlanningImportVisuals.Metric(operational is not null?"Emergencias nuevas":"JOBs urgentes nuevos",_data.NewEmergencies,"Pruebas con servicio prioritario del lote","Emergency")));
        foreach(var cards in _cards.Children.OfType<FrameworkElement>())if(cards.Tag is Action<bool> compactCards)compactCards(_compactReview);
        _metrics.Visibility=Visibility.Collapsed;
        _save.Content=_data.PendingEquivalences>0?"Agregar y dejar faltantes pendientes":"Agregar a Planificación";
        _footer.Text=operational is not null?$"{operational.NewTests:N0} JOB + prueba · {operational.ReadyTests:N0} clasificados · {operational.PendingTests:N0} pendientes":$"{p.NewTests:N0} pruebas nuevas";
        if(operational is null&&p.Admissions is{} admissions)_footer.Text+=$" · {admissions.Count(a=>a.State=="Active"):N0} activas · {admissions.Count(a=>a.State!="Active"):N0} fuera del trabajo activo";
        ToolTipService.SetToolTip(_footer,$"{_data.ProcessedRows:N0} filas fuente · {_data.PendingEquivalences:N0} nombres por clasificar · {p.Issues.Count(i=>i.Blocking)} errores críticos");
        _defer.Visibility=_data.PendingEquivalences>0?Visibility.Visible:Visibility.Collapsed;
        _message.Text=string.Join(" · ",p.Issues.Where(i=>i.Blocking).Select(i=>$"{i.File}, fila {i.Row}: {i.Message}"));
        BuildOverview();Filter();
    }

    private void BuildOverview()
    {
        _overviewActions.Clear();_compactSections.Clear();
        var urgent=OverviewPanel("Urgencias nuevas","Emergency","Servicios prioritarios detectados en las pruebas nuevas.",0);
        var unassigned=OverviewPanel("JOBs sin pruebas asignadas","SummaryWithoutReport","Están en Summary y requieren revisar o agregar sus pruebas.",1);
        var pair=new Grid{ColumnSpacing=14,RowSpacing=14};pair.ColumnDefinitions.Add(new());pair.ColumnDefinitions.Add(new());
        pair.RowDefinitions.Add(new(){Height=GridLength.Auto});pair.RowDefinitions.Add(new(){Height=GridLength.Auto});pair.Children.Add(urgent);pair.Children.Add(unassigned);Grid.SetColumn(unassigned,1);
        pair.SizeChanged+=(_,e)=>{var compact=e.NewSize.Width<780;Grid.SetColumnSpan(urgent,compact?2:1);Grid.SetColumn(unassigned,compact?0:1);Grid.SetRow(unassigned,compact?1:0);Grid.SetColumnSpan(unassigned,compact?2:1);};
        var body=PlanningUi.Stack(pair);body.Spacing=14;
        if(_data.Items.Any(r=>r.Category=="MissingParty"))body.Children.Add(OverviewPanel("Buyer y Vendor pendientes","MissingParty","Datos comerciales que necesitan completarse.",3));
        var pending=_data.Items.Where(r=>r.Category=="MissingEquivalence").ToArray();
        if(pending.Length>0)
        {
            var mappings=PlanningUi.Stack(PlanningUi.Split(
                PlanningImportVisuals.Heading(LimsIconKind.Equivalences,"Pendientes de clasificación","Asigna un nombre del catálogo o registra la decisión de no programar.",PlanningImportVisuals.Accent("MissingEquivalence"),17),
                PlanningImportVisuals.Badge($"{pending.Length:N0} nombres")));
            mappings.Spacing=10;
            foreach(var row in pending)
            {
                var name=PlanningUi.Text(row.OriginalTest??"Sin nombre en la fuente",14);name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;name.MaxLines=2;
                var jobs=PlanningUi.Text(row.Job,12,true);jobs.MaxLines=2;jobs.TextTrimming=TextTrimming.CharacterEllipsis;ToolTipService.SetToolTip(jobs,row.Job);
                var caption=PlanningUi.Stack(name,PlanningUi.Text($"{row.RelatedJobs:N0} JOBs relacionados",11,true),jobs);caption.Spacing=4;
                var edit=PlanningImportVisuals.Action("Clasificar",LimsIconKind.Edit,()=>ClassifyOriginal(row.OriginalTest!));
                edit.Tag=row.OriginalTest??"";edit.IsEnabled=_canClassify&&!_busy&&!string.IsNullOrWhiteSpace(row.OriginalTest);_overviewActions.Add(edit);
                var content=PlanningUi.Split(caption,edit);content.ColumnSpacing=18;edit.VerticalAlignment=VerticalAlignment.Center;
                var surface=PlanningUi.Surface(content);surface.Padding=new(14,12,14,12);mappings.Children.Add(surface);
            }
            body.Children.Add(PlanningUi.Surface(mappings));
        }
        _overview.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    }

    private Border OverviewPanel(string title,string category,string description,int section)
    {
        var items=_data.Items.Where(r=>r.Category==category).ToArray();
        var color=PlanningImportVisuals.Accent(category);
        var count=category=="Emergency"?$"{items.Select(r=>r.Job).Distinct(StringComparer.Ordinal).Count():N0} JOBs · {items.Count(r=>!string.IsNullOrWhiteSpace(r.OriginalTest)):N0} pruebas":$"{items.Length:N0} JOBs";
        var heading=PlanningImportVisuals.Heading(PlanningImportVisuals.CategoryIcon(category),title,description,color,16);
        if(heading.Tag is Action<bool> applyDensity){_compactSections.Add(applyDensity);applyDensity(_compactReview);}
        var badge=PlanningImportVisuals.Badge(count,color);badge.HorizontalAlignment=HorizontalAlignment.Left;
        var body=PlanningUi.Stack(heading,badge);body.Spacing=12;
        if(items.Length==0)
        {
            var empty=PlanningUi.Stack(PlanningImportVisuals.IconWell(LimsIconKind.Check,PlanningUi.Brush("LimsSuccessBrush"),42),PlanningUi.Text("Sin pendientes en esta sección",13,true));
            empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;
            body.Children.Add(new Grid{Height=180,Children={empty}});
        }
        else
        {
            var compact=new Style(typeof(ListViewItem)){BasedOn=(Style)Application.Current.Resources["LimsDataRowStyle"]};
            compact.Setters.Add(new Setter(FrameworkElement.MinHeightProperty,56d));compact.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
            compact.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
            var list=new ListView{ItemsSource=items,Height=224,SelectionMode=ListViewSelectionMode.None,ItemContainerStyle=compact,IsTabStop=true};
            AutomationProperties.SetName(list,title+" · "+count);
            var secondary=category=="Emergency"?"PlanningTest":category=="MissingParty"?"Explanation":"DueDateText";
            var right=category=="Emergency"?"Service":"InDateText";
            var rightCaption=category=="Emergency"?"SERVICIO":"INGRESO";
            list.ItemTemplate=(DataTemplate)XamlReader.Load($$"""
                <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:icons="using:Lims.DesignSystem.Controls">
                  <Grid MinHeight="56" Padding="0,8" ColumnSpacing="10" BorderBrush="{ThemeResource LimsBorderBrush}" BorderThickness="0,0,0,1" ToolTipService.ToolTip="{Binding Explanation}">
                    <Grid.ColumnDefinitions><ColumnDefinition Width="24"/><ColumnDefinition Width="*"/><ColumnDefinition Width="95"/></Grid.ColumnDefinitions>
                    <icons:LimsIcon Icon="Jobs" Size="17" Foreground="{ThemeResource LimsTextSecondaryBrush}"/>
                    <StackPanel Grid.Column="1" Spacing="4" VerticalAlignment="Center">
                      <TextBlock Text="{Binding Job}" FontSize="13" FontWeight="SemiBold" Foreground="{ThemeResource LimsTextPrimaryBrush}" TextTrimming="CharacterEllipsis" ToolTipService.ToolTip="{Binding Job}"/>
                      <TextBlock Text="{Binding {{secondary}}, TargetNullValue='No informado'}" FontSize="11" Foreground="{ThemeResource LimsTextSecondaryBrush}" TextTrimming="CharacterEllipsis"/>
                    </StackPanel>
                    <StackPanel Grid.Column="2" Spacing="4" VerticalAlignment="Center">
                      <TextBlock Text="{{rightCaption}}" FontSize="9" Foreground="{ThemeResource LimsTextSecondaryBrush}"/>
                      <TextBlock Text="{Binding {{right}}, TargetNullValue='No informado'}" FontSize="11" Foreground="{ThemeResource LimsTextPrimaryBrush}" TextTrimming="CharacterEllipsis"/>
                    </StackPanel>
                  </Grid>
                </DataTemplate>
                """);
            body.Children.Add(list);
        }
        var open=PlanningImportVisuals.Action("Ver detalle",LimsIconKind.ChevronRight,()=>{_section.SelectedIndex=section;return Task.CompletedTask;});
        open.HorizontalAlignment=HorizontalAlignment.Right;open.IsEnabled=!_busy;_overviewActions.Add(open);
        body.Children.Add(open);
        var panel=PlanningUi.Surface(body);panel.Padding=new(16);panel.CornerRadius=new(12);return panel;
    }
}
