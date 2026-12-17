using Lims.Application.Planning;
using Lims.Contracts.Physical;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    public async Task<IReadOnlyList<PhysicalSticker>> StickersAsync(Guid run,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd=Cmd(c,null,"SELECT s.id,s.run_id,e.job,coalesce(x.equivalence,x.original_test),s.barcode,s.created_at FROM planning.physical_stickers s JOIN planning.physical_runs r ON r.id=s.run_id JOIN planning.executions x ON x.id=r.execution_id JOIN planning.episodes e ON e.id=x.episode_id WHERE s.run_id=@run ORDER BY s.sequence",("run",run));
        var items=new List<PhysicalSticker>();await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while(await reader.ReadAsync(ct).ConfigureAwait(false))items.Add(new(reader.GetInt64(0),reader.GetGuid(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetFieldValue<DateTimeOffset>(5)));return items;
    }
    public async Task<PhysicalScanResult> PrepareAsync(Guid run,Guid request,string station,IReadOnlyList<Guid> forms,int actor,CancellationToken ct)
    {
        var stickers=await StickersAsync(run,ct).ConfigureAwait(false);var sticker=stickers.Count>0?stickers[0]:throw new PlanningValidationException("La ejecución no tiene identificación.");
        return await ScanAsync(new(request,"Prepare",sticker.Barcode,station,forms),actor,ct).ConfigureAwait(false);
    }
    public async Task<IReadOnlyList<PhysicalPrintRequest>> PrintQueueAsync(CancellationToken ct,IReadOnlyList<Guid>? runIds=null)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        if(runIds?.Count>500)throw new PlanningValidationException("La impresión admite hasta 500 ensayos por worksheet.");
        await using var cmd=Cmd(c,null,"""
            SELECT p.id,s.id,e.job,coalesce(x.equivalence,x.original_test),s.barcode,s.created_at,p.state,p.printer,p.error
            FROM planning.physical_prints p JOIN planning.physical_stickers s ON s.id=p.sticker_id
            JOIN planning.physical_runs r ON r.id=s.run_id JOIN planning.executions x ON x.id=r.execution_id JOIN planning.episodes e ON e.id=x.episode_id
            WHERE p.state IN ('Queued','Failed','Reserved','Submitted') AND (NOT @scoped OR r.id=ANY(@runs)) ORDER BY p.created_at,p.id LIMIT 2500
            """,("scoped",runIds is not null),("runs",runIds?.ToArray()??Array.Empty<Guid>()));
        var items=new List<PhysicalPrintRequest>();await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while(await reader.ReadAsync(ct).ConfigureAwait(false))items.Add(new(reader.GetGuid(0),reader.GetInt64(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetFieldValue<DateTimeOffset>(5),reader.GetString(6),Text(reader,7),Text(reader,8)));return items;
    }
    public Task<bool> PrintActionAsync(PhysicalPrintAction request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="Print",Request=request},async(c,tx)=>
    {
        if(request.PrintIds.Count is <1 or >2500||request.Action is not ("Reserved" or "Submitted" or "Confirmed" or "Failed" or "Queued")||request.Printer?.Length>200)throw new PlanningValidationException("Estado de impresión inválido.");
        var reason=request.Action is "Failed" or "Queued"?Reason(request.Reason):request.Reason??"Estado de impresión registrado por el operador";
        foreach(var id in request.PrintIds.Distinct().Order())
        {
            var before=await Scalar(c,tx,"SELECT state FROM planning.physical_prints WHERE id=@id FOR UPDATE",ct,("id",id)).ConfigureAwait(false) as string??throw new PlanningValidationException("Solicitud de impresión desconocida.");
            if(before=="Confirmed")throw new PlanningValidationException("Una impresión confirmada requiere reimpresión explícita.");
            if(request.Action=="Reserved"&&before is not ("Queued" or "Failed"))throw new PlanningConflictException("Otra estación ya reservó esta solicitud de impresión.");
            if(before=="Reserved"&&request.Action is "Submitted" or "Failed")
            {
                var owner=await Scalar(c,tx,"SELECT claimed_by=@actor AND printer=@printer FROM planning.physical_prints WHERE id=@id",ct,("actor",actor),("printer",request.Printer),("id",id)).ConfigureAwait(false);
                if(owner is not true)throw new PlanningConflictException("La impresión está reservada por otra sesión.");
            }
            if(request.Action=="Submitted"&&before!="Reserved")throw new PlanningValidationException("Reserve las solicitudes antes de enviarlas a Windows.");
            if(request.Action=="Confirmed"&&before!="Submitted")throw new PlanningValidationException("Solo se puede confirmar físicamente una solicitud enviada.");
            await Exec(c,tx,"UPDATE planning.physical_prints SET state=@state,printer=@printer,claimed_by=@actor,error=@error::text,updated_at=now() WHERE id=@id",ct,("state",request.Action),("printer",request.Printer),("actor",actor),("error",request.Action=="Failed"?reason:null),("id",id)).ConfigureAwait(false);
            var run=(Guid)(await Scalar(c,tx,"SELECT s.run_id FROM planning.physical_prints p JOIN planning.physical_stickers s ON s.id=p.sticker_id WHERE p.id=@id",ct,("id",id)).ConfigureAwait(false))!;
            await Event(c,tx,run,"Print"+request.Action,actor,"Print",reason,new{id,State=before},request,ct).ConfigureAwait(false);
        }
        return true;
    },ct);
}
