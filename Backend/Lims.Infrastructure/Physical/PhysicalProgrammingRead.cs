using Lims.Contracts.Physical;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    public async Task<PhysicalPage> WorksheetAsync(string code,CancellationToken ct)
    {
        string job;try{job=PhysicalBarcode.Worksheet(code);}catch(ArgumentException ex){throw new Lims.Application.Planning.PlanningValidationException(ex.Message);}
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        var availability=await Availability(c,tx,ct).ConfigureAwait(false);
        var result=await Query(c,tx,new(),ct,job,availability).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return result;
    }
    // WIP membership retains completed rows; eligibility depends on the preceding required stations.
    private static string TabPredicate(string station)=>"""
        EXISTS(SELECT 1 FROM jsonb_array_elements_text(coalesce(r.route,rt.route)->'order') WITH ORDINALITY AS current_stage(name,position)
          WHERE current_stage.name='STATION' AND NOT EXISTS(
            SELECT 1 FROM jsonb_array_elements_text(coalesce(r.route,rt.route)->'order') WITH ORDINALITY AS previous_stage(name,position)
            WHERE previous_stage.position<current_stage.position AND coalesce(r.states->>previous_stage.name,'Pending')<>'Done'
              AND NOT ('STATION'='Verify' AND previous_stage.name='Prepare' AND r.states->>'Prepare'='Partial')))
        """.Replace("STATION",station,StringComparison.Ordinal);

    private static async Task ReadStamps(NpgsqlConnection c,NpgsqlTransaction tx,List<PhysicalRow> rows,CancellationToken ct)
    {
        var ids=rows.Where(r=>r.RunId is not null).Select(r=>r.RunId!.Value).ToArray();if(ids.Length==0)return;
        const string sql="""
            SELECT DISTINCT ON(h.run_id,s.name) h.run_id,s.name,h.actor_id,a.nombre,h.at,h.after_value->>'shift'
            FROM planning.physical_events h JOIN planning.actors a ON a.id=h.actor_id
            CROSS JOIN (VALUES('Cut'),('Laundry'),('Prepare'),('Verify')) AS s(name)
            WHERE h.run_id=ANY(@ids) AND ((h.action='StationCompleted' AND h.reason='Escaneo '||s.name)
              OR (s.name='Prepare' AND h.action='FormSentToVerification')
              OR (s.name='Verify' AND h.action='ReportStored'))
            ORDER BY h.run_id,s.name,h.at DESC,h.id DESC
            """;
        var stamps=new Dictionary<Guid,Dictionary<string,PhysicalStageStamp>>();
        await using var cmd=Cmd(c,tx,sql,("ids",ids));await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while(await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id=reader.GetGuid(0);if(!stamps.TryGetValue(id,out var stages))stamps[id]=stages=new(StringComparer.Ordinal);
            stages.Add(reader.GetString(1),new(reader.GetInt32(2),reader.GetString(3),reader.GetFieldValue<DateTimeOffset>(4),Text(reader,5)));
        }
        for(var i=0;i<rows.Count;i++)if(rows[i].RunId is {} run&&stamps.TryGetValue(run,out var stages))
            rows[i]=rows[i] with{Stamps=stages.Where(s=>rows[i].States.GetValueOrDefault(s.Key) is "Done" or "Partial").ToDictionary(s=>s.Key,s=>s.Value,StringComparer.Ordinal)};
    }
}
