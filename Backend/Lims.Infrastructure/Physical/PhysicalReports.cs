using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    private const string ReportColumns="r.id,r.form_id,r.revision,r.result_version,r.state,r.pdf_sha256,r.xlsx_sha256,r.created_at,r.error,f.method,f.template_id,f.template_revision,f.template_sha256";
    private static PhysicalReport ReadReport(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetGuid(1),r.GetInt32(2),r.GetInt64(3),r.GetString(4),Text(r,5),Text(r,6),r.GetFieldValue<DateTimeOffset>(7),Text(r,8),r.GetString(9),r.GetString(10),r.GetString(11),r.GetString(12));
    public async Task<IReadOnlyList<PhysicalReport>> ReportsAsync(Guid form,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var cmd=Cmd(c,null,"SELECT "+ReportColumns+" FROM planning.physical_reports r JOIN planning.physical_forms f ON f.id=r.form_id WHERE r.form_id=@id ORDER BY r.revision DESC",("id",form));
        var items=new List<PhysicalReport>();await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await reader.ReadAsync(ct).ConfigureAwait(false))items.Add(ReadReport(reader));return items;
    }
    public async Task<PhysicalReport> IssueAsync(Guid id,PhysicalFormAction request,int actor,CancellationToken ct)
    {
        var report=await Mutate(request.RequestId,actor,new{Operation="Issue",id,Request=request},async(c,tx)=>
        {
            var form=await Form(c,tx,id,ct).ConfigureAwait(false);var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
            if(row.RunId!=form.RunId||form.State=="Voided"||!form.Prepared||form.Version==0)throw new PlanningValidationException("La ejecución activa requiere una hoja terminada y resultados guardados.");
            if(form.Version!=request.Version)throw new PlanningConflictException("Los resultados cambiaron. Vuelva a cargar el formato.");
            var template=await Template(c,tx,id,ct).ConfigureAwait(false);PhysicalRules.ValidateResults(form.Results,template,true);
            var existing=await Scalar(c,tx,"SELECT id FROM planning.physical_reports WHERE form_id=@form AND result_version=@version",ct,("form",id),("version",form.Version)).ConfigureAwait(false);
            var reportId=existing is Guid previous?previous:Guid.NewGuid();
            if(existing is null)
            {
                var revision=Convert.ToInt32(await Scalar(c,tx,"SELECT coalesce(max(revision),0)+1 FROM planning.physical_reports WHERE form_id=@form",ct,("form",id)).ConfigureAwait(false),CultureInfo.InvariantCulture);
                var paths=ReportPaths(row.Job,form.Method,form.Id,reportId,revision);
                await Exec(c,tx,"INSERT INTO planning.physical_reports(id,form_id,revision,result_version,state,template_snapshot,actor_id,pdf_path,xlsx_path) VALUES(@id,@form,@revision,@version,'Pending',@template::jsonb,@actor,@pdf,@xlsx)",ct,
                    ("id",reportId),("form",id),("revision",revision),("version",form.Version),("template",Encode(template!)),("actor",actor),("pdf",paths.Pdf),("xlsx",paths.Xlsx)).ConfigureAwait(false);
                await Event(c,tx,form.RunId,"ReportRequested",actor,"Verify",request.Reason??"Emisión de documento",new{},new{reportId,form.Version},ct).ConfigureAwait(false);
            }
            return reportId;
        },ct).ConfigureAwait(false);
        return await Generate(report,actor,ct).ConfigureAwait(false);
    }
    private async Task<PhysicalReport> Generate(Guid id,int actor,CancellationToken ct)
    {
        // Result saves are already committed. Document failure can never roll them back.
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        Guid formId;long resultVersion;string state;int revision;string? pdfRelative,xlsxRelative;
        await using(var cmd=Cmd(c,tx,"SELECT form_id,result_version,state,revision,pdf_path,xlsx_path FROM planning.physical_reports WHERE id=@id FOR UPDATE",("id",id)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("Reporte desconocido.");formId=r.GetGuid(0);resultVersion=r.GetInt64(1);state=r.GetString(2);revision=r.GetInt32(3);pdfRelative=Text(r,4);xlsxRelative=Text(r,5);}
        if(state!="Stored")
        {
            var form=await Form(c,tx,formId,ct).ConfigureAwait(false);var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
            if(row.RunId!=form.RunId||form.State=="Voided"||form.Version!=resultVersion||!form.Prepared)throw new PlanningConflictException("El formato cambió mientras se generaba el documento.");
            try
            {
                var template=await Template(c,tx,form.Id,ct).ConfigureAwait(false)??throw new PlanningValidationException("No hay plantilla oficial.");
                // Keep the first planned paths across retries and later JOB/method edits. Stored archives keep their original paths.
                if(pdfRelative is null||xlsxRelative is null)
                {
                    var paths=ReportPaths(row.Job,form.Method,form.Id,id,revision);pdfRelative=paths.Pdf;xlsxRelative=paths.Xlsx;
                    await Exec(c,tx,"UPDATE planning.physical_reports SET pdf_path=@pdf,xlsx_path=@xlsx WHERE id=@id",ct,("pdf",pdfRelative),("xlsx",xlsxRelative),("id",id)).ConfigureAwait(false);
                }
                var pdfPath=SafePath(pdfRelative);var xlsxPath=SafePath(xlsxRelative);
                byte[] pdf,xlsx;
                if(File.Exists(pdfPath)&&File.Exists(xlsxPath)){pdf=await File.ReadAllBytesAsync(pdfPath,ct).ConfigureAwait(false);xlsx=await File.ReadAllBytesAsync(xlsxPath,ct).ConfigureAwait(false);}
                else
                {
                    var values=new Dictionary<string,string>(form.Results,StringComparer.Ordinal){["job"]=row.Job,["test"]=row.Test,["method"]=form.Method,["component"]=form.Component,["formId"]=form.Id.ToString(),["runId"]=form.RunId.ToString(),["revision"]=resultVersion.ToString(CultureInfo.InvariantCulture)};
                    var document=await renderer.RenderAsync(template,values,ct).ConfigureAwait(false);pdf=document.Pdf;xlsx=document.Xlsx;
                    ValidateDocument(pdf,xlsx);await WriteOnce(xlsxPath,xlsx,ct).ConfigureAwait(false);await WriteOnce(pdfPath,pdf,ct).ConfigureAwait(false);
                    // If a previous process stored one artifact before failing, hash the actual persisted bytes.
                    pdf=await File.ReadAllBytesAsync(pdfPath,ct).ConfigureAwait(false);xlsx=await File.ReadAllBytesAsync(xlsxPath,ct).ConfigureAwait(false);
                }
                ValidateDocument(pdf,xlsx);
                await Exec(c,tx,"UPDATE planning.physical_reports SET state='Stored',pdf_path=@pdf,xlsx_path=@xlsx,pdf_sha256=@pdfsha,xlsx_sha256=@xlsxsha,error=NULL WHERE id=@id",ct,
                    ("pdf",pdfRelative),("xlsx",xlsxRelative),("pdfsha",Convert.ToHexString(SHA256.HashData(pdf))),("xlsxsha",Convert.ToHexString(SHA256.HashData(xlsx))),("id",id)).ConfigureAwait(false);
                await Exec(c,tx,"UPDATE planning.physical_forms SET state='Issued',document_state='Stored',document_error=NULL WHERE id=@id",ct,("id",formId)).ConfigureAwait(false);
                var pending=(bool)(await Scalar(c,tx,"SELECT EXISTS(SELECT 1 FROM planning.physical_forms f WHERE f.run_id=@run AND f.state<>'Voided' AND NOT EXISTS(SELECT 1 FROM planning.physical_reports r WHERE r.form_id=f.id AND r.result_version=f.version AND r.state='Stored'))",ct,("run",form.RunId)).ConfigureAwait(false))!;
                run.States["Verify"]=pending?"Partial":"Done";
                await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@id",ct,("states",Encode(run.States)),("id",form.RunId)).ConfigureAwait(false);
                await Event(c,tx,form.RunId,"ReportStored",actor,"Verify","Documento inmutable almacenado",new{},new{id,resultVersion,run.States},ct).ConfigureAwait(false);
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or PlanningValidationException or System.ComponentModel.Win32Exception or TimeoutException or System.IO.InvalidDataException)
            {
                var error=ex is PlanningValidationException?ex.Message:"No se pudo generar o almacenar el documento. Revise la configuración y los permisos de almacenamiento del servidor.";
                await Exec(c,tx,"UPDATE planning.physical_reports SET state='Failed',error=@error WHERE id=@id",ct,("error",error),("id",id)).ConfigureAwait(false);
                await Exec(c,tx,"UPDATE planning.physical_forms SET document_state='Failed',document_error=@error WHERE id=@id",ct,("error",error),("id",formId)).ConfigureAwait(false);
                await Event(c,tx,form.RunId,"ReportFailed",actor,"Verify",error,new{},new{id,Exception=ex.GetType().Name},ct).ConfigureAwait(false);
            }
        }
        await using var read=Cmd(c,tx,"SELECT "+ReportColumns+" FROM planning.physical_reports r JOIN planning.physical_forms f ON f.id=r.form_id WHERE r.id=@id",("id",id));
        PhysicalReport report;await using(var reader=await read.ExecuteReaderAsync(ct).ConfigureAwait(false)){await reader.ReadAsync(ct).ConfigureAwait(false);report=ReadReport(reader);}
        await tx.CommitAsync(ct).ConfigureAwait(false);return report;
    }
    internal static void ValidateDocument(byte[] pdf,byte[] xlsx)
    {
        if(pdf.Length<20||!pdf.AsSpan(0,5).SequenceEqual("%PDF-"u8)||pdf.AsSpan().LastIndexOf("%%EOF"u8)<Math.Max(0,pdf.Length-1024)||xlsx.Length<20||xlsx[0]!='P'||xlsx[1]!='K')throw new InvalidDataException("El conversor no produjo PDF/XLSX válidos.");
        if(pdf.Length>30*1024*1024||xlsx.Length>30*1024*1024)throw new InvalidDataException("Documento demasiado grande.");
        using var buffer=new MemoryStream(xlsx,false);using var archive=new ZipArchive(buffer,ZipArchiveMode.Read);
        if(archive.GetEntry("[Content_Types].xml") is null||archive.GetEntry("xl/workbook.xml") is null||archive.Entries.Sum(e=>e.Length)>100*1024*1024)throw new InvalidDataException("El XLSX no contiene un libro válido o excede sus límites.");
    }
    internal string SafePath(string relative)
    {
        if(string.IsNullOrWhiteSpace(options.ReportRoot)||!Path.IsPathFullyQualified(options.ReportRoot))throw new PlanningValidationException("Configure Physical:ReportRoot en el servidor.");
        var root=Path.GetFullPath(options.ReportRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;var path=Path.GetFullPath(Path.Combine(root,relative));
        if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||Path.IsPathRooted(relative))throw new PlanningValidationException("Ruta documental inválida.");
        for(var dir=Path.GetDirectoryName(path);dir is not null&&dir.Length>=root.TrimEnd(Path.DirectorySeparatorChar).Length;dir=Path.GetDirectoryName(dir))
            if(Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new PlanningValidationException("El almacenamiento no admite enlaces de directorios.");
        return path;
    }
    private static async Task WriteOnce(string path,byte[] bytes,CancellationToken ct)
    {
        if(File.Exists(path))return;Directory.CreateDirectory(Path.GetDirectoryName(path)!);var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{await File.WriteAllBytesAsync(temporary,bytes,ct).ConfigureAwait(false);File.Move(temporary,path,false);}finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public async Task<(string Path,string ContentType,string Name)> DownloadAsync(Guid report,bool xlsx,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var cmd=Cmd(c,null,"SELECT pdf_path,xlsx_path,pdf_sha256,xlsx_sha256 FROM planning.physical_reports WHERE id=@id AND state='Stored'",("id",report));
        string relative,expected;await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("El reporte todavía no está almacenado.");relative=r.GetString(xlsx?1:0);expected=r.GetString(xlsx?3:2);}
        var path=SafePath(relative);await using var stream=File.OpenRead(path);var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,ct).ConfigureAwait(false));
        if(hash!=expected)throw new PlanningValidationException("La huella del archivo no coincide con su versión registrada.");
        return(path,xlsx?"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet":"application/pdf",$"{report:N}."+(xlsx?"xlsx":"pdf"));
    }
    public async Task<byte[]> BlankFormAsync(Guid id,int actor,string reason,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var form=await Form(c,tx,id,ct).ConfigureAwait(false);if(form.State=="Voided")throw new PlanningValidationException("El formato está anulado.");
        var template=await Template(c,tx,id,ct).ConfigureAwait(false);if(template is null||!template.Approved)throw new PlanningValidationException("Falta la plantilla oficial aprobada. Puede conservar componentes y resultados parciales.");
        var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=form.RunId||form.Prepared||form.State=="Issued")throw new PlanningValidationException("Este trabajo ya fue enviado o verificado. No se imprimió otra hoja en blanco.");
        var values=new Dictionary<string,string>{["job"]=row.Job,["test"]=row.Test,["method"]=form.Method,["component"]=form.Component,["formId"]=form.Id.ToString(),["runId"]=form.RunId.ToString()};
        var document=await renderer.RenderAsync(template,values,ct).ConfigureAwait(false);
        var paper=PhysicalPaperDocument.Identify(document.Pdf,form,row);
        var printed=await Scalar(c,tx,"SELECT EXISTS(SELECT 1 FROM planning.physical_events WHERE run_id=@run AND action='FormPrintRequested' AND after_value->>'id'=@form)",ct,("run",form.RunId),("form",form.Id.ToString())).ConfigureAwait(false) is true;
        var printReason=printed?Reason(reason):string.IsNullOrWhiteSpace(reason)?"Primera impresión de formato":Reason(reason);
        await Event(c,tx,form.RunId,"FormPrintRequested",actor,"Forms",printReason,new{},new{form.Id,form.Method,Barcode=PhysicalBarcode.Form(form.Id)},ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return paper;
    }
}
