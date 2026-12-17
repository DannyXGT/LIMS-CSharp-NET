using System.Globalization;
using System.Runtime.InteropServices;
using Lims.Contracts.Physical;
using Lims.Desktop.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Dispatching;
using Windows.Graphics.Printing;
using ZXing.OneD;

namespace Lims.Desktop.Physical;

/// <summary>Page-based transport is isolated from physical identity and the workflow. A roll transport can implement the same interface later.</summary>
public interface IPhysicalPrintTransport
{
    Task PrintAsync(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration);
}
public sealed record PhysicalPrintProgress(string State,string Message,int Count);
public sealed class PhysicalPrintWindow:Window,IPhysicalPrintTransport,IDisposable
{
    public event Action<PhysicalPrintProgress>? ProgressChanged;
    private readonly IReadOnlyList<Guid>? _scope;private readonly bool _automatic;private readonly IPhysicalPrintTransport? _transport;
    private void Report(string state,string message,int count=0){_message.Text=message;ProgressChanged?.Invoke(new(state,message,count));}
    private readonly PlanningApiClient _api;private readonly TextBlock _message=PlanningUi.Text("",12,true);
    private readonly ListView _queue=new(){SelectionMode=ListViewSelectionMode.Extended};private readonly StackPanel _preview=new(){Spacing=20};
    private readonly TextBlock _queueCount=PlanningUi.Text("Cola de impresión",14);
    private readonly TextBlock _previewHeading=PlanningUi.Text("Seleccione las etiquetas de la cola",14);
    private readonly InfoBar _selectionNotice=new(){IsClosable=false,IsOpen=false,Severity=InfoBarSeverity.Warning};
    private bool _updatingQueue;
    private readonly StackPanel _queueEmpty=PlanningUi.Stack(PlanningUi.Text("Sin stickers pendientes",16),PlanningUi.Text("Genere los stickers desde Corte, escaneando la worksheet. Las solicitudes aparecerán aquí.",12,true));
    private readonly Button _previewButton,_selectionButton,_accumulatedButton,_confirmButton,_settingsButton,_refreshButton;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherTimer _printStartup=new(){Interval=TimeSpan.FromSeconds(12)};
    private int _taskState=2;
    private readonly NumberBox _margin=Number("Margen mm",8),_width=Number("Ancho mm",94),_height=Number("Alto mm",32),_gap=Number("Separación mm",3),_columns=Number("Columnas",2),_rows=Number("Filas",7);
    private readonly CheckBox _landscape=new(){Content="Horizontal"},_partial=new(){Content="Permitir hoja parcial en acumulado",IsChecked=true};
    private readonly TextBox _reason=PlanningUi.Field("Motivo de recuperación / reencolado",max:2000);
    private readonly CancellationTokenSource _lifetime=new();private IReadOnlyList<PhysicalPrintRequest> _items=[];private IReadOnlyList<PhysicalPrintRequest> _printing=[];
    private List<Canvas> _pages=[];private PrintManager? _manager;private PrintDocument? _document;private IPrintDocumentSource? _documentSource;private PhysicalPrintLayout _layout=new();private bool _busy;
    private string _claim=Environment.MachineName+"/"+Guid.NewGuid().ToString("N");
    private bool _disposed;
    public PhysicalPrintWindow(PlanningApiClient api,IReadOnlyList<Guid>? runIds=null,bool automatic=false,IPhysicalPrintTransport? transport=null)
    {
        _api=api;_scope=runIds;_automatic=automatic;_transport=transport;Title="LIMS · Impresión de identificaciones físicas";ConsultationVisuals.FitWindow(this,1180,760);
        var root=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(14);root.RowSpacing=10;root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        _dispatcher=root.DispatcherQueue;
        _printStartup.Tick+=async(_,_)=>
        {
            _printStartup.Stop();
            // A late Windows callback must not print a batch whose reservation was released.
            if(!_disposed&&Interlocked.CompareExchange(ref _taskState,2,0)==0)
                await CompletePrint(_printing.ToArray(),PrintTaskCompletion.Failed,"Windows no solicitó el documento de impresión. Se liberó la reserva: cierre y abra esta ventana para reintentar.");
        };
        var settings=PhysicalVisuals.Command("Distribución de hoja",()=>Task.CompletedTask);_settingsButton=settings;var settingsGrid=new Grid{ColumnSpacing=16,RowSpacing=10};settingsGrid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});settingsGrid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});var numbers=new[]{_margin,_width,_height,_gap,_columns,_rows};
        for(var i=0;i<numbers.Length;i++){if(i%2==0)settingsGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});Grid.SetRow(numbers[i],i/2);Grid.SetColumn(numbers[i],i%2);settingsGrid.Children.Add(numbers[i]);}
        var configuration=PlanningUi.Stack(PlanningUi.Text("Papel carta · milímetros",16),settingsGrid,_landscape,_partial,PhysicalVisuals.Command("Imprimir calibración",()=>TryPrint([],true)));configuration.Width=300;settings.Flyout=new Flyout{Content=configuration};
        PlanningUi.Place(root,PhysicalVisuals.Panel(PlanningUi.Split(PhysicalVisuals.Identity("Impresión de stickers",LimsIconKind.Print),settings)),0);
        _previewButton=PhysicalVisuals.Command("Vista previa",Preview,enabledAfter:()=>!_busy&&_items.Count>0);_selectionButton=PhysicalVisuals.Command("Imprimir selección",PrintSelected,true,()=>!_busy&&_queue.SelectedItems.Count>0);_accumulatedButton=PhysicalVisuals.Command("Imprimir acumulado",PrintAccumulated,enabledAfter:()=>!_busy&&_items.Any(p=>p.State is "Queued" or "Failed"));_confirmButton=PhysicalVisuals.Command("Confirmar impresión",Confirm,enabledAfter:CanConfirm);
        _refreshButton=PhysicalVisuals.IconButton(LimsIconKind.Refresh,"Actualizar cola",Load,()=>!_busy);
        var actions=PlanningUi.Row(_refreshButton,_previewButton,_selectionButton,_accumulatedButton,_confirmButton);actions.Spacing=8;PlanningUi.Place(root,actions,1);
        var body=new Grid{ColumnSpacing=12};body.ColumnDefinitions.Add(new(){Width=new(300)});body.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        var queueHost=new Grid();queueHost.Children.Add(_queue);_queueEmpty.HorizontalAlignment=HorizontalAlignment.Center;_queueEmpty.VerticalAlignment=VerticalAlignment.Center;_queueEmpty.MaxWidth=240;foreach(var text in _queueEmpty.Children.OfType<TextBlock>())text.TextAlignment=TextAlignment.Center;queueHost.Children.Add(_queueEmpty);
        var left=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));PlanningUi.Place(left,_queueCount,0);PlanningUi.Place(left,queueHost,1);body.Children.Add(PhysicalVisuals.Panel(left));
        var scroll=new ScrollViewer{Content=_preview,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};var previewHost=PlanningUi.Rows(GridLength.Auto,GridLength.Auto,new(1,GridUnitType.Star));PlanningUi.Place(previewHost,_previewHeading,0);PlanningUi.Place(previewHost,_selectionNotice,1);PlanningUi.Place(previewHost,scroll,2);var previewPanel=PhysicalVisuals.Panel(previewHost);Grid.SetColumn(previewPanel,1);body.Children.Add(previewPanel);PlanningUi.Place(root,body,2);
        _queue.SelectionChanged+=(_,_)=>{if(_updatingQueue||_busy)return;UpdatePrintCommands();if(Selected().Count>0)_ = Preview();else{_preview.Children.Clear();_printing=[];_previewHeading.Text="Seleccione las etiquetas de la cola";}};
        var recovery=PhysicalVisuals.Command("Recuperar solicitudes",()=>Task.CompletedTask);var recoveryPanel=PlanningUi.Stack(_reason,PhysicalVisuals.Command("Reencolar seleccionadas",Requeue));recoveryPanel.Width=330;recovery.Flyout=new Flyout{Content=recoveryPanel};PlanningUi.Place(root,PlanningUi.Split(_message,recovery),3);Content=root;
        _preview.Children.Add(new LimsIcon{Icon=LimsIconKind.Print,Size=40,Foreground=PlanningUi.Brush("LimsAccentBrush"),Margin=new Thickness(0,24,0,0)});_preview.Children.Add(PlanningUi.Text("Vista previa de la hoja",18));var prompt=PlanningUi.Text("Seleccione las identificaciones de la cola para revisar la hoja antes de imprimir. La distribución se ajusta en milímetros, sobre papel carta.",13,true);prompt.TextWrapping=TextWrapping.Wrap;prompt.MaxWidth=380;prompt.HorizontalAlignment=HorizontalAlignment.Left;_preview.Children.Add(prompt);UpdatePrintCommands();
        root.Loaded+=async(_,_)=>
        {
            try
            {
                _document=new PrintDocument();_documentSource=_document.DocumentSource;
                _document.Paginate+=Paginate;_document.GetPreviewPage+=PreviewPage;_document.AddPages+=AddPages;
                var handle=WinRT.Interop.WindowNative.GetWindowHandle(this);_manager=PrintManagerInterop.GetForWindow(handle);_manager.PrintTaskRequested+=Requested;
            }
            catch(Exception error)when(error is COMException or InvalidOperationException){_message.Text="No se pudo preparar la impresión de Windows: "+error.Message;}
            if(_automatic)await StartWorksheetPrint();else await Load();
        };
        Closed+=(_,_)=>Dispose();
    }
    private static NumberBox Number(string label,double value)=>new(){Header=label,Value=value,Minimum=0,Maximum=300,Width=105};
    private PhysicalPrintLayout Layout(){var layout=new PhysicalPrintLayout(_margin.Value,_width.Value,_height.Value,_gap.Value,(int)_columns.Value,(int)_rows.Value,_landscape.IsChecked==true);layout.Validate();return layout;}
    private sealed record PrintQueueItem(PhysicalPrintRequest Request)
    {
        public override string ToString()=>$"{Request.Job} · {Request.Test}\n{Request.Barcode} · {StateLabel(Request.State)} · {Request.CreatedAt.ToOffset(TimeSpan.FromHours(-6)):dd/MM HH:mm}";
    }
    private static string StateLabel(string state)=>state switch{"Queued"=>"Pendiente","Reserved"=>"Reserva pendiente de recuperar","Failed"=>"Disponible para reintentar","Submitted"=>"Enviada · por confirmar",_=>state};
    private List<PhysicalPrintRequest> Selected()=>_queue.SelectedItems.Cast<PrintQueueItem>().Select(item=>item.Request).ToList();
    private async Task Load(){if(_disposed)return;try{await LoadCore();}catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }catch(ObjectDisposedException)when(_disposed){ }}
    private async Task<bool> LoadCore()
    {
        var result=await _api.Physical<IReadOnlyList<PhysicalPrintRequest>>(HttpMethod.Get,"prints"+(_scope is null?"":"?"+string.Join("&",_scope.Select(id=>"runIds="+id))),null,_lifetime.Token);if(!result.IsSuccess){_message.Text=result.Error??"No se pudo consultar la cola.";return false;}
        var selected=Selected().Select(p=>p.Id).ToHashSet();_items=result.Value??[];_updatingQueue=true;
        try{_queue.ItemsSource=_items.Select(p=>new PrintQueueItem(p)).ToArray();foreach(var item in _queue.Items.Cast<PrintQueueItem>().Where(p=>selected.Contains(p.Request.Id)))_queue.SelectedItems.Add(item);}
        finally{_updatingQueue=false;}
        _queueCount.Text=$"Cola de impresión · {_items.Count}";_queueEmpty.Visibility=_items.Count==0?Visibility.Visible:Visibility.Collapsed;_message.Text=_items.Count==0?"No hay solicitudes pendientes de impresión.":$"{_items.Count} solicitudes · La impresión física se confirma después de revisar las hojas.";UpdatePrintCommands();if(!_busy&&Selected().Count>0)await Preview();return true;
    }
    public Task RetryWorksheetAsync()=>_busy||_disposed?Task.CompletedTask:StartWorksheetPrint();
    private async Task StartWorksheetPrint()
    {
        try
        {
            Report("Checking","Verificando las solicitudes de esta worksheet…");
            if(!await LoadCore()){Report("Failed",_message.Text);return;}
            var pending=_items.Where(p=>p.State is "Queued" or "Failed").ToArray();
            if(pending.Length>0){await TryPrint(pending,allowPartial:true);return;}
            if(_items.Any(p=>p.State=="Reserved")){Report("Reserved","Esta worksheet tiene un envío reservado. Revise el intento anterior en Impresión de stickers antes de recuperarlo.");return;}
            if(_items.Any(p=>p.State=="Submitted")){Report("AlreadySubmitted","Sus stickers ya fueron enviados a Windows. No se imprimieron duplicados.",_items.Count(p=>p.State=="Submitted"));return;}
            Report("NoPending","Las identificaciones ya existen y no hay solicitudes pendientes. No se generaron duplicados; use Reimprimir si necesita otra copia.");
        }
        catch(OperationCanceledException)when(_disposed){ }
    }
    private bool CanConfirm()=>!_busy&&Selected() is {Count:>0} selected&&selected.All(p=>p.State=="Submitted");
    private void UpdatePrintCommands()
    {
        var recover=Selected().Any(p=>p.State is "Reserved" or "Submitted");
        _selectionButton.Content=recover?"Recuperar e imprimir":"Imprimir selección";
        _selectionNotice.IsOpen=recover&&!_busy;_selectionNotice.Title="La selección tiene una reserva o un envío anterior";_selectionNotice.Message="Si estas etiquetas no salieron, pulse Recuperar e imprimir. Revisará el motivo antes de iniciar otro envío.";
        _previewButton.IsEnabled=!_busy&&_items.Count>0;_selectionButton.IsEnabled=!_busy&&_queue.SelectedItems.Count>0;_accumulatedButton.IsEnabled=!_busy&&_items.Any(p=>p.State is "Queued" or "Failed");_confirmButton.IsEnabled=CanConfirm();_settingsButton.IsEnabled=_refreshButton.IsEnabled=_queue.IsEnabled=!_busy;
    }
    private Task Preview()
    {try{_layout=Layout();var selected=Selected();_printing=selected.Count>0?selected:_items.Where(p=>p.State is "Queued" or "Failed").ToArray();BuildPages(false);_previewHeading.Text=_printing.Count==1?$"{_printing[0].Job} · {_printing[0].Test}":$"{_printing.Count} etiquetas seleccionadas · {_pages.Count} hojas";_message.Text=$"{_printing.Count} identificaciones · {_pages.Count} hojas · escala 100 %";}catch(ArgumentException ex){_message.Text=ex.Message;}return Task.CompletedTask;}
    private async Task PrintSelected()
    {
        if(_busy||_disposed)return;var selected=Selected();if(selected.Count==0)return;
        if(selected.Any(p=>p.State is "Reserved" or "Submitted"))
        {
            var reason=PlanningUi.Field("Motivo", "Las etiquetas del intento anterior no se imprimieron; recuperación solicitada por el operador.",2000);reason.AcceptsReturn=true;reason.TextWrapping=TextWrapping.Wrap;
            var detail=PlanningUi.Text($"Se recuperarán únicamente las {selected.Count} etiquetas seleccionadas y después se abrirá la impresión. Confirme que no salieron físicamente para evitar duplicados.",13,true);detail.MaxWidth=420;
            var dialog=new ContentDialog{XamlRoot=Content.XamlRoot,Title="Recuperar e imprimir",Content=PlanningUi.Stack(detail,reason),PrimaryButtonText="Recuperar e imprimir",CloseButtonText="Cancelar",DefaultButton=ContentDialogButton.Close};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            if(string.IsNullOrWhiteSpace(reason.Text)){_message.Text="Escriba el motivo de recuperación.";return;}
            var ids=selected.Select(p=>p.Id).ToHashSet();_busy=true;UpdatePrintCommands();
            try
            {
                if(!await Change("Queued",selected,reason.Text)||!await LoadCore())return;
                selected=_items.Where(p=>ids.Contains(p.Id)).ToList();
                if(selected.Count!=ids.Count||selected.Any(p=>p.State is not ("Queued" or "Failed"))){_message.Text="La cola cambió durante la recuperación. Actualice y revise la selección antes de imprimir.";return;}
            }
            finally{_busy=false;if(!_disposed)UpdatePrintCommands();}
        }
        await TryPrint(selected,allowPartial:true);
    }
    private Task PrintAccumulated()=>TryPrint(_items.Where(p=>p.State is "Queued" or "Failed").ToArray());
    private async Task TryPrint(IReadOnlyList<PhysicalPrintRequest> items,bool calibration=false,bool allowPartial=false){try{await SendPrint(items,Layout(),calibration,allowPartial||_partial.IsChecked==true);}catch(ArgumentException ex){_message.Text=ex.Message;}}
    public Task PrintAsync(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration)=>SendPrint(items,layout,calibration,_partial.IsChecked==true);
    private async Task SendPrint(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration,bool allowPartial)
    {
        if(_busy||_disposed)return;var reserved=false;var shown=false;
        try
        {
            layout.Validate();var capacity=layout.Columns*layout.Rows;
            if(!calibration&&items.Any(p=>p.State is not ("Queued" or "Failed"))){_message.Text="La selección contiene solicitudes reservadas o enviadas. Compruebe si se imprimieron y use Recuperar solicitudes con un motivo antes de reencolarlas.";return;}
            _printing=allowPartial||calibration?items.ToArray():items.Take(items.Count/capacity*capacity).ToArray();
            if(!calibration&&_printing.Count==0){_message.Text=$"Hay {items.Count} etiquetas y la hoja completa requiere {capacity}. Active Permitir hoja parcial en Distribución de hoja, o use Imprimir selección.";return;}
            if(_transport is null&&(_documentSource is null||!PrintManager.IsSupported()))throw new InvalidOperationException("Windows no ofrece impresión disponible. Revise el servicio de cola de impresión y las impresoras instaladas.");
            _busy=true;UpdatePrintCommands();_layout=layout;BuildPages(calibration);
            if(!calibration)
            {
                Report("Reserving",$"Reservando {_printing.Count} stickers de esta worksheet…",_printing.Count);
                var claimed=await Change("Reserved",_printing,"Reserva de impresión");if(!claimed){Report("Failed",_message.Text);return;}
                reserved=true;
            }
            Report("Opening",$"Enviando {_printing.Count} stickers · {_pages.Count} hojas. Seleccione la impresora en Windows.",_printing.Count);
            if(_transport is not null){await _transport.PrintAsync(_printing,layout,calibration);shown=true;await CompletePrint(_printing.ToArray(),PrintTaskCompletion.Submitted);return;}
            Volatile.Write(ref _taskState,0);
            Activate();
            shown=await PrintManagerInterop.ShowPrintUIForWindowAsync(WinRT.Interop.WindowNative.GetWindowHandle(this));
            if(shown&&_busy)_printStartup.Start();
            if(!shown){if(reserved)await Change("Failed",_printing,"Windows no abrió el diálogo de impresión");await Load();Report("Failed","Windows no abrió el diálogo. Las solicitudes siguen disponibles para reintentar.");}
        }
        catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or COMException)
        {if(reserved)await Change("Failed",_printing,"Fallo al abrir impresión de Windows: "+ex.Message);await Load();Report("Failed","No se pudo imprimir: "+ex.Message);}
        finally{if(!shown){Interlocked.Exchange(ref _taskState,2);_busy=false;}if(!_disposed)UpdatePrintCommands();}
    }
    private async Task<bool> Change(string state,IReadOnlyList<PhysicalPrintRequest> items,string reason)
    {var response=await _api.Physical<bool>(HttpMethod.Post,"prints",new PhysicalPrintAction(Guid.NewGuid(),state,items.Select(p=>p.Id).ToArray(),_claim,reason),_lifetime.Token);if(!response.IsSuccess||!response.Value)_message.Text=response.Error??"No se pudo registrar la impresión.";return response.IsSuccess&&response.Value;}
    private async Task Confirm(){var selected=Selected();if(selected.Count==0)return;if(selected.Any(p=>p.State!="Submitted")){_message.Text="Seleccione únicamente solicitudes enviadas que haya comprobado físicamente.";return;}if(await PlanningUi.Confirm(Content.XamlRoot,"Confirmar impresión física","¿Comprobó que estas identificaciones se imprimieron correctamente?")){await Change("Confirmed",selected,"Confirmación física del operador");await Load();}}
    private async Task Requeue(){if(_busy)return;var selected=Selected();if(selected.Count==0){_message.Text="Seleccione las solicitudes que desea recuperar.";return;}if(string.IsNullOrWhiteSpace(_reason.Text)){_message.Text="Escriba el motivo de recuperación. No se modificó ninguna solicitud.";return;}if(await PlanningUi.Confirm(Content.XamlRoot,"Revisar y reencolar","Compruebe primero que las identificaciones no se imprimieron. El motivo quedará en el historial.")){if(await Change("Queued",selected,_reason.Text))await Load();}}
    private void Requested(PrintManager sender,PrintTaskRequestedEventArgs args)
    {
        if(Interlocked.CompareExchange(ref _taskState,1,0)!=0)return;
        var source=_documentSource!;
        var task=args.Request.CreatePrintTask("LIMS · Identificaciones físicas",requested=>requested.SetSource(source));
        task.Options.MediaSize=PrintMediaSize.NorthAmericaLetter;task.Options.Orientation=_layout.Landscape?PrintOrientation.Landscape:PrintOrientation.Portrait;
        var submitted=_printing.ToArray();
        task.Completed+=(_,result)=>_dispatcher.TryEnqueue(async()=>await CompletePrint(submitted,result.Completion));
    }
    private async Task CompletePrint(PhysicalPrintRequest[] submitted,PrintTaskCompletion completion,string? failure=null)
    {
        _printStartup.Stop();Interlocked.Exchange(ref _taskState,2);
        if(_disposed)return;
        try
        {
            var registered=submitted.Length==0||await Change(completion==PrintTaskCompletion.Submitted?"Submitted":"Failed",submitted,failure??completion.ToString());
            var error=_message.Text;await Load();
            if(!registered)Report("Unverified",error+" El envío no quedó confirmado en el servidor. Actualice la cola antes de reintentar para evitar duplicados.");
            else if(completion==PrintTaskCompletion.Submitted){foreach(var item in _queue.Items.Cast<PrintQueueItem>().Where(item=>submitted.Any(p=>p.Id==item.Request.Id)).ToArray())if(!_queue.SelectedItems.Contains(item))_queue.SelectedItems.Add(item);if(submitted.All(p=>_items.Any(current=>current.Id==p.Id&&current.State=="Submitted")))Report("Submitted",$"{submitted.Length} stickers enviados a Windows y registrados en el servidor. Corte sigue pendiente.",submitted.Length);else Report("Unverified","Windows recibió el envío, pero no se pudo verificar su estado en el servidor. Revise la cola antes de reintentar.");}
            else Report("Failed",failure??(completion==PrintTaskCompletion.Canceled?"Impresión cancelada. Corte sigue pendiente. Las etiquetas pueden volver a imprimirse.":"Windows no completó la impresión. Las etiquetas pueden volver a imprimirse."));
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){ }
        finally{_busy=false;if(!_disposed)UpdatePrintCommands();}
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
    public void Dispose(){if(_disposed)return;_disposed=true;_printStartup.Stop();Interlocked.Exchange(ref _taskState,2);if(_manager is not null)_manager.PrintTaskRequested-=Requested;if(_document is not null){_document.Paginate-=Paginate;_document.GetPreviewPage-=PreviewPage;_document.AddPages-=AddPages;}_lifetime.Cancel();_lifetime.Dispose();GC.SuppressFinalize(this);}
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
