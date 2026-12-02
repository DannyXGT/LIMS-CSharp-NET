using Lims.Contracts.Planning;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    public async Task<JobDossier?> ConsultationDossierAsync(string job,CancellationToken ct)
    {
        var token=Required(job,200,"JOB").ToUpperInvariant();
        var page=await ConsultationPage(new(Search:token,SearchMode:"Exact",Scope:"History",PageSize:6000,Projection:"Jobs"),6000,ct).ConfigureAwait(false);
        if(page.Total==0)return null;
        if(page.Total>page.Items.Count)throw new Application.Planning.PlanningValidationException("El expediente supera 6,000 combinaciones. Consulte sus episodios y fuentes por separado.");
        var nativeIds=page.Items.SelectMany(r=>r.ConsultationSources??[]).Where(s=>s.EpisodeId is{} id&&id!=Guid.Empty).Select(s=>s.EpisodeId!.Value).Distinct().ToArray();
        if(nativeIds.Length==1)
        {
            var native=await DossierAsync(nativeIds[0],ct).ConfigureAwait(false);
            if(native is not null&&!page.Items.Any(r=>r.ConsultationConflict))return native with{Tests=page.Items,CoverageNotice=page.Scope?.Notice};
        }
        var row=page.Items.OrderByDescending(r=>r.InDate).First();
        var history=new List<PlanningHistory>();var sources=new List<PlanningSource>();var incidents=new List<PlanningIncident>();
        if(nativeIds.Length>0)
        {
            await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
            await using(var cmd=Command(c,tx,"SELECT h.id,h.action,h.actor_id,h.at,h.reason,h.details::text,a.nombre FROM planning.history h LEFT JOIN planning.actors a ON a.id=h.actor_id WHERE h.episode_id=ANY(@ids) ORDER BY h.at DESC,h.id LIMIT 1000",("ids",nativeIds)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))history.Add(new(r.GetGuid(0),r.GetString(1),r.GetInt32(2),r.GetFieldValue<DateTimeOffset>(3),r.GetString(4),r.GetString(5),NullableString(r,6)));
            await using(var cmd=Command(c,tx,"SELECT s.batch_id,s.file,s.sheet,s.row_number,CASE WHEN s.file='Summary' THEN b.summary_sha256 ELSE b.report_sha256 END,b.applied_at,s.fields::text FROM planning.source_rows s JOIN planning.batches b ON b.id=s.batch_id WHERE s.episode_id=ANY(@ids) ORDER BY b.applied_at DESC,s.file,s.row_number LIMIT 2000",("ids",nativeIds)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))sources.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4),r.GetFieldValue<DateTimeOffset>(5),r.GetString(6)));
            await using(var cmd=Command(c,tx,"SELECT id,episode_id,kind,state,reason,version FROM planning.incidents WHERE episode_id=ANY(@ids) ORDER BY kind",("ids",nativeIds)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))incidents.Add(new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),NullableString(r,4),r.GetInt64(5)));
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        return new(Guid.Empty,token,new(row.Buyer,row.Vendor,row.Service,row.InDate,row.DueDate,null,null,row.Usd),0,page.Items,incidents,history,sources,
            Control:new(row.Job,row.OnHold,row.JobLabel,row.HoldReason,row.ControlVersion),Official:new(row.SampleStatus,row.OfficialJobStatus),ReadOnly:true,CoverageNotice:page.Scope?.Notice+
                (nativeIds.Length>0?" Se conservan las identidades de ingresos distintos. Abra el episodio de origen para consultar su historial y editar datos específicos.":" Datos consultados de las fuentes existentes; no se ha creado un episodio ni historial nativo para este JOB."));
    }
}
