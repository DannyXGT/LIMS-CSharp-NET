using System.Runtime.InteropServices;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Printing;
using Windows.Data.Pdf;
using Windows.Graphics.Printing;
using Windows.Storage.Streams;

namespace Lims.Desktop.Physical;

/// <summary>Print the identified PDF through Windows, without treating submission as physical completion.</summary>
public sealed class PhysicalFormPrintWindow:Window,IDisposable
{
    private readonly byte[] _pdf;private readonly TextBlock _message=PlanningUi.Text("Preparando hoja…",13,true);
    private readonly Canvas _page=new();private readonly Image _image=new(){Stretch=Stretch.Uniform};
    private PrintDocument? _document;private IPrintDocumentSource? _source;private PrintManager? _manager;private bool _disposed,_busy;
    public event Action? Submitted;
    public PhysicalFormPrintWindow(byte[] pdf,string title)
    {
        _pdf=pdf;Title="Imprimir formato · "+title;ConsultationVisuals.FitWindow(this,920,760);
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(16);root.RowSpacing=10;root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(root,PhysicalVisuals.Identity(title),0);_page.Width=816;_page.Height=1056;_page.Background=new SolidColorBrush(Microsoft.UI.Colors.White);_page.Children.Add(_image);
        PlanningUi.Place(root,new ScrollViewer{Content=_page,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto},1);
        PlanningUi.Place(root,PlanningUi.Stack(_message,PhysicalVisuals.Command("Imprimir / reintentar",Print,true,()=>!_busy)),2);Content=root;
        root.Loaded+=async(_,_)=>await Load();Closed+=(_,_)=>Dispose();
    }
    private async Task Load()
    {
        try
        {
            using var input=new InMemoryRandomAccessStream();using(var writer=new DataWriter(input.GetOutputStreamAt(0))){writer.WriteBytes(_pdf);await writer.StoreAsync();}
            var pdf=await PdfDocument.LoadFromStreamAsync(input);if(pdf.PageCount!=1)throw new InvalidOperationException("El formato debe contener una página.");
            using var page=pdf.GetPage(0);using var output=new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output,new PdfPageRenderOptions{DestinationWidth=2550,DestinationHeight=3300});
            var bitmap=new BitmapImage();await bitmap.SetSourceAsync(output);if(_disposed)return;_image.Source=bitmap;_image.Width=816;_image.Height=1056;
            _document=new PrintDocument();_source=_document.DocumentSource;_document.Paginate+=Paginate;_document.GetPreviewPage+=Preview;_document.AddPages+=Add;
            _manager=PrintManagerInterop.GetForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));_manager.PrintTaskRequested+=Requested;
            await Print();
        }
        catch(Exception error)when(error is COMException or InvalidOperationException or ArgumentException){if(!_disposed)_message.Text="No se pudo abrir la impresión: "+error.Message;}
    }
    private async Task Print()
    {
        if(_disposed||_busy||_source is null)return;_busy=true;
        try{Activate();var shown=await PrintManagerInterop.ShowPrintUIForWindowAsync(WinRT.Interop.WindowNative.GetWindowHandle(this));if(!shown)_message.Text="Windows no abrió la impresión. Puede reintentar con esta misma hoja.";}
        catch(Exception error)when(error is COMException or InvalidOperationException){_message.Text="No se pudo imprimir: "+error.Message;}
        finally{_busy=false;}
    }
    private void Requested(PrintManager sender,PrintTaskRequestedEventArgs args)
    {
        var source=_source;if(source is null)return;var task=args.Request.CreatePrintTask("LIMS · Formato de ensayo",request=>request.SetSource(source));
        task.Options.MediaSize=PrintMediaSize.NorthAmericaLetter;task.Options.Orientation=PrintOrientation.Portrait;
        task.Completed+=(_,result)=>DispatcherQueue.TryEnqueue(()=>
        {
            if(_disposed)return;
            _message.Text=result.Completion==PrintTaskCompletion.Submitted?"Hoja enviada a Windows. Al terminar el ensayo, escanee el código de esta hoja en Preparación.":"Impresión cancelada o fallida. Reintente con esta misma hoja; no genere otra.";
            if(result.Completion==PrintTaskCompletion.Submitted)Submitted?.Invoke();
        });
    }
    private void Paginate(object sender,PaginateEventArgs args)
    {
        var description=args.PrintTaskOptions.GetPageDescription(0);var area=description.ImageableRect;
        _page.Width=description.PageSize.Width;_page.Height=description.PageSize.Height;
        var scale=Math.Min(area.Width/816,area.Height/1056);
        if(scale<.9){_message.Text="Seleccione papel Carta y márgenes normales para conservar el tamaño legible del código de barras.";_document!.SetPreviewPageCount(0,PreviewPageCountType.Final);return;}
        _image.Width=816*scale;_image.Height=1056*scale;
        Canvas.SetLeft(_image,area.X+(area.Width-_image.Width)/2);Canvas.SetTop(_image,area.Y+(area.Height-_image.Height)/2);
        _document!.SetPreviewPageCount(1,PreviewPageCountType.Final);
    }
    private void Preview(object sender,GetPreviewPageEventArgs args)=>_document!.SetPreviewPage(args.PageNumber,_page);
    private void Add(object sender,AddPagesEventArgs args){_document!.AddPage(_page);_document.AddPagesComplete();}
    public void Dispose(){if(_disposed)return;_disposed=true;if(_manager is not null)_manager.PrintTaskRequested-=Requested;if(_document is not null){_document.Paginate-=Paginate;_document.GetPreviewPage-=Preview;_document.AddPages-=Add;}GC.SuppressFinalize(this);}
}
