using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;

namespace Lims.Infrastructure.Physical;

/// <summary>Fills a copy of an approved XLSX, then uses a server-configured office converter. No method or cell coordinates are guessed.</summary>
public sealed class PhysicalDocumentRenderer(PhysicalOptions options):IPhysicalDocumentRenderer
{
    public async Task<PhysicalRenderedDocument> RenderAsync(PhysicalTemplate definition,IReadOnlyDictionary<string,string> values,CancellationToken ct)
    {
        var template=definition;
        if(!template.Approved||string.IsNullOrWhiteSpace(options.TemplateRoot))throw new PlanningValidationException("Configure la plantilla oficial del servidor.");
        if(template.PdfFile is null&&(string.IsNullOrWhiteSpace(options.LibreOfficePath)||!File.Exists(options.LibreOfficePath)))throw new PlanningValidationException("Configure el conversor PDF del servidor.");
        var root=Path.GetFullPath(options.TemplateRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        var path=Path.GetFullPath(Path.Combine(root,template.File));
        if(Path.IsPathRooted(template.File)||!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!path.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase))throw new PlanningValidationException("Ruta de plantilla inválida.");
        var original=await File.ReadAllBytesAsync(path,ct).ConfigureAwait(false);
        if(!Convert.ToHexString(SHA256.HashData(original)).Equals(template.Sha256,StringComparison.OrdinalIgnoreCase))throw new PlanningValidationException("La plantilla cambió respecto a la versión del formato.");
        var temporary=Path.Combine(Path.GetTempPath(),"lims-physical-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temporary);
        try
        {
            var xlsx=Path.Combine(temporary,"formato.xlsx");await File.WriteAllBytesAsync(xlsx,original,ct).ConfigureAwait(false);
            using(var zip=ZipFile.Open(xlsx,ZipArchiveMode.Update))
            {
                XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                foreach(var group in template.Cells.GroupBy(p=>p.Value.Split('!')[0],StringComparer.Ordinal))
                {
                    var entry=zip.GetEntry(group.Key)??throw new PlanningValidationException("La hoja configurada no existe en la plantilla.");XDocument xml;
                    using(var stream=entry.Open())xml=XDocument.Load(stream);
                    foreach(var mapping in group)
                    {
                        var parts=mapping.Value.Split('!');if(parts.Length!=2)throw new PlanningValidationException("Correspondencia de celda inválida.");
                        var cell=xml.Descendants(ns+"c").SingleOrDefault(e=>(string?)e.Attribute("r")==parts[1])??throw new PlanningValidationException("La celda configurada no existe en la plantilla.");
                        cell.Elements().Where(e=>e.Name==ns+"f"||e.Name==ns+"v"||e.Name==ns+"is").Remove();cell.SetAttributeValue("t","inlineStr");
                        cell.Add(new XElement(ns+"is",new XElement(ns+"t",values.GetValueOrDefault(mapping.Key)??"")));
                    }
                    entry.Delete();var next=zip.CreateEntry(group.Key);using var output=next.Open();xml.Save(output);
                }
                if(template.PdfFile is not null)PhysicalPdfRenderer.FillDrawing(zip,template,values);
            }
            if(template.PdfFile is not null)
            {
                var filledPdf=await PhysicalPdfRenderer.RenderAsync(root,template,values,ct).ConfigureAwait(false);
                var filledWorkbook=await File.ReadAllBytesAsync(xlsx,ct).ConfigureAwait(false);PhysicalStore.ValidateDocument(filledPdf,filledWorkbook);return new(filledPdf,filledWorkbook);
            }
            var start=new ProcessStartInfo(options.LibreOfficePath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
            foreach(var arg in new[]{"-env:UserInstallation="+new Uri(Path.Combine(temporary,"profile")).AbsoluteUri,"--headless","--convert-to","pdf:calc_pdf_Export","--outdir",temporary,xlsx})start.ArgumentList.Add(arg);
            using var process=Process.Start(start)??throw new InvalidOperationException("No se pudo iniciar el conversor.");
            var stdout=process.StandardOutput.ReadToEndAsync(ct);var stderr=process.StandardError.ReadToEndAsync(ct);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(90));
            try{await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);}catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);if(ct.IsCancellationRequested)throw;throw new TimeoutException("El conversor excedió el tiempo permitido.");}
            await Task.WhenAll(stdout,stderr).ConfigureAwait(false);
            if(process.ExitCode!=0)throw new InvalidOperationException("El conversor PDF devolvió un error.");
            var pdf=await File.ReadAllBytesAsync(Path.Combine(temporary,"formato.pdf"),ct).ConfigureAwait(false);var workbook=await File.ReadAllBytesAsync(xlsx,ct).ConfigureAwait(false);
            PhysicalStore.ValidateDocument(pdf,workbook);return new(pdf,workbook);
        }
        finally{Directory.Delete(temporary,true);}
    }
}
