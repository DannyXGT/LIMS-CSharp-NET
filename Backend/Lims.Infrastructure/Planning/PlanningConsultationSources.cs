using Lims.Application.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    private static readonly string[] ConsultationReactTables=["public.planificacion_activa","public.planificacion_archivada","public.tabla_programacion_quimica","planning.report_session_members","planning.report_schedule_status"];
    private static string ConsultationJson(params (string Key,string Sql)[] fields)=>"jsonb_build_object("+string.Join(',',fields.Select(f=>"'"+f.Key+"',"+f.Sql))+")";
    private static string ConsultationJobPredicate(string job,bool includeRepeatAlias=false)
    {
        static string Match(string value)=>$"(@search='' OR CASE WHEN @multiple THEN upper(trim({value}))=ANY(@jobs) WHEN @mode='Exact' THEN upper(trim({value}))=upper(@search) WHEN @mode='Prefix' THEN starts_with(upper(trim({value})),upper(@search)) ELSE strpos(upper({value}),upper(@search))>0 END)";
        return includeRepeatAlias?"("+Match(job)+" OR (x.execution_type='Reanalysis:v1' AND "+Match("'RE'||("+job+")")+"))":Match(job);
    }
    private async Task<(string Sql,(string,object?)[] Args,string Notice)> ConsultationSources(NpgsqlConnection c,NpgsqlTransaction tx,bool includeReviews,CancellationToken ct)
    {
        var biblioteca=await PostgresBiblioteca.Enabled(c,tx,ct).ConfigureAwait(false);
        var names=ConsultationReactTables.Concat(database.ReportTrackingTables).Distinct(StringComparer.Ordinal).ToArray();
        var schemas=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);var unavailable=new HashSet<string>(StringComparer.Ordinal);
        await using(var cmd=Command(c,tx,"SELECT table_schema||'.'||table_name,column_name,data_type,has_table_privilege(table_schema||'.'||table_name,'SELECT') FROM information_schema.columns WHERE (table_schema||'.'||table_name)=ANY(@tables)",("tables",names)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var table=r.GetString(0);if(!r.GetBoolean(3)){unavailable.Add(table);continue;}
            if(!schemas.TryGetValue(table,out var columns))schemas.Add(table,columns=new(StringComparer.Ordinal));columns[r.GetString(1)]=r.GetString(2);
        }
        var catalogue=await ReadReportCatalogue(c,tx,ct).ConfigureAwait(false);
        var hasLinks=await HasReactLinks(c,tx,ct).ConfigureAwait(false);
        var reviews=includeReviews&&schemas.ContainsKey("planning.report_session_members")&&schemas.ContainsKey("planning.report_schedule_status");
        var nativeCurrent="x.id IS NOT NULL AND NOT x.no_program AND nullif(trim(x.equivalence),'') IS NOT NULL AND ((coalesce(e.official_fields->>'sampleStatus','') NOT IN ('Report Closed','Invoice Generated') AND nullif(e.official_fields->>'closeDate','') IS NULL) OR x.execution_type IN ('Reanalysis:v1','Revalidation:v1','Reprocess:v1'))"+(hasLinks?" AND "+ReactOperationalPredicate:"");
        var nativePayload=ConsultationJson(
            ("episodeId","e.id"),("executionId","x.id"),("job","e.job"),("inDate","e.in_date"),("dueDate","e.due_date"),
            ("originalTest","x.original_test"),("equivalence","x.equivalence"),("laboratory","x.laboratory"),("service","e.service"),
            ("digitizedAt","x.digitized_at"),("testedOn","x.tested_on"),("digitizationState",DigitizationSql),("digitizedBy","x.digitized_by"),
            ("sourceTime","to_char(x.digitized_at AT TIME ZONE 'America/Guatemala','HH24:MI:SS')"),
            ("scheduleReviewState",reviews?ScheduleReviewStateSql:"NULL::text"),("scheduleReviewedBy",reviews?ScheduleReviewField("ra.nombre"):"NULL::text"),
            ("scheduleReviewedAt",reviews?ScheduleReviewField("rg.reviewed_at"):"NULL::timestamptz"),
            ("executionType","x.execution_type"),("origin","coalesce(x.origin,'Summary')"),("buyer","e.buyer"),("vendor","e.vendor"),("usd","e.usd"),
            ("hasIncidents","EXISTS(SELECT 1 FROM planning.incidents i WHERE i.episode_id=e.id AND i.state<>'Resolved')"),
            ("responsible","x.responsible"),("observation","x.observation"),("noteVersion","coalesce(x.note_version,0)"),
            ("noProgram","coalesce(x.no_program,false) OR upper(trim(coalesce(x.laboratory,'')))='NO PROGRAMAR'"),
            ("sampleStatus","e.official_fields->>'sampleStatus'"),("officialJobStatus","e.official_fields->>'jobStatus'"));
        static string WindowPredicate(string job)=>"(@dueWindow::date IS NULL OR upper(regexp_replace(trim("+job+"),'\\s+',' ','g')) IN (SELECT job_key FROM consultation_window_jobs))";
        var windowJobs=new List<string>{"SELECT upper(regexp_replace(trim(e.job),'\\s+',' ','g')) AS job_key FROM planning.episodes e WHERE e.due_date>=@dueWindow::date"};
        var sources=new List<string>{"SELECT e.job,coalesce(nullif(trim(x.equivalence),''),'? '||coalesce(x.original_test,''))||CASE WHEN x.execution_type IN ('Reanalysis:v1','Revalidation:v1','Reprocess:v1') THEN ' #execution# '||x.id::text ELSE '' END AS test_key,'Native'::text AS kind,"+
            "coalesce(x.id,e.id)::text AS source_id,"+nativePayload+" AS payload,"+nativeCurrent+" AS is_current,false AS archived,"+
            "EXISTS(SELECT 1 FROM planning.source_rows bs WHERE bs.batch_id=@batch::uuid AND bs.episode_id=e.id AND (x.id IS NULL OR bs.execution_id=x.id OR (x.origin='Manual' AND bs.file='Summary'))) AS batch_match,"+
            "coalesce(e.in_date,'0001-01-01'::date)::timestamp AS activity FROM planning.episodes e LEFT JOIN "+(catalogue.Sql.Length>0?"report_executions":"planning.executions")+" x ON x.episode_id=e.id WHERE "+ConsultationJobPredicate("e.job",true)+" AND "+WindowPredicate("e.job")};
        var tracking=database.ReportTrackingTables.FirstOrDefault(t=>schemas.TryGetValue(t,out var cols)&&cols.ContainsKey("job")&&cols.ContainsKey("prueba"));
        var selected=new[]{"public.planificacion_activa","public.planificacion_archivada",tracking,"public.tabla_programacion_quimica"}.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        foreach(var table in selected)
        {
            if(!schemas.TryGetValue(table,out var columns)||!columns.ContainsKey("id"))continue;
            var track=table==tracking||table=="public.tabla_programacion_quimica";
            var archived=table=="public.planificacion_archivada";
            string Column(params string[] aliases)=>aliases.FirstOrDefault(columns.ContainsKey) is{} name?"s.\""+name+"\"":"NULL";
            string Text(params string[] aliases)=>"coalesce("+string.Join(',',aliases.Where(columns.ContainsKey).Select(n=>"nullif(trim(s.\""+n+"\"::text),'')").Append("NULL::text"))+")";
            string Flag(params string[] aliases)=>"("+string.Join(" OR ",aliases.Where(columns.ContainsKey).Select(n=>"coalesce(lower(trim(s.\""+n+"\"::text)) IN ('true','t','1','si','sí','yes'),false)").Append("false"))+")";
            string Date(params string[] aliases)
            {
                var name=aliases.FirstOrDefault(columns.ContainsKey);if(name is null)return "NULL::date";
                var col="s.\""+name+"\"";var type=columns[name];
                return type=="date"?col:type.Contains("timestamp",StringComparison.Ordinal)?"("+col+(type=="timestamp with time zone"?" AT TIME ZONE 'America/Guatemala'":"")+")::date":$"CASE WHEN {col}::text ~ '^\\d{{4}}-\\d{{2}}-\\d{{2}}' THEN left({col}::text,10)::date END";
            }
            var job=Text(track?["job","jobs","report_no"]:["jobs","job","report_no"]);var test=biblioteca&&!track&&!archived?Text("nombre_prueba_plan","prueba"):Text("prueba","nombre_prueba_plan","test_name_tecnico");
            var sourceKind=track?"Tracking":archived?"ReactArchived":"ReactActive";
            var report=Flag("reportado","reporte_completo");var equipment=Flag("equipos","prueba_completa");
            var digitizedAt=columns.TryGetValue("report_completado_at",out var atType)&&atType.Contains("timestamp",StringComparison.Ordinal)?Column("report_completado_at"):"NULL::timestamptz";
            var hour="coalesce("+Text("report_horario","horario","hora")+",to_char("+digitizedAt+" AT TIME ZONE 'America/Guatemala','HH24:MI:SS'))";
            var testedOn=Date("report_fecha_prueba","fecha_prueba");
            var payload=ConsultationJson(("_source","'"+table+"'"),("episodeId","'00000000-0000-0000-0000-000000000000'::uuid"),("executionId","NULL::uuid"),
                ("job",job),("originalTest",Text("test_name_tecnico","prueba","nombre_prueba_plan")),("equivalence",test),("laboratory",Text("laboratorio","lab")),
                ("inDate",Date("fecha_ingreso","reg_date")),("dueDate",Date("due_date","delivery_date")),("service",Text("servicio","service_type")),
                ("buyer",Text("buyer_excel2","cliente","buyer_name")),("vendor",Text("vendor")),("usd",columns.TryGetValue("usd",out var usdType)&&usdType=="numeric"?Column("usd"):"NULL::numeric"),
                ("digitizedAt",digitizedAt),("testedOn",testedOn),("sourceTime",hour),("digitizedBy",Text("report_usuario_nombre","digitado_por")),
                ("digitizationState","CASE WHEN "+hour+" IS NOT NULL AND "+testedOn+" IS NOT NULL THEN 'Digitado' WHEN "+hour+" IS NOT NULL OR "+testedOn+" IS NOT NULL THEN 'Información incompleta' ELSE 'Sin información' END"),("origin","'"+sourceKind+"'"),
                ("noProgram","upper(coalesce("+Text("laboratorio","lab")+",''))='NO PROGRAMAR'"),("hasIncidents","false"),("noteVersion","0"),
                ("sampleStatus",Text("sample_status","status_tips")),("officialJobStatus",Text("job_status")),
                ("_report",report),("_reportComplete",Flag("reporte_completo")),("_equipment",equipment),("_preparation",Flag("preparacion")),("_sampling",Flag("muestreo")),
                ("_realizedOn","coalesce("+Date("fecha_reportado")+","+Date("fecha_equipos")+","+Date("fecha_prueba")+")"),
                ("_priority",Text("prioridad")));
            var current=track?(table=="public.tabla_programacion_quimica"?"upper(coalesce("+Text("estado")+",'ACTIVO')) NOT IN ('INACTIVO','RETIRADO','ARCHIVADO')":"false"):archived?"false":"true";
            var activity=Text("updated_at","fecha_reportado","fecha_equipos","created_at");
            windowJobs.Add($"SELECT upper(regexp_replace(trim({job}),'\\s+',' ','g')) AS job_key FROM {table} s WHERE {Date("due_date","delivery_date")}>=@dueWindow::date");
            sources.Add($"SELECT {job},{test},'{sourceKind}',s.id::text,{payload},{current},{(archived?"true":"false")},false,coalesce({activity}::timestamp,'0001-01-01'::timestamp) FROM {table} s WHERE {ConsultationJobPredicate(job)} AND {job} IS NOT NULL AND {test} IS NOT NULL AND {WindowPredicate(job)}");
        }
        var prefix=catalogue.Sql.Length>0?catalogue.Sql.TrimEnd()+",":"WITH ";
        var sql=prefix+" consultation_window_jobs AS ("+string.Join(" UNION ",windowJobs)+"), consultation_sources AS ("+string.Join(" UNION ALL ",sources)+"), normalized_sources AS (SELECT *,upper(regexp_replace(trim(job),'\\s+',' ','g')) AS job_key,upper(regexp_replace(trim(test_key),'\\s+',' ','g')) AS classified_key FROM consultation_sources), "+ConsultationGroupingSql;
        if(await HasWorkflowSchema(c,tx,ct).ConfigureAwait(false))
        {
            sql=sql.Replace("consultation AS (","consultation_workflow_base AS (",StringComparison.Ordinal)+"""
                , consultation AS (
                  SELECT b.job_key,b.classified_key,b.batch_match,b.payload||jsonb_build_object(
                    'inCurrentPlanning',coalesce((b.payload->>'inCurrentPlanning')::boolean,false) AND coalesce(w.eligible,true),
                    '_workflowManaged',coalesce(w.managed,false),'workflowLabel',w.label) AS payload
                  FROM consultation_workflow_base b LEFT JOIN LATERAL (
                    SELECT bool_or(
                """+WorkflowEligibleSql+"""
                    ) AS eligible,bool_or(EXISTS(SELECT 1 FROM planning.execution_workflows cw WHERE cw.execution_id=x.id OR cw.generated_execution_id=x.id)) AS managed,
                    string_agg((SELECT string_agg(DISTINCT
                      CASE cw.kind WHEN 'Reanalysis' THEN 'Reanálisis' WHEN 'Revalidation' THEN 'Revalidación' WHEN 'Reprocess' THEN 'Reproceso' WHEN 'Subcontract' THEN 'Subcontrato' ELSE 'Pendiente de muestra' END||' · '||
                      CASE cw.state WHEN 'Open' THEN 'Abierta' WHEN 'Resolved' THEN 'Finalizada' ELSE 'Cancelada' END,' / ')
                      FROM planning.execution_workflows cw WHERE (cw.execution_id=x.id OR cw.generated_execution_id=x.id) AND (cw.state<>'Cancelled' OR cw.generated_execution_id=x.id)),' / ') AS label
                    FROM planning.executions x WHERE x.id IN (
                      SELECT (s->>'executionId')::uuid FROM jsonb_array_elements(b.payload->'consultationSources') s WHERE s->>'executionId' IS NOT NULL)
                  ) w ON true)
                """;
        }
        var notice="Consulta por JOB + prueba clasificada. Incluye los registros nativos y las fuentes React disponibles; conserva las identidades de origen.";
        if(tracking is null)notice+=" Seguimiento analítico no disponible: no se presume avance a partir de la digitación.";
        if(!schemas.ContainsKey("public.planificacion_archivada"))notice+=" La fuente de archivados no está disponible.";
        if(unavailable.Count>0)notice+=" Hay fuentes sin permiso de lectura; la cobertura no es completa.";
        return (sql,catalogue.Args,notice);
    }
    private const string ConsultationGroupingSql="""
        jobs_with_tests AS (SELECT DISTINCT job_key FROM normalized_sources WHERE payload->>'originalTest' IS NOT NULL),
        source_groups AS (
          SELECT job_key,classified_key,bool_or(is_current) AS is_current,bool_or(archived) AS archived,bool_or(batch_match) AS batch_match,
            count(DISTINCT payload->>'executionId') FILTER(WHERE kind='Native') AS native_executions,
            count(DISTINCT payload->>'executionId') FILTER(WHERE kind='Native' AND payload->>'digitizationState'='Digitado') AS native_digitized,
            jsonb_agg(jsonb_build_object('source',CASE WHEN kind='Native' THEN CASE WHEN payload->>'executionId' IS NULL THEN 'planning.episodes' ELSE 'planning.executions' END ELSE payload->>'_source' END,'id',source_id,
              'episodeId',CASE WHEN kind='Native' THEN payload->'episodeId' ELSE 'null'::jsonb END,'executionId',payload->'executionId',
              'originalTest',payload->'originalTest','equivalence',payload->'equivalence','inDate',payload->'inDate','digitizationState',payload->'digitizationState') ORDER BY kind,source_id) AS sources
          FROM normalized_sources s LEFT JOIN jobs_with_tests jobs USING(job_key) WHERE payload->>'originalTest' IS NOT NULL OR jobs.job_key IS NULL
          GROUP BY job_key,classified_key
        ), native_rows AS (
          SELECT DISTINCT ON(job_key,classified_key) job_key,classified_key,payload
          FROM normalized_sources WHERE kind='Native' ORDER BY job_key,classified_key,activity DESC,source_id
        ), external_rows AS (
          SELECT DISTINCT ON(job_key,classified_key) job_key,classified_key,payload
          FROM normalized_sources WHERE kind IN ('ReactActive','ReactArchived') ORDER BY job_key,classified_key,(kind='ReactActive') DESC,activity DESC,
            CASE WHEN source_id ~ '^[0-9]+$' THEN source_id::numeric END DESC,source_id DESC
        ), tracking_rows AS (
          SELECT DISTINCT ON(job_key,classified_key) job_key,classified_key,payload
          FROM normalized_sources WHERE kind='Tracking' ORDER BY job_key,classified_key,activity DESC,
            CASE WHEN source_id ~ '^[0-9]+$' THEN source_id::numeric END DESC,source_id DESC
        ), consultation_base AS MATERIALIZED (
          SELECT g.job_key,g.classified_key,g.is_current,g.batch_match,
            coalesce(t.payload,'{}'::jsonb)||CASE WHEN e.payload->>'origin'='ReactActive' AND n.payload IS NOT NULL
              AND e.payload->>'inDate' IS NOT NULL AND (n.payload->>'inDate') IS DISTINCT FROM (e.payload->>'inDate')
              THEN e.payload
              ELSE coalesce(e.payload,'{}'::jsonb)||jsonb_strip_nulls(coalesce(n.payload,'{}'::jsonb)) END||
            jsonb_build_object('job',g.job_key,'executionId',CASE WHEN g.native_executions=1 AND NOT
              (coalesce(e.payload->>'origin'='ReactActive',false) AND e.payload->>'inDate' IS NOT NULL AND (n.payload->>'inDate') IS DISTINCT FROM (e.payload->>'inDate'))
              THEN n.payload->'executionId' ELSE 'null'::jsonb END,
              'consultationConflict',coalesce(e.payload->>'origin'='ReactActive',false) AND n.payload IS NOT NULL AND e.payload->>'inDate' IS NOT NULL
                AND (n.payload->>'inDate') IS DISTINCT FROM (e.payload->>'inDate'),
              'consultationSources',g.sources,'inCurrentPlanning',g.is_current,
              'digitizationState',CASE WHEN e.payload->>'origin'='ReactActive' AND e.payload->>'inDate' IS NOT NULL AND n.payload IS NOT NULL
                  AND (n.payload->>'inDate') IS DISTINCT FROM (e.payload->>'inDate') THEN e.payload->>'digitizationState'
                WHEN g.native_executions>1 AND g.native_digitized>0 AND g.native_digitized<g.native_executions THEN 'Información incompleta'
                WHEN g.native_executions>0 AND g.native_digitized=g.native_executions OR e.payload->>'digitizationState'='Digitado' THEN 'Digitado'
                WHEN n.payload->>'digitizationState'='Información incompleta' OR e.payload->>'digitizationState'='Información incompleta' THEN 'Información incompleta' ELSE 'Sin información' END,
              '_reported',g.archived OR coalesce((t.payload->>'_report')::boolean,(e.payload->>'_report')::boolean,false),
              '_priorityComplete',g.archived OR coalesce((t.payload->>'_reportComplete')::boolean,(e.payload->>'_reportComplete')::boolean,false),
              '_equipment',coalesce((t.payload->>'_equipment')::boolean,(e.payload->>'_equipment')::boolean),
              '_preparation',coalesce((t.payload->>'_preparation')::boolean,(e.payload->>'_preparation')::boolean),
              '_sampling',coalesce((t.payload->>'_sampling')::boolean,(e.payload->>'_sampling')::boolean),
              '_known',t.payload IS NOT NULL OR e.payload IS NOT NULL,
              'realizedOn',coalesce(nullif(t.payload->'_realizedOn','null'::jsonb),nullif(e.payload->'_realizedOn','null'::jsonb),
                CASE WHEN e.payload->>'origin'='ReactActive' AND e.payload->>'inDate' IS NOT NULL AND (n.payload->>'inDate') IS DISTINCT FROM (e.payload->>'inDate') THEN 'null'::jsonb ELSE n.payload->'testedOn' END),
              '_priority',t.payload->'_priority') AS payload
          FROM source_groups g LEFT JOIN native_rows n USING(job_key,classified_key)
          LEFT JOIN external_rows e USING(job_key,classified_key) LEFT JOIN tracking_rows t USING(job_key,classified_key)
        ), consultation_progress AS MATERIALIZED (
          SELECT *,count(*) FILTER(WHERE NOT (payload->>'_priorityComplete')::boolean) OVER(PARTITION BY job_key) AS pending_in_job,
            CASE WHEN (payload->>'_reported')::boolean THEN 'REPORTADO' WHEN (payload->>'_equipment')::boolean THEN 'EQUIPOS'
              WHEN (payload->>'_preparation')::boolean THEN 'PREPARACION' WHEN (payload->>'_sampling')::boolean THEN 'MUESTREO'
              WHEN (payload->>'_known')::boolean THEN 'PENDIENTE' ELSE 'Sin información' END AS progress
          FROM consultation_base
        ), consultation AS (
          SELECT p.job_key,p.classified_key,p.batch_match,
            p.payload||jsonb_build_object('progress',p.progress,
              'progressPercent',CASE p.progress WHEN 'REPORTADO' THEN 100 WHEN 'EQUIPOS' THEN 75 WHEN 'PREPARACION' THEN 50 WHEN 'MUESTREO' THEN 25 WHEN 'PENDIENTE' THEN 0 ELSE NULL END,
              'priority',CASE WHEN p.payload->>'_priority' IN ('CIERRE','VENCIDO') THEN p.payload->>'_priority'
                WHEN (p.payload->>'_known')::boolean AND NOT (p.payload->>'_reported')::boolean AND p.pending_in_job=1 THEN 'CIERRE'
                WHEN (p.payload->>'_known')::boolean AND NOT (p.payload->>'_reported')::boolean AND (p.payload->>'dueDate')::date<@today THEN 'VENCIDO' ELSE '' END,
              'onHold',coalesce(jc.on_hold,false),'jobLabel',jc.label,'holdReason',jc.hold_reason,'controlVersion',coalesce(jc.version,0)) AS payload
          FROM consultation_progress p LEFT JOIN planning.job_controls jc ON jc.job=p.job_key
        )
        """;
}
