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
    private readonly IReadOnlyList<byte[]> _pdfs;private readonly bool _openPrintDialog;private readonly TextBlock _message=PlanningUi.Text("Preparando hojas…",13,true);
    private readonly StackPanel _preview=new(){Spacing=16};private readonly List<(Canvas Page,Image Image)> _pages=[];
    private PrintDocument? _document;private IPrintDocumentSource? _source;private PrintManager? _manager;private bool _disposed,_busy;
    public event Action? Submitted;
    public PhysicalFormPrintWindow(byte[] pdf,string title):this(new[]{pdf},title){ }
    public PhysicalFormPrintWindow(IReadOnlyList<byte[]> pdfs,string title):this(pdfs,title,true){ }
    internal PhysicalFormPrintWindow(IReadOnlyList<byte[]> pdfs,string title,bool openPrintDialog)
    {
        _pdfs=pdfs;_openPrintDialog=openPrintDialog;Title="Imprimir hojas · "+title;ConsultationVisuals.FitWindow(this,920,760);
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star),GridLength.Auto);root.Padding=new Thickness(16);root.RowSpacing=10;root.Background=PlanningUi.Brush("LimsBackgroundBrush");
        PlanningUi.Place(root,PhysicalVisuals.Identity(title+" · "+pdfs.Count+" hojas"),0);
        PlanningUi.Place(root,new ScrollViewer{Content=_preview,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto},1);
        PlanningUi.Place(root,PlanningUi.Stack(_message,PhysicalVisuals.Command("Imprimir / reintentar",Print,true,()=>!_busy)),2);Content=root;
        root.Loaded+=async(_,_)=>await Load();Closed+=(_,_)=>Dispose();
    }
    private async Task Load()
    {
        try
        {
            foreach(var bytes in _pdfs)
            {
            using var input=new InMemoryRandomAccessStream();using(var writer=new DataWriter(input.GetOutputStreamAt(0))){writer.WriteBytes(bytes);await writer.StoreAsync();}
            var pdf=await PdfDocument.LoadFromStreamAsync(input);if(pdf.PageCount!=1)throw new InvalidOperationException("El formato debe contener una página.");
            using var page=pdf.GetPage(0);using var output=new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output,new PdfPageRenderOptions{DestinationWidth=1275,DestinationHeight=1650});
            var bitmap=new BitmapImage();await bitmap.SetSourceAsync(output);if(_disposed)return;
            var image=new Image{Source=bitmap,Width=816,Height=1056,Stretch=Stretch.Uniform};
            var canvas=new Canvas{Width=816,Height=1056,Background=new SolidColorBrush(Microsoft.UI.Colors.White)};canvas.Children.Add(image);_pages.Add((canvas,image));_preview.Children.Add(canvas);
            }
            _document=new PrintDocument();_source=_document.DocumentSource;_document.Paginate+=Paginate;_document.GetPreviewPage+=Preview;_document.AddPages+=Add;
            _manager=PrintManagerInterop.GetForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));_manager.PrintTaskRequested+=Requested;
            if(_openPrintDialog)await Print();else _message.Text=$"{_pages.Count} hojas listas en la vista previa.";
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
        foreach(var (page,image) in _pages)
        {
        var description=args.PrintTaskOptions.GetPageDescription((uint)_pages.FindIndex(p=>p.Page==page));var area=description.ImageableRect;
        page.Width=description.PageSize.Width;page.Height=description.PageSize.Height;
        var scale=Math.Min(area.Width/816,area.Height/1056);
        if(scale<.9){_message.Text="Seleccione papel Carta y márgenes normales para conservar el tamaño legible del código de barras.";_document!.SetPreviewPageCount(0,PreviewPageCountType.Final);return;}
        image.Width=816*scale;image.Height=1056*scale;
        Canvas.SetLeft(image,area.X+(area.Width-image.Width)/2);Canvas.SetTop(image,area.Y+(area.Height-image.Height)/2);
        }
        _document!.SetPreviewPageCount(_pages.Count,PreviewPageCountType.Final);
    }
    private void Preview(object sender,GetPreviewPageEventArgs args)=>_document!.SetPreviewPage(args.PageNumber,_pages[args.PageNumber-1].Page);
    private void Add(object sender,AddPagesEventArgs args){foreach(var (page,_) in _pages)_document!.AddPage(page);_document!.AddPagesComplete();}
    public void Dispose(){if(_disposed)return;_disposed=true;if(_manager is not null)_manager.PrintTaskRequested-=Requested;if(_document is not null){_document.Paginate-=Paginate;_document.GetPreviewPage-=Preview;_document.AddPages-=Add;}GC.SuppressFinalize(this);}
}
