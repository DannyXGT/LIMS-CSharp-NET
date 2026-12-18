using Lims.Contracts.Physical;
using Lims.DesignSystem.Controls;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Lims.Desktop.Physical;

public sealed partial class PhysicalProgrammingView
{
    private int _popupCount;
    private static Style PresenterStyle(Type type,Thickness padding)=>new(type)
    {
        Setters=
        {
            new Setter(FrameworkElement.RequestedThemeProperty,ElementTheme.Dark),
            new Setter(Control.BackgroundProperty,PlanningUi.Brush("LimsSurfaceElevatedBrush")),
            new Setter(Control.ForegroundProperty,PlanningUi.Brush("LimsTextPrimaryBrush")),
            new Setter(Control.BorderBrushProperty,PlanningUi.Brush("LimsBorderBrush")),
            new Setter(Control.BorderThicknessProperty,new Thickness(1)),
            new Setter(Control.CornerRadiusProperty,new CornerRadius(10)),
            new Setter(Control.PaddingProperty,padding)
        }
    };
    private static Flyout StyledFlyout()=>new()
    {
        Placement=FlyoutPlacementMode.BottomEdgeAlignedRight,
        FlyoutPresenterStyle=PresenterStyle(typeof(FlyoutPresenter),new Thickness(16))
    };
    private void BuildActionsFlyout()
    {
        _actions=new MenuFlyout
        {
            Placement=FlyoutPlacementMode.BottomEdgeAlignedRight,
            MenuFlyoutPresenterStyle=PresenterStyle(typeof(MenuFlyoutPresenter),new Thickness(6))
        };
        _actionButton.Flyout=_actions;TrackFlyout(_actions);
    }
    private void TrackFlyout(FlyoutBase flyout)
    {
        flyout.Opened+=(_,_)=>{_popupCount++;_keyboard.Clear();UpdateReaderState();};
        flyout.Closed+=(_,_)=>{_popupCount=Math.Max(0,_popupCount-1);if(!_disposed){UpdateCommands();FocusScanner();}};
    }
    private void UpdateReaderState()
    {
        _status.Text=ScanMode is null?"Consulta":CanCapture?"Escaneo habilitado":"Lectura en pausa";
        _status.Foreground=PlanningUi.Brush(CanCapture?"LimsSuccessBrush":"LimsTextSecondaryBrush");
        _stationGuide.Text=_actionMode=="Stickers"?"Generar stickers · escanee la worksheet":_actionMode=="Forms"?"Imprimir formato · escanee el sticker":_activeTab=="Unconfigured"?"Pruebas pendientes de configurar sus estaciones":_activeTab=="General"?"Escanee la worksheet para imprimir stickers o seleccione una estación":_scannerPaused?"Pulse F8 para reactivar":_windows.Count>0?"Continúe en la ventana del ensayo":_popupCount>0?"Cierre el menú para continuar escaneando":CanCapture?(_activeTab=="Prepare"?"Sticker: imprimir formato · Hoja: enviar a verificación":_activeTab=="Verify"?"Escanee la hoja para transcribir y verificar":PhysicalStations.Label(_activeTab)+" · escanee directamente"):"Escaneo no disponible en esta estación";
    }
    private void RefreshActions()
    {
        _actions.Items.Clear();
        if(Has(Lims.Contracts.DailyProgramming.DailyProgrammingPermissions.View))Add("Programación diaria y portal",LimsIconKind.Calendar,()=>Show("daily",()=>new DailyProgrammingWindow(_api,_permissions)));
        if(Has(PhysicalPermissions.Stickers))Add("Generar stickers",LimsIconKind.Add,()=>BeginAction("Stickers"),_trackingReady);
        if(_actionMode is not null)Add("Volver al escaneo de la estación",LimsIconKind.ChevronLeft,()=>{_actionMode=null;_keyboard.Clear();UpdateCommands();FocusScanner();});
        if(Has(PhysicalPermissions.Stickers))Add("Impresión de stickers",LimsIconKind.Print,()=>Show("print",()=>new PhysicalPrintWindow(_api)),_trackingReady);
        if(_actions.Items.Count>0)_actions.Items.Add(new MenuFlyoutSeparator());
        Add("Actualizar programación",LimsIconKind.Refresh,()=>_ = Load(),!_loading);
        Add(_tableOnly?"Mostrar encabezado":"Solo tabla",LimsIconKind.Maximize,()=>_ = ToggleTableOnly());
        Add(_scannerPaused?"Lector automático · pausado":"Lector automático",LimsIconKind.Digitization,()=>DispatcherQueue.TryEnqueue(()=>_readerFlyout.ShowAt(_actionButton)));
        if(_failed is not null)Add("Reintentar lectura pendiente",LimsIconKind.Refresh,()=>_ = Retry());
        var shifts=new MenuFlyoutSubItem{Text="Turno · "+(_shift.SelectedItem as string??"—"),Icon=new SymbolIcon(Symbol.Calendar)};
        foreach(var label in new[]{"Diurno","Nocturno"})
        {
            var selected=label;var choice=new ToggleMenuFlyoutItem{Text=label,IsChecked=label==_shift.SelectedItem as string};
            choice.Click+=(_,_)=>{_shift.SelectedItem=selected;UpdateCommands();};shifts.Items.Add(choice);
        }
        _actions.Items.Add(shifts);
        void Add(string label,LimsIconKind icon,System.Action handler,bool enabled=true)
        {
            var item=new MenuFlyoutItem{Text=label,IsEnabled=enabled,MinHeight=38,FontSize=13};LimsIcon.SetNavigationIcon(item,icon);
            item.Click+=(_,_)=>handler();_actions.Items.Add(item);
        }
    }
}
