using Lims.Contracts.Physical;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ZXing.OneD;

namespace Lims.Infrastructure.Physical;

internal static class PhysicalPaperDocument
{
    static PhysicalPaperDocument(){if(OperatingSystem.IsWindows())PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows=true;}
    // Keep the entire approved original visible on one Letter page, with a separate traceability strip.
    internal static byte[] Identify(byte[] original,PhysicalForm form,PhysicalRow row)
    {
        using var input=new MemoryStream(original,false);
        using var source=XPdfForm.FromStream(input);
        using var document=new PdfDocument();var page=document.AddPage();page.Width=XUnit.FromPoint(612);page.Height=XUnit.FromPoint(792);
        using(var graphics=XGraphics.FromPdfPage(page))
        {
            const double height=730;
            var scale=Math.Min(576/source.PointWidth,height/source.PointHeight);
            var width=source.PointWidth*scale;
            graphics.DrawImage(source,(612-width)/2,0,width,source.PointHeight*scale);
            var font=new XFont("Arial",8,XFontStyleEx.Regular);
            graphics.DrawString(row.DisplayJob+" · "+row.Test,font,XBrushes.Black,new XRect(24,735,564,12),XStringFormats.TopCenter);
            var code=PhysicalBarcode.Form(form.Id);var bars=new Code128Writer().encode(code);const double module=.8;
            var left=(612-(bars.Length+20)*module)/2+10*module;
            for(var i=0;i<bars.Length;i++)if(bars[i])graphics.DrawRectangle(XBrushes.Black,left+i*module,750,module,25);
            graphics.DrawString(code,new XFont("Arial",6,XFontStyleEx.Regular),XBrushes.Black,new XRect(24,778,564,8),XStringFormats.TopCenter);
        }
        using var output=new MemoryStream();document.Save(output,false);return output.ToArray();
    }
}
