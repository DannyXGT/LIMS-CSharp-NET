using Lims.Application.Planning;
using Npgsql;
using NpgsqlTypes;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    private static async Task<Dictionary<string,long>> InsertNewReactRows(NpgsqlConnection c,NpgsqlTransaction tx,PlanningPlan plan,Dictionary<Guid,ProposedEpisode> episodes,CancellationToken ct)
    {
        var active=(plan.Admissions??[]).Where(a=>a.State=="Active").Select(a=>a.ExecutionId).ToHashSet();
        var groups=plan.Executions.Where(x=>active.Contains(x.Id)).GroupBy(x=>x.Job+" - "+x.Equivalence,StringComparer.Ordinal).ToArray();
        var existingKeys=new HashSet<string>(StringComparer.Ordinal);var owned=new HashSet<Guid>();
        await using(var cmd=Command(c,tx,"SELECT job_prueba FROM public.planificacion_activa WHERE job_prueba=ANY(@keys)",("keys",groups.Select(g=>g.Key).ToArray())))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while(await r.ReadAsync(ct).ConfigureAwait(false))existingKeys.Add(r.GetString(0));
        await using(var cmd=Command(c,tx,"SELECT execution_id FROM planning.react_execution_links WHERE execution_id=ANY(@ids) AND react_row_id IS NOT NULL",("ids",active.ToArray())))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while(await r.ReadAsync(ct).ConfigureAwait(false))owned.Add(r.GetGuid(0));
        var fresh=groups.Where(g=>!existingKeys.Contains(g.Key)&&g.All(x=>x.ReactRowId is null&&!owned.Contains(x.Id)&&x.Origin=="ReportList"&&x.Rule!="ReactSide2:v1")&&episodes.ContainsKey(g.First().EpisodeId)).ToArray();
        var result=new Dictionary<string,long>(StringComparer.Ordinal);
        // These keys were validated by PrepareReactPlan and protected by the confirmation's
        // table locks/state token. Existing rows and explicit identities use the original path.
        foreach(var chunk in fresh.Chunk(256))
        {
            await using var batch=new NpgsqlBatch(c,tx);
            foreach(var group in chunk)
            {
                var x=group.First();var e=episodes[x.EpisodeId];
                var command=new NpgsqlBatchCommand("""
                    INSERT INTO public.planificacion_activa(job_prueba,jobs,report_no,prueba,nombre_prueba_plan,test_name_tecnico,
                      laboratorio,lab,fecha_ingreso,reg_date,due_date,delivery_date,cliente,buyer_name,buyer_excel2,vendor,
                      servicio,service_type,tipo_prioridad,usd,usd_p,pi_total_amt,pi_currency,sample_status,status_tips,close_date,comentarios)
                    VALUES(@key,@job,@job,@eq,@eq,@test,@lab,@lab,@indate::date,@indate::date,@due::date,@due::date,@buyer,@buyer,@buyer,@vendor,
                      @service,@service,@priority,@usd::numeric,@over250,@amount::numeric,@currency,@status,@status,@close::date,@comment) RETURNING id
                    """);
                foreach(var (name,value) in new (string,object?)[]{("key",group.Key),("job",x.Job),("eq",x.Equivalence),("test",x.OriginalTest),("lab",x.Laboratory),
                    ("indate",e.Source.InDate),("due",e.Source.DueDate),("buyer",e.Source.Buyer),("vendor",e.Source.Vendor),("service",e.Source.Service),
                    ("priority",e.Source.Service is null?null:IsEmergency(e.Source.Service)?e.Source.Service:"NO"),("usd",e.Source.Usd),
                    ("over250",e.Source.Usd is null?null:e.Source.Usd>250?"SI":"NO"),("amount",e.Source.Amount),("currency",e.Source.Currency),
                    ("status",e.Official?.SampleStatus),("close",e.Official?.CloseDate),("comment",x.Rule is null?"":$"Regla {x.Rule}; ejecución fuente {x.ParentExecutionId}")})
                {
                    var parameter=new NpgsqlParameter{ParameterName=name,Value=value??DBNull.Value};
                    if(value is null)parameter.NpgsqlDbType=NpgsqlDbType.Text;
                    command.Parameters.Add(parameter);
                }
                batch.BatchCommands.Add(command);
            }
            await using var reader=await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            for(var i=0;i<chunk.Length;i++)
            {
                if(!await reader.ReadAsync(ct).ConfigureAwait(false))throw new InvalidDataException("El servidor no devolvió la identidad de la nueva fila React.");
                result.Add(chunk[i].Key,reader.GetInt64(0));
                if(i+1<chunk.Length&&!await reader.NextResultAsync(ct).ConfigureAwait(false))throw new InvalidDataException("Faltan identidades del lote React.");
            }
        }
        return result;
    }
}
