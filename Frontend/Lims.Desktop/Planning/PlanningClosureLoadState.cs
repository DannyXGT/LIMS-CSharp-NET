using Lims.Contracts.Errors;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

internal sealed partial class PlanningClosuresView
{
    private readonly Border _loadState=new(){Visibility=Visibility.Collapsed};
    private readonly TextBlock _loadTitle=PlanningUi.Text("",20),_loadMessage=PlanningUi.Text("",13,true),_supportText=PlanningUi.Text("",12,true);
    private readonly LimsIcon _loadIcon=new(){Size=26,VerticalAlignment=VerticalAlignment.Top};
    private readonly StackPanel _loadActions=PlanningUi.Row();
    private readonly Expander _support=new(){Header="Detalles para soporte",HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly Button _refresh,_export;
    private Button _retryLoad=null!,_resetFilters=null!;
    private bool _loadFailed;

    private Grid LoadSurface()
    {
        var surface=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));surface.RowSpacing=12;
        PlanningUi.Place(surface,_table,1);
        _retryLoad=ConsultationVisuals.Action("Reintentar",LimsIconKind.Refresh,()=>Load(),true);
        _resetFilters=ConsultationVisuals.Action("Limpiar filtros",LimsIconKind.ClearFilters,ResetFilters);
        _loadActions.Children.Add(_retryLoad);_loadActions.Children.Add(_resetFilters);_loadActions.Spacing=8;
        _loadTitle.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        AutomationProperties.SetLiveSetting(_loadTitle,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _supportText.IsTextSelectionEnabled=true;
        var copy=Button("Copiar diagnóstico",()=>{Copy(_supportText.Text);return Task.CompletedTask;});
        _support.Content=PlanningUi.Stack(_supportText,copy);
        var body=PlanningUi.Stack(_loadTitle,_loadMessage,_loadActions,_support);body.Spacing=10;
        var layout=new Grid{ColumnSpacing=16};layout.ColumnDefinitions.Add(new(){Width=GridLength.Auto});layout.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        layout.Children.Add(_loadIcon);Grid.SetColumn(body,1);layout.Children.Add(body);
        _loadState.Child=new ScrollViewer{Content=layout,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};_loadState.Padding=new(24);_loadState.Margin=new(16);
        _loadState.Background=PlanningUi.Brush("LimsSurfaceBrush");_loadState.BorderThickness=new(1);_loadState.CornerRadius=new(10);
        AutomationProperties.SetName(_loadState,"Estado de carga de Cierres");PlanningUi.Place(surface,_loadState,0);
        return surface;
    }

    private void ShowLoadState(string title,string message,bool failed=false,bool loading=false)
    {
        var retained=_rows.Count>0;
        _loadTitle.Text=title;_loadTitle.FontSize=retained?16:20;_loadMessage.Text=message;
        _loadIcon.Icon=failed?LimsIconKind.Error:loading?LimsIconKind.Refresh:LimsIconKind.Search;
        _loadIcon.Foreground=PlanningSheetGrid.Color(failed?"#F2BA68":"#69B8F7");
        _loadState.BorderBrush=PlanningSheetGrid.Color(failed?"#765C35":"#2A465B");
        _loadState.MaxWidth=retained?double.PositiveInfinity:760;
        _loadState.MaxHeight=retained?200:double.PositiveInfinity;
        _loadState.HorizontalAlignment=retained?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
        _loadState.VerticalAlignment=retained?VerticalAlignment.Top:VerticalAlignment.Center;
        _loadState.Margin=retained?new(0):new(16);Grid.SetRowSpan(_loadState,retained?1:2);
        _loadState.Visibility=Visibility.Visible;_table.Visibility=retained?Visibility.Visible:Visibility.Collapsed;
        _loadActions.Visibility=loading?Visibility.Collapsed:Visibility.Visible;
        _retryLoad.Visibility=failed?Visibility.Visible:Visibility.Collapsed;
        _resetFilters.Visibility=failed?Visibility.Collapsed:Visibility.Visible;
        _support.Visibility=failed?Visibility.Visible:Visibility.Collapsed;_support.IsExpanded=false;
    }

    private void LoadFailure(string? message,int status=0,string? code=null,string? correlation=null)
    {
        _loadFailed=true;_export.IsEnabled=_previous.IsEnabled=_next.IsEnabled=false;Notice(null);
        if(_rows.Count==0)_footerActions.Visibility=_selection.Visibility=Visibility.Collapsed;
        var schema=code==ErrorCodes.DatabaseSchemaOutOfDate;
        // Old API versions may send only the explanatory message.
        schema|=message?.Contains("base de datos no tiene todas las actualizaciones",StringComparison.OrdinalIgnoreCase)==true;
        var title=schema?"Cierres necesita una actualización del servidor":status==404?"Cierres no está disponible en esta API":status is 401 or 403?"No tiene acceso a Cierres":"No se pudieron cargar los cierres";
        var next=schema?"El servidor informó que faltan actualizaciones de la base de datos. Solicite al administrador revisar la compatibilidad de la API y las migraciones de Planificación. Después, reintente.":
            status==404?"Solicite al administrador comprobar la dirección y la versión de la API configurada. Después, reintente.":
            status is 401 or 403?"Revise su sesión y solicite verificar el permiso de acceso al módulo.":
            (message??"No se recibió una respuesta válida del servidor.")+" Reintente; si el problema continúa, comparta el diagnóstico con soporte.";
        if(_rows.Count>0)next+=" Se conserva la última consulta; los datos pueden estar desactualizados.";
        ShowLoadState(title,next,true);
        _supportText.Text="Operación: consultar Cierres\nGET /api/planning/closures\n"+
            $"Estado HTTP: {(status==0?"sin respuesta HTTP":status.ToString(System.Globalization.CultureInfo.InvariantCulture))}\n"+
            (code is null?"":$"Código: {code}\n")+(correlation is null?"":$"Referencia: {correlation}\n")+
            $"Respuesta: {message??"Sin detalle del servidor."}"+
            (correlation is null?"":"\nSoporte IIS: sitio de la API > Explorar > web.config > aspNetCore.stdoutLogFile. Busque la referencia en esa ruta de logs, en la entrada 'Unexpected API failure'.");
        _status.Text=_rows.Count>0?"Última consulta conservada · actualización pendiente":"Consulta sin completar";
        if(_rows.Count==0)_count.Text="Sin cargar";
    }

    private Task ResetFilters()
    {
        _clearing=true;_search.Text=_lab.Text=_from.Text=_until.Text="";
        _scope.SelectedIndex=_state.SelectedIndex=_sort.SelectedIndex=0;_selectedDates=_selectedTimes=null;UpdateCalendarLabels();_clearing=false;
        return Load();
    }
}
