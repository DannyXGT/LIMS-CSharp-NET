using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.IO;

namespace Lims.Infrastructure.Physical;

/// <summary>Append values to a hash-verified original PDF. No Office process or redrawn official form.</summary>
internal static class PhysicalPdfRenderer
{
    static PhysicalPdfRenderer()
    {
        // The existing API is hosted on Windows/IIS. Embed the resolved Arial font in each output.
        if(OperatingSystem.IsWindows())GlobalFontSettings.UseWindowsFontsUnderWindows=true;
    }
    internal static string Value(PhysicalPdfPlacement field,IReadOnlyDictionary<string,string> values)
    {
        var value=values.GetValueOrDefault(field.Key)??"";
        if(field.Match is not null)return string.Equals(value,field.Match,StringComparison.Ordinal)?"X":"";
        if(value.Length>0&&field.Key=="component")return "Componente: "+value;
        if(value.Length>0&&field.Key=="formId")return "Formato LIMS: "+value;
        if(value.Length>0&&field.Key=="equipment")return "Equipos usados: "+value;
        if(value.Length>0&&field.Key=="referenceMaterial")return "Material usado: "+value;
        return value;
    }
    internal static void FillDrawing(ZipArchive zip,PhysicalTemplate template,IReadOnlyDictionary<string,string> values)
    {
        using var measure=XGraphics.CreateMeasureContext(new XSize(612,792),XGraphicsUnit.Point,XPageDirection.Downwards);
        var entry=zip.GetEntry("xl/drawings/drawing1.xml")??throw new PlanningValidationException("La plantilla derivada no tiene el diseño original.");
        XDocument xml;using(var input=entry.Open())xml=XDocument.Load(input);
        XNamespace x="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing",a="http://schemas.openxmlformats.org/drawingml/2006/main";
        var placements=template.PdfPlacements??throw new PlanningValidationException("Falta el mapa del PDF original.");
        for(var i=0;i<placements.Count;i++)
        {
            var shape=xml.Descendants(x+"sp").SingleOrDefault(s=>(string?)s.Descendants(x+"cNvPr").SingleOrDefault()?.Attribute("name")=="field:"+i.ToString(CultureInfo.InvariantCulture))??throw new PlanningValidationException("El mapa no corresponde al diseño XLSX.");
            var text=Value(placements[i],values);shape.Descendants(a+"t").Single().Value=text;
            if(text.Length>0)shape.Descendants(a+"rPr").Single().SetAttributeValue("sz",Math.Round(Fit(measure,text,placements[i]).Size*100).ToString(CultureInfo.InvariantCulture));
        }
        entry.Delete();var next=zip.CreateEntry("xl/drawings/drawing1.xml");using var output=next.Open();xml.Save(output);
    }
    private static XFont Fit(XGraphics graphics,string text,PhysicalPdfPlacement field)
    {
        var size=field.FontSize;var font=new XFont("Arial",size,XFontStyleEx.Regular,new XPdfFontOptions(PdfSharp.Pdf.PdfFontEncoding.Unicode));
        while(graphics.MeasureString(text,font).Width>field.Width&&size>5){size=Math.Max(5,size-.25);font=new XFont("Arial",size,XFontStyleEx.Regular,new XPdfFontOptions(PdfSharp.Pdf.PdfFontEncoding.Unicode));}
        if(graphics.MeasureString(text,font).Width>field.Width||text.Contains('\n')||text.Contains('\r'))throw new PlanningValidationException($"El campo {field.Key} no cabe en su espacio del formato; reduzca el texto. Los resultados siguen guardados.");
        return font;
    }
    internal static async Task<byte[]> RenderAsync(string root,PhysicalTemplate template,IReadOnlyDictionary<string,string> values,CancellationToken ct)
    {
        var source=template.PdfFile??throw new PlanningValidationException("Falta el PDF original.");
        var path=Path.GetFullPath(Path.Combine(root,source));
        if(Path.IsPathRooted(source)||!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))throw new PlanningValidationException("Ruta del PDF original inválida.");
        var bytes=await File.ReadAllBytesAsync(path,ct).ConfigureAwait(false);
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(template.PdfSha256,StringComparison.OrdinalIgnoreCase))throw new PlanningValidationException("El PDF original cambió respecto a la revisión del formato.");
        using var stream=new MemoryStream(bytes,false);using var document=PdfReader.Open(stream,PdfDocumentOpenMode.Modify);
        if(document.PageCount!=1)throw new PlanningValidationException("Este mapa requiere un formato de una página.");
        var page=document.Pages[0];using(var graphics=XGraphics.FromPdfPage(page,XGraphicsPdfPageOptions.Append))
        {
            foreach(var field in template.PdfPlacements??[])
            {
                ct.ThrowIfCancellationRequested();var text=Value(field,values);if(text.Length==0)continue;
                if(!double.IsFinite(field.X)||!double.IsFinite(field.Y)||!double.IsFinite(field.Width)||!double.IsFinite(field.Height)||field.X<0||field.Y<0||field.Width<=0||field.Height<=0||field.X+field.Width>page.Width.Point||field.Y+field.Height>page.Height.Point||field.FontSize is <5 or >20)throw new PlanningValidationException("Una posición del mapa queda fuera del formato original.");
                var font=Fit(graphics,text,field);
                graphics.DrawString(text,font,XBrushes.Black,new XRect(field.X,field.Y,field.Width,field.Height),XStringFormats.TopLeft);
            }
        }
        using var output=new MemoryStream();document.Save(output,false);return output.ToArray();
    }
}
