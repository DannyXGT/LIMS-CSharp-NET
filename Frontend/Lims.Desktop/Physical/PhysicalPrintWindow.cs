using System.Globalization;
using System.Runtime.InteropServices;
using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Printing;
using ZXing.OneD;

namespace Lims.Desktop.Physical;

/// <summary>Page-based transport is isolated from physical identity and the workflow. A roll transport can implement the same interface later.</summary>
public interface IPhysicalPrintTransport
{
    Task PrintAsync(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration);
}
public sealed class PhysicalPrintWindow:Window,IPhysicalPrintTransport,IDisposable
{
    private readonly PlanningApiClient _api;private readonly TextBlock _message=PlanningUi.Text("",12,true);
    private readonly ListView _queue=new(){SelectionMode=ListViewSelectionMode.Extended};private readonly StackPanel _preview=new(){Spacing=20};
    private readonly NumberBox _margin=Number("Margen mm",8),_width=Number("Ancho mm",94),_height=Number("Alto mm",32),_gap=Number("Separación mm",3),_columns=Number("Columnas",2),_rows=Number("Filas",7);
    private readonly CheckBox _landscape=new(){Content="Horizontal"},_partial=new(){Content="Permitir hoja parcial"};
    private readonly TextBox _reason=PlanningUi.Field("Motivo de recuperación / reencolado",max:2000);
    private readonly CancellationTokenSource _lifetime=new();private IReadOnlyList<PhysicalPrintRequest> _items=[];private IReadOnlyList<PhysicalPrintRequest> _printing=[];
    private List<Canvas> _pages=[];private PrintManager? _manager;private PrintDocument? _document;private PhysicalPrintLayout _layout=new();private bool _busy;
    private string _claim=Environment.MachineName+"/"+Guid.NewGuid().ToString("N");
    private bool _disposed;
    public PhysicalPrintWindow(PlanningApiClient api)
    {
        _api=api;Title="LIMS · Impresión de identificaciones físicas";ConsultationVisuals.FitWindow(this,1180,760);
        var root=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(16);root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(root,PlanningUi.Row(_margin,_width,_height,_gap,_columns,_rows,_landscape,_partial),0);
        var actions=PlanningUi.Row(PlanningUi.Button("Actualizar cola",Load),PlanningUi.Button("Vista previa",Preview),PlanningUi.Button("Imprimir seleccionados",PrintSelected,true),PlanningUi.Button("Acumulado · hojas completas",PrintAccumulated),PlanningUi.Button("Calibración",()=>PrintAsync([],Layout(),true)),PlanningUi.Button("Confirmar impresión física",Confirm));
        PlanningUi.Place(root,new ScrollViewer{Content=actions,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled},1);
        var body=new Grid{ColumnSpacing=16};body.ColumnDefinitions.Add(new(){Width=new(330)});body.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});body.Children.Add(_queue);
        var scroll=new ScrollViewer{Content=_preview,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetColumn(scroll,1);body.Children.Add(scroll);PlanningUi.Place(root,body,2);PlanningUi.Place(root,PlanningUi.Stack(PlanningUi.Row(_reason,PlanningUi.Button("Reencolar seleccionadas",Requeue)),_message),3);Content=root;
        root.Loaded+=async(_,_)=>
        {
            var handle=WinRT.Interop.WindowNative.GetWindowHandle(this);_manager=PrintManagerInterop.GetForWindow(handle);_manager.PrintTaskRequested+=Requested;
            _document=new PrintDocument();_document.Paginate+=Paginate;_document.GetPreviewPage+=PreviewPage;_document.AddPages+=AddPages;await Load();
        };
        Closed+=(_,_)=>Dispose();
    }
    private static NumberBox Number(string label,double value)=>new(){Header=label,Value=value,Minimum=0,Maximum=300,Width=105};
    private PhysicalPrintLayout Layout(){var layout=new PhysicalPrintLayout(_margin.Value,_width.Value,_height.Value,_gap.Value,(int)_columns.Value,(int)_rows.Value,_landscape.IsChecked==true);layout.Validate();return layout;}
    private List<PhysicalPrintRequest> Selected()=>_queue.SelectedItems.Cast<string>().Select(s=>_items[_queue.Items.IndexOf(s)]).ToList();
    private async Task Load(){if(_disposed)return;try{await LoadCore();}catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }catch(ObjectDisposedException)when(_disposed){ }}
    private async Task LoadCore()
    {var result=await _api.Physical<IReadOnlyList<PhysicalPrintRequest>>(HttpMethod.Get,"prints",null,_lifetime.Token);if(!result.IsSuccess){_message.Text=result.Error??"No se pudo consultar la cola.";return;}_items=result.Value??[];_queue.ItemsSource=_items.Select(p=>$"{p.Job} · {p.Test}\n{p.Barcode} · {p.State} · {p.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):MM-dd HH:mm}").ToArray();_message.Text=$"{_items.Count} solicitudes · Enviado a Windows requiere confirmación física separada.";}
    private Task Preview()
    {try{_layout=Layout();var selected=Selected();_printing=selected.Count>0?selected:_items.Where(p=>p.State is "Queued" or "Failed").ToArray();BuildPages(false);_message.Text=$"{_printing.Count} identificaciones · {_pages.Count} hojas · escala 100 %";}catch(ArgumentException ex){_message.Text=ex.Message;}return Task.CompletedTask;}
    private Task PrintSelected()=>PrintAsync(Selected(),Layout(),false);
    private Task PrintAccumulated()=>PrintAsync(_items.Where(p=>p.State is "Queued" or "Failed").ToArray(),Layout(),false);
    public async Task PrintAsync(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration)
    {
        if(_busy)return;
        try
        {
            layout.Validate();var capacity=layout.Columns*layout.Rows;
            _printing=_partial.IsChecked==true||calibration?items:items.Take(items.Count/capacity*capacity).ToArray();
            if(!calibration&&_printing.Count==0){_message.Text="Seleccione identificaciones o permita imprimir una hoja parcial.";return;}
            if(_printing.Any(p=>p.State is not ("Queued" or "Failed"))){_message.Text="Las solicitudes enviadas o reservadas requieren revisión explícita antes de reimprimir.";return;}
            _busy=true;_layout=layout;BuildPages(calibration);
            if(!calibration)
            {
                var claimed=await Change("Reserved",_printing,"Reserva de impresión");if(!claimed)return;
            }
            if(!PrintManager.IsSupported())throw new InvalidOperationException("Windows no ofrece impresión en este equipo.");
            var shown=await PrintManagerInterop.ShowPrintUIForWindowAsync(WinRT.Interop.WindowNative.GetWindowHandle(this));
            if(!shown&&!calibration)await Change("Failed",_printing,"Windows no abrió el diálogo de impresión");
        }
        catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or COMException)
        {_message.Text=ex.Message;if(_printing.Count>0)await Change("Failed",_printing,"Fallo al abrir impresión de Windows");}
        finally{_busy=false;}
    }
    private async Task<bool> Change(string state,IReadOnlyList<PhysicalPrintRequest> items,string reason)
    {var response=await _api.Physical<bool>(HttpMethod.Post,"prints",new PhysicalPrintAction(Guid.NewGuid(),state,items.Select(p=>p.Id).ToArray(),_claim,reason),_lifetime.Token);if(!response.IsSuccess)_message.Text=response.Error??"No se pudo registrar la impresión.";return response.IsSuccess;}
    private async Task Confirm(){var selected=Selected();if(selected.Count==0)return;if(selected.Any(p=>p.State!="Submitted")){_message.Text="Seleccione únicamente solicitudes enviadas que haya comprobado físicamente.";return;}if(await PlanningUi.Confirm(Content.XamlRoot,"Confirmar impresión física","¿Comprobó que estas identificaciones se imprimieron correctamente?")){await Change("Confirmed",selected,"Confirmación física del operador");await Load();}}
    private async Task Requeue(){var selected=Selected();if(selected.Count==0)return;if(await PlanningUi.Confirm(Content.XamlRoot,"Revisar y reencolar","Compruebe primero que las identificaciones no se imprimieron. El motivo quedará en el historial.")){if(await Change("Queued",selected,_reason.Text))await Load();}}
    private void Requested(PrintManager sender,PrintTaskRequestedEventArgs args)
    {
        var task=args.Request.CreatePrintTask("LIMS · Identificaciones físicas",source=>source.SetSource(_document!.DocumentSource));
        task.Options.MediaSize=PrintMediaSize.NorthAmericaLetter;task.Options.Orientation=_layout.Landscape?PrintOrientation.Landscape:PrintOrientation.Portrait;
        var submitted=_printing.ToArray();
        task.Completed+=(_,result)=>((FrameworkElement)Content).DispatcherQueue.TryEnqueue(async()=>
        {if(_disposed)return;if(submitted.Length>0)await Change(result.Completion==PrintTaskCompletion.Submitted?"Submitted":"Failed",submitted,result.Completion.ToString());await Load();});
    }
    private void Paginate(object sender,PaginateEventArgs args)
    {
        var description=args.PrintTaskOptions.GetPageDescription(0);var expectedWidth=Mm(_layout.Landscape?279.4:215.9);var expectedHeight=Mm(_layout.Landscape?215.9:279.4);
        if(Math.Abs(description.PageSize.Width-expectedWidth)>2||Math.Abs(description.PageSize.Height-expectedHeight)>2||description.ImageableRect.X>Mm(_layout.MarginMm)||description.ImageableRect.Y>Mm(_layout.MarginMm))
        {_message.Text="Seleccione papel carta, orientación configurada y márgenes compatibles; no se escalarán los códigos.";_document!.SetPreviewPageCount(0,PreviewPageCountType.Final);return;}
        _document!.SetPreviewPageCount(_pages.Count,PreviewPageCountType.Final);
    }
    private void PreviewPage(object sender,GetPreviewPageEventArgs args)=>_document!.SetPreviewPage(args.PageNumber,_pages[args.PageNumber-1]);
    private void AddPages(object sender,AddPagesEventArgs args){foreach(var page in _pages)_document!.AddPage(page);_document!.AddPagesComplete();}
    private void BuildPages(bool calibration)
    {
        _preview.Children.Clear();_pages=[];var capacity=_layout.Columns*_layout.Rows;var count=calibration?capacity:_printing.Count;
        for(var offset=0;offset<count;offset+=capacity)
        {
            var page=new Canvas{Width=Mm(_layout.Landscape?279.4:215.9),Height=Mm(_layout.Landscape?215.9:279.4),Background=new SolidColorBrush(Microsoft.UI.Colors.White)};
            for(var index=0;index<capacity&&offset+index<count;index++)
            {
                var item=calibration?new PhysicalPrintRequest(Guid.Empty,1,"CALIBRACIÓN","100 % · medir ancho y alto",PhysicalBarcode.Sticker(1),DateTimeOffset.UtcNow,"",null,null):_printing[offset+index];
                var label=Label(item,_layout,calibration);Canvas.SetLeft(label,Mm(_layout.MarginMm+(index%_layout.Columns)*(_layout.WidthMm+_layout.GapMm)));Canvas.SetTop(label,Mm(_layout.MarginMm+(index/_layout.Columns)*(_layout.HeightMm+_layout.GapMm)));page.Children.Add(label);
            }
            _pages.Add(page);_preview.Children.Add(page);
        }
    }
    private static double Mm(double value)=>value*96/25.4;
    public void Dispose(){if(_disposed)return;_disposed=true;if(_manager is not null)_manager.PrintTaskRequested-=Requested;if(_document is not null){_document.Paginate-=Paginate;_document.GetPreviewPage-=PreviewPage;_document.AddPages-=AddPages;}_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
    public static bool[] BarcodeModules(string value)=>new Code128Writer().encode(value);
    private static Border Label(PhysicalPrintRequest item,PhysicalPrintLayout layout,bool calibration)
    {
        var width=Mm(layout.WidthMm);var height=Mm(layout.HeightMm);var data=BarcodeModules(item.Barcode);const int quiet=10;
        var module=Mm(0.254);if((data.Length+quiet*2)*module>width-Mm(4))throw new ArgumentException("El código no cabe conservando zonas de silencio y módulo mínimo de 0.254 mm.");
        var canvas=new Canvas{Width=width-Mm(4),Height=Mm(10),Background=new SolidColorBrush(Microsoft.UI.Colors.White)};var left=(canvas.Width-(data.Length+quiet*2)*module)/2+quiet*module;
        for(var i=0;i<data.Length;i++)if(data[i]){var bar=new Rectangle{Width=module,Height=canvas.Height,Fill=new SolidColorBrush(Microsoft.UI.Colors.Black)};Canvas.SetLeft(bar,left+i*module);canvas.Children.Add(bar);}
        static TextBlock Line(string text,double size)=>new(){Text=text,FontSize=size,Foreground=new SolidColorBrush(Microsoft.UI.Colors.Black),TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        var content=new StackPanel{Spacing=2};content.Children.Add(Line(item.Job,13));content.Children.Add(Line(item.Test,11));content.Children.Add(canvas);content.Children.Add(Line(item.CreatedAt.ToOffset(TimeSpan.FromHours(-6)).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),10));
        return new Border{Width=width,Height=height,Padding=new Thickness(Mm(2)),Child=content,BorderBrush=new SolidColorBrush(Microsoft.UI.Colors.Black),BorderThickness=new Thickness(calibration?1:0)};
    }
}
