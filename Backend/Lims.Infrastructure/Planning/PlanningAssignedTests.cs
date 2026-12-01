using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    // A test assignment belongs to the JOB, independent of the selected file,
    // execution origin, classification, date window or operational disposition.
    private static async Task<string> AssignedTestJobsSql(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        var sql="SELECT e.job FROM planning.episodes e JOIN planning.executions x ON x.episode_id=e.id";
        foreach(var table in new[]{"planificacion_activa","planificacion_archivada"})
        {
            await using var cmd=Command(c,tx,"SELECT to_regclass(@table) IS NOT NULL",("table","public."+table));
            if(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)continue;
            // Archived installations can have fewer columns. Never split a composite
            // key: JOBs containing hyphens must keep their exact identity.
            sql+=$" UNION SELECT coalesce(nullif(trim(to_jsonb(a)->>'jobs'),''),nullif(trim(to_jsonb(a)->>'report_no'),'')) FROM public.{table} a WHERE coalesce(nullif(trim(to_jsonb(a)->>'test_name_tecnico'),''),nullif(trim(to_jsonb(a)->>'prueba'),''),nullif(trim(to_jsonb(a)->>'nombre_prueba_plan'),'')) IS NOT NULL";
        }
        return sql;
    }
    private static async Task<HashSet<string>> AssignedTestJobs(NpgsqlConnection c,NpgsqlTransaction tx,string[] jobs,CancellationToken ct)
    {
        var sql=await AssignedTestJobsSql(c,tx,ct).ConfigureAwait(false);
        await using var cmd=Command(c,tx,"SELECT DISTINCT job FROM ("+sql+") assigned WHERE job=ANY(@jobs)",("jobs",jobs));
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var result=new HashSet<string>(StringComparer.Ordinal);
        while(await r.ReadAsync(ct).ConfigureAwait(false))result.Add(r.GetString(0));
        return result;
    }
}
