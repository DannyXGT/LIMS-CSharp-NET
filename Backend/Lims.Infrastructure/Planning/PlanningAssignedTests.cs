using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    // A test assignment belongs to the JOB, independent of the selected file,
    // execution origin, classification, date window or operational disposition.
    private static async Task<string> AssignedTestJobsSql(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        var sql="SELECT e.job FROM planning.episodes e JOIN planning.executions x ON x.episode_id=e.id WHERE nullif(trim(x.original_test),'') IS NOT NULL";
        var columns=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        await using(var cmd=Command(c,tx,"SELECT table_name,column_name FROM information_schema.columns WHERE table_schema='public' AND table_name IN ('planificacion_activa','planificacion_archivada')"))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while(await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var table=r.GetString(0);if(!columns.TryGetValue(table,out var names))columns.Add(table,names=new(StringComparer.Ordinal));
                names.Add(r.GetString(1));
            }
        foreach(var table in new[]{"planificacion_activa","planificacion_archivada"})
        {
            if(!columns.TryGetValue(table,out var names))continue;
            // Archived installations can have fewer columns. Never split a composite
            // key: JOBs containing hyphens must keep their exact identity.
            // Select only the known identity columns. Serializing entire operational
            // records here repeated the work for every row and prevented filter pushdown.
            string Value(IEnumerable<string> fields)
            {
                var available=fields.Where(names.Contains).Select(name=>$"nullif(trim(a.{name}),'')").ToArray();
                return available.Length switch{0=>"NULL::text",1=>available[0],_=>"coalesce("+string.Join(',',available)+")"};
            }
            var job=Value(["jobs","job","report_no"]);var test=Value(["test_name_tecnico","prueba","nombre_prueba_plan"]);
            if(job=="NULL::text"||test=="NULL::text")continue;
            sql+=$" UNION ALL SELECT upper({job}) FROM public.{table} a WHERE {test} IS NOT NULL";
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
