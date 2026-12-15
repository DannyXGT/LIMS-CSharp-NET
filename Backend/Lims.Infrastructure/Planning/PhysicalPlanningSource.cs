using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    internal static async Task<(string Prefix,string Executions,string Active,string Join,string Schedule,string Priority,string Customer,(string,object?)[] Args)> PhysicalSource(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        var catalogue=await ReadReportCatalogue(c,tx,ct).ConfigureAwait(false);
        var active="NOT x.no_program AND NOT coalesce(jc.on_hold,false) AND ((coalesce(e.official_fields->>'sampleStatus','') NOT IN ('Report Closed','Invoice Generated') AND nullif(e.official_fields->>'closeDate','') IS NULL) OR x.execution_type IN ('Reanalysis:v1','Revalidation:v1','Reprocess:v1')) AND "+VisiblePlanningJobSql;
        var linked=await HasReactLinks(c,tx,ct).ConfigureAwait(false);
        if(linked)active+=" AND "+ReactOperationalPredicate;
        if(await HasWorkflowSchema(c,tx,ct).ConfigureAwait(false))active+=" AND "+WorkflowEligibleSql;
        var join=linked?" LEFT JOIN planning.react_execution_links pl ON pl.execution_id=x.id LEFT JOIN public.planificacion_activa pa ON pa.id=pl.react_row_id ":"";
        // Digitization time is not the schedule assigned by Planning. Leave an unavailable schedule empty.
        var nativeTime="NULL::text";
        var schedule=linked?"coalesce(nullif(to_jsonb(pa)->>'report_horario',''),nullif(to_jsonb(pa)->>'horario',''),nullif(to_jsonb(pa)->>'hora',''),"+nativeTime+")":nativeTime;
        var priority=linked?"coalesce(nullif(to_jsonb(pa)->>'prioridad',''),nullif(to_jsonb(pa)->>'tipo_prioridad',''))":"NULL::text";
        var customer=linked?"nullif(to_jsonb(pa)->>'cliente','')":"NULL::text";
        return(catalogue.Sql,catalogue.Sql.Length>0?"report_executions":"planning.executions",active,join,schedule,priority,customer,catalogue.Args);
    }
}
