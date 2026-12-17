using System.Globalization;
using Lims.Contracts.Physical;
using Lims.DesignSystem.Controls;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalProgrammingView
{
    private readonly Dictionary<string,TextBlock> _tabCounts=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Border> _tabIndicators=new(StringComparer.Ordinal);
    private readonly TextBlock _stationGuide=PlanningUi.Text("",12,true),_environment=PlanningUi.Text("",11,true);
    private readonly Button _clearFilters=PhysicalVisuals.Command("Limpiar",()=>Task.CompletedTask);
    private readonly PhysicalNotifications _notifications=new();
    private readonly Grid _layoutPanel=new(){RowSpacing=12};
    private readonly Grid _workPanel=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);
    private Button _actionButton=null!,_stationAction=null!;
    private Flyout _readerFlyout=null!,_filterFlyout=null!;
    private static Button Command(string label,Func<Task> action)=>PhysicalVisuals.Command(label,action);

    private void BuildLayout()
    {
        Background=PlanningUi.Brush("LimsBackgroundBrush");RequestedTheme=ElementTheme.Dark;
        ChildrenTransitions=new TransitionCollection{new EntranceThemeTransition{IsStaggeringEnabled=false}};
        _layoutPanel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        _layoutPanel.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        _workPanel.RowSpacing=8;
        BuildHeader();BuildStations();BuildToolbar();BuildFeedback();
        var table=new Grid();table.Children.Add(_sheet);
        _empty.HorizontalAlignment=HorizontalAlignment.Center;_empty.VerticalAlignment=VerticalAlignment.Center;_empty.MaxWidth=420;
        foreach(var text in _empty.Children.OfType<TextBlock>())text.TextAlignment=TextAlignment.Center;
        table.Children.Add(_empty);
        var tableHost=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));tableHost.RowSpacing=0;
        PlanningUi.Place(tableHost,_progress,0);PlanningUi.Place(tableHost,table,1);
        PlanningUi.Place(_workPanel,PhysicalVisuals.Panel(tableHost,new Thickness(0)),3);
        _previous=PhysicalVisuals.Command("Anterior",async()=>{if(_page>1){_page--;await Load();}},enabledAfter:()=>!_loading&&_page>1);
        _next=PhysicalVisuals.Command("Siguiente",async()=>{if(_page*500<_total){_page++;await Load();}},enabledAfter:()=>!_loading&&_page*500<_total);
        var footer=PlanningUi.Split(_totalText,PlanningUi.Row(_pageText,_previous,_next));
        _totalText.FontSize=_pageText.FontSize=11;
        PlanningUi.Place(_workPanel,footer,4);
        PlanningUi.Place(_layoutPanel,PhysicalVisuals.Panel(_workPanel,new Thickness(12,10,12,8)),1);
        Children.Add(_layoutPanel);Children.Add(_notifications);
    }

    private void BuildHeader()
    {
        var title=PlanningUi.Text("Programación Física",23);title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var subtitle=PlanningUi.Text("Ensayos, partes y trazabilidad del laboratorio",12,true);
        var captions=PlanningUi.Stack(title,subtitle);captions.Spacing=3;
        var icon=new Border{Child=new LimsIcon{Icon=LimsIconKind.Preparations,Size=22,Foreground=PlanningUi.Brush("LimsAccentBrush")},Width=42,Height=42,CornerRadius=new CornerRadius(10),Background=PlanningUi.Brush("LimsAccentSoftBrush")};
        var identity=PlanningUi.Row(icon,captions);identity.Spacing=12;
        ToolTipService.SetToolTip(identity,PlanningUi.Stack(_user,_role));
        _header=new Border{Child=identity,Padding=new Thickness(2,2,2,4)};
        PlanningUi.Place(_layoutPanel,_header,0);
        _actionButton=ConsultationVisuals.Action("Acciones",LimsIconKind.ChevronDown,()=>Task.CompletedTask);
        BuildActionsFlyout();
    }

    private void BuildStations()
    {
        var rail=new Grid{ColumnSpacing=4};var index=0;
        foreach(var tab in Tabs)
        {
            rail.ColumnDefinitions.Add(new(){Width=GridLength.Auto});var key=tab;
            var label=PlanningUi.Text(tab=="General"?"General":tab=="Unconfigured"?"Sin ruta":PhysicalStations.Label(tab),13);
            label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;label.TextWrapping=TextWrapping.NoWrap;
            var count=PlanningUi.Text("—",11,true);_tabCounts.Add(key,count);
            var badge=new Border{Child=count,Padding=new Thickness(6,2,6,2),CornerRadius=new CornerRadius(4),Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush")};
            var content=PlanningUi.Row(label,badge);content.Spacing=8;
            var button=Command("",()=>SelectTab(key));button.Content=content;
            button.MinHeight=36;button.Padding=new Thickness(12,6,12,6);button.CornerRadius=new CornerRadius(6);
            button.BorderThickness=new Thickness(0);button.HorizontalContentAlignment=HorizontalAlignment.Center;
            AutomationProperties.SetName(button,label.Text);
            ToolTipService.SetToolTip(button,tab=="General"?"Consultar todos los ensayos físicos":"Consultar y registrar "+label.Text.ToLowerInvariant());
            var cell=new Grid();cell.Children.Add(button);
            var indicator=new Border{Height=2,Margin=new Thickness(12,0,12,0),CornerRadius=new CornerRadius(1),Background=PlanningUi.Brush("LimsAccentBrush"),VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
            cell.Children.Add(indicator);_tabIndicators.Add(key,indicator);_tabButtons.Add(key,button);
            Grid.SetColumn(cell,index++);rail.Children.Add(cell);
        }
        _stationAction=PhysicalVisuals.Command("",()=>{if(_activeTab=="Cut")IdentifySelected();else if(_activeTab=="Unconfigured")_ = OpenSelected();else if(_activeTab=="Prepare")BeginAction("Forms");return Task.CompletedTask;});
        var navigation=new ScrollViewer{Content=rail,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalAlignment=HorizontalAlignment.Left};
        PlanningUi.Place(_workPanel,PlanningUi.Split(navigation,_stationAction),0);
    }

    private void BuildToolbar()
    {
        _search.Header=null;_search.MinWidth=160;_search.PlaceholderText="Buscar JOB, prueba, cliente o prioridad…";
        _search.Padding=new Thickness(34,8,10,8);AutomationProperties.SetName(_search,"Buscar en toda la programación física");
        var search=new Grid();search.Children.Add(_search);
        search.Children.Add(new LimsIcon{Icon=LimsIconKind.Search,Size=16,Margin=new Thickness(11,0,0,0),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Foreground=PlanningUi.Brush("LimsTextSecondaryBrush"),IsHitTestVisible=false});
        _test.Header="Prueba";_test.MinWidth=220;
        var inactive=new CheckBox{Content="Incluir retirados / retenidos"};
        _filterFlyout=StyledFlyout();TrackFlyout(_filterFlyout);
        _filterFlyout.Content=PlanningUi.Stack(PlanningUi.Text("Filtrar programación",17),_test,_customerFilter,_priorityFilter,inactive,PhysicalVisuals.Command("Aplicar filtros",async()=>{_includeInactive=inactive.IsChecked==true;_filterFlyout.Hide();_page=1;await Load();},true));
        _clearFilters.Click+=async(_,_)=>{_search.Text=_test.Text=_customerFilter.Text=_priorityFilter.Text="";inactive.IsChecked=false;_includeInactive=false;_page=1;await Load();};
        var searchButton=PhysicalVisuals.Command("Buscar",async()=>{_page=1;await Load();},true);
        var filters=ConsultationVisuals.Action("Filtros",LimsIconKind.Filter,()=>Task.CompletedTask);filters.Flyout=_filterFlyout;
        PlanningUi.Place(_workPanel,PlanningUi.Split(search,PlanningUi.Row(searchButton,_clearFilters,filters,_actionButton)),1);
    }

    private void BuildFeedback()
    {
        _readerFlyout=StyledFlyout();TrackFlyout(_readerFlyout);
        _readerButton=Command("",()=>Task.CompletedTask);_readerButton.Flyout=_readerFlyout;
        _readerButton.MinHeight=28;_readerButton.Padding=new Thickness(8,3,8,3);
        _readerSummary.MaxWidth=210;_readerSummary.TextWrapping=TextWrapping.NoWrap;_readerSummary.TextTrimming=TextTrimming.CharacterEllipsis;
        _readerButton.Content=PlanningUi.Row(new LimsIcon{Icon=LimsIconKind.Digitization,Size=14},_readerDot,_readerSummary,new LimsIcon{Icon=LimsIconKind.ChevronDown,Size=10});
        AutomationProperties.SetName(_readerButton,"Conexión y actividad del lector");
        var connection=new ComboBox{MinWidth=300,Header="Conexión",Style=(Style)Application.Current.Resources["LimsCompactComboBoxStyle"]};
        var speed=new ComboBox{Header="Velocidad COM",ItemsSource=new[]{9600,19200,38400,57600,115200},SelectedItem=_readerBaud,Style=(Style)Application.Current.Resources["LimsCompactComboBoxStyle"]};
        AutomationProperties.SetName(connection,"Puerto del scanner");AutomationProperties.SetName(speed,"Velocidad del scanner");
        var hint=PlanningUi.Text("Puerto abierto confirma la conexión COM. El contador confirma que llegaron datos. USB teclado se confirma con la primera lectura.",12,true);hint.MaxWidth=340;
        _reader.MaxWidth=_readerActivity.MaxWidth=340;
        _readerFlyout.Opening+=async(_,_)=>
        {
            try
            {
                var ports=await Task.Run(ReportScanner.Ports);if(_disposed)return;
                connection.Items.Clear();connection.Items.Add("Automático · scanner USB / COM");connection.Items.Add("USB teclado");foreach(var port in ports)connection.Items.Add(port);
                connection.SelectedIndex=_readerPort=="keyboard"?1:0;
                if(_readerPort is not null&&_readerPort!="keyboard")connection.SelectedItem=ports.FirstOrDefault(p=>p.Path==_readerPort)??(object)connection.Items[0];
            }
            catch(Exception error)when(error is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException){hint.Text="No se pudieron enumerar puertos. Revise los permisos de Windows.";}
        };
        _readerFlyout.Content=PlanningUi.Stack(PlanningUi.Text("Conexión del lector",16),_reader,_readerActivity,connection,speed,hint,
            Command("Aplicar conexión",()=>{_readerPort=connection.SelectedIndex==1?"keyboard":(connection.SelectedItem as ReportScannerPort)?.Path;_readerBaud=speed.SelectedItem is int value?value:9600;_readerFlyout.Hide();RestartReader();return Task.CompletedTask;}),
            Command("Reconectar · F8",()=>{_readerFlyout.Hide();RestartReader();return Task.CompletedTask;}),
            Command("Pausar lecturas",()=>{_readerFlyout.Hide();_scannerPaused=true;_keyboard.Clear();UpdateCommands();return Task.CompletedTask;}));
        _status.FontSize=11;_status.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var badge=new Border{Child=_status,Background=PlanningUi.Brush("LimsSurfaceSecondaryBrush"),Padding=new Thickness(8,4,8,4),CornerRadius=new CornerRadius(4)};
        var guide=PlanningUi.Row(badge,_stationGuide);guide.Spacing=10;
        var feedback=PlanningUi.Stack(PlanningUi.Split(guide,PlanningUi.Row(_environment,_readerButton)),_notice);feedback.Spacing=6;
        PlanningUi.Place(_workPanel,feedback,2);
    }

    private void Notify(string job,string context,string message,InfoBarSeverity severity=InfoBarSeverity.Success,Func<Task>? retry=null)
    {_receipt.Text=message;_notifications.Show(job,context,message,severity,retry);}

    private void ConfigureColumns()
    {
        _sheet.Model.Columns.Clear();
        var extra=(int)Math.Floor(_sheet.ActualWidth)-2-(_activeTab is "General" or "Unconfigured"?970:980);
        var testExtra=Math.Max(0,extra)/4;
        var columns=new List<SheetColumn>{new("Job","JOB",120),new("DueDate","ENTREGA",85),new("Test","PRUEBA",150+testExtra)};
        if(_activeTab is "General" or "Unconfigured")columns.AddRange([new("Priority","PRIORIDAD",90),new("Customer","CLIENTE",Math.Max(120,185+extra-testExtra)),new("Schedule","HORARIO",80),new("Admin","CONDICIÓN",115)]);
        else columns.AddRange([new("StationState","ESTADO",90),new("Actor","RESPONSABLE",Math.Max(120,155+extra-testExtra)),new("Date","FECHA",85),new("Time","HORA",75),new("Shift","TURNO",75)]);
        columns.Add(new("Progress","AVANCE",145));_sheet.Model.Columns.AddRange(columns);_sheet.RebuildColumns();
    }

    private void UpdateCommands()
    {
        var profile=_profile();_user.Text=profile?.Name??"Sesión activa";_role.Text="Rol: "+(profile?.Role??"—");
        UpdateReaderState();
        foreach(var (tab,button) in _tabButtons)
        {
            var selected=tab==_activeTab;var count=_counts?.GetValueOrDefault(tab);
            _tabCounts[tab].Text=count is {} value?value.ToString("N0",CultureInfo.CurrentCulture):"—";
            button.Background=PlanningUi.Brush(selected?"LimsAccentSoftBrush":"LimsSurfaceBrush");
            _tabIndicators[tab].Opacity=selected?1:0;
            _tabCounts[tab].Foreground=PlanningUi.Brush(selected?"LimsAccentBrush":"LimsTextSecondaryBrush");
            AutomationProperties.SetItemStatus(button,selected?"Pestaña activa":"");
        }
        _clearFilters.Visibility=string.IsNullOrWhiteSpace(_search.Text+_test.Text+_customerFilter.Text+_priorityFilter.Text)&&!_includeInactive?Visibility.Collapsed:Visibility.Visible;
        _environment.Text="Turno "+(_shift.SelectedItem as string??"—");
        _stationAction.Visibility=_activeTab=="Cut"&&Has(PhysicalPermissions.Cut)||_activeTab=="Prepare"&&Has(PhysicalPermissions.Forms)||_activeTab=="Unconfigured"&&Has(PhysicalPermissions.Configure)?Visibility.Visible:Visibility.Collapsed;
        _stationAction.Content=_activeTab=="Cut"?"Identificar partes":_activeTab=="Unconfigured"?"Configurar ruta":"Generar hojas";_stationAction.IsEnabled=_trackingReady;
        _previous.IsEnabled=!_loading&&_page>1;_next.IsEnabled=!_loading&&_page*500<_total;
        if(_popupCount==0)RefreshActions();
    }

    private void BeginAction(string mode){_actionMode=mode;_scannerPaused=false;_keyboard.Clear();Notify("Programación Física",mode=="Stickers"?"Generar stickers":"Generar formatos",mode=="Stickers"?"Escanee la worksheet para generar stickers. Esta acción no registra Corte.":"Escanee el sticker; después seleccione el método y la cantidad de formatos.",InfoBarSeverity.Informational);UpdateCommands();FocusScanner();}
    private Task ToggleTableOnly(){_tableOnly=!_tableOnly;_header.Visibility=_tableOnly?Visibility.Collapsed:Visibility.Visible;UpdateCommands();return Task.CompletedTask;}
}
