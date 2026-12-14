using System.Globalization;
using System.Text;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    private static readonly IReadOnlyDictionary<string,string> ConsultationColumns=new Dictionary<string,string>(StringComparer.Ordinal)
    {
        ["Job"]="job",["WorkflowLabel"]="workflowLabel",["PlanningTest"]="equivalence",["OriginalTest"]="originalTest",["Equivalence"]="equivalence",["Laboratory"]="laboratory",
        ["InDate"]="inDate",["DueDate"]="dueDate",["Service"]="service",["Buyer"]="buyer",["Vendor"]="vendor",["Usd"]="usd",
        ["DigitizedAt"]="sourceTime",["TestedOn"]="testedOn",["DigitizationState"]="digitizationState",["DigitizedBy"]="digitizedBy",["Responsible"]="responsible",
        ["Observation"]="observation",["OnHold"]="onHold",["JobLabel"]="jobLabel",["NoProgram"]="noProgram",["Origin"]="origin",["ExecutionType"]="executionType",
        ["ExecutionId"]="executionId",["JobState"]="sampleStatus",["Progress"]="progress",["ProgressPercent"]="progressPercent",["Priority"]="priority",
        ["RealizedOn"]="realizedOn",["InCurrentPlanning"]="inCurrentPlanning",["ScheduleReviewState"]="scheduleReviewState",["ScheduleReviewedBy"]="scheduleReviewedBy",["ScheduleReviewedAt"]="scheduleReviewedAt"
    };
    private async Task<PlanningPage> ConsultationPage(PlanningQuery query,int maximum,CancellationToken ct)
    {
        if(query.SearchMode is not ("Contains" or "Exact" or "Prefix")||query.Scope is not ("History" or "Operational"))throw new PlanningValidationException("Alcance o modo de búsqueda inválido.");
        var search=(query.Search??"").Trim();var jobs=search.Split([';',',','\r','\n','\t'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(search.Length>20000||jobs.Length>500)throw new PlanningValidationException("Máximo 500 JOBs por búsqueda múltiple.");
        if(jobs.Length==1)search=jobs[0];
        if(query.From>query.Until||query.InFrom>query.InUntil)throw new PlanningValidationException("El inicio del rango no puede ser posterior al fin.");
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Central America Standard Time").DateTime);
        DateOnly? dueFrom=query.Scope=="Operational"&&search.Length==0?today.AddDays(-20):null;
        // Select complete JOBs before grouping so the operating window avoids processing the entire archive.
        // Keep all tests of each candidate JOB: stage and CIERRE depend on its complete set.
        var args=new List<(string,object?)>{("search",search),("multiple",jobs.Length>1),("jobs",jobs.Select(j=>j.ToUpperInvariant()).ToArray()),("mode",query.SearchMode),("today",today),("batch",query.BatchId),("dueWindow",dueFrom)};
        var where=new StringBuilder(" WHERE strpos(job_key,'-')=0 AND strpos(lower(job_key),'rev')=0 AND (@batch::uuid IS NULL OR batch_match)");
        where.Append(" AND ("+ConsultationJobPredicate("job_key",false)+" OR (payload->>'executionType'='Reanalysis:v1' AND "+ConsultationJobPredicate("'RE'||job_key",false)+"))");
        string Value(string name)=>name=="sampleStatus"?"coalesce(payload->>'sampleStatus',payload->>'officialJobStatus')":"payload->>'"+name+"'";
        void Contains(string name,string? value)
        {
            if(string.IsNullOrWhiteSpace(value))return;
            if(value.Length>2000||value.Any(char.IsControl))throw new PlanningValidationException("Filtro inválido.");
            var parameter="filter"+args.Count.ToString(CultureInfo.InvariantCulture);args.Add((parameter,value.Trim()));
            where.Append(CultureInfo.InvariantCulture,$" AND strpos(lower(coalesce({Value(name)},'')),lower(@{parameter}))>0");
        }
        void DateBound(string name,DateOnly? value,string comparison)
        {
            if(value is null)return;var parameter="filter"+args.Count.ToString(CultureInfo.InvariantCulture);args.Add((parameter,value));
            where.Append(CultureInfo.InvariantCulture,$" AND ({Value(name)})::date {comparison} @{parameter}::date");
        }
        void Flag(string name,bool? value)
        {
            if(value is null)return;var parameter="filter"+args.Count.ToString(CultureInfo.InvariantCulture);args.Add((parameter,value));
            where.Append(CultureInfo.InvariantCulture,$" AND coalesce(({Value(name)})::boolean,false)=@{parameter}");
        }
        if(query.Scope=="Operational"&&query.State!="NoProgramar"&&query.Incident!="MissingEquivalence")
        {
            if(search.Length==0)where.Append(" AND (coalesce((payload->>'inCurrentPlanning')::boolean,false) OR coalesce((payload->>'_workflowManaged')::boolean,false))");
            where.Append(" AND NOT coalesce((payload->>'noProgram')::boolean,false) AND nullif(trim(payload->>'equivalence'),'') IS NOT NULL AND upper(trim(payload->>'equivalence'))<>'SIN EQUIVALENCIA'");
        }
        Contains("equivalence",query.Test);Contains("equivalence",query.Equivalence);Contains("laboratory",query.Laboratory);Contains("service",query.Service);Contains("buyer",query.Buyer);Contains("vendor",query.Vendor);Contains("jobLabel",query.Label);
        DateBound("dueDate",dueFrom,">=");DateBound("dueDate",query.From,">=");DateBound("dueDate",query.Until,"<=");DateBound("inDate",query.InFrom,">=");DateBound("inDate",query.InUntil,"<=");Flag("onHold",query.OnHold);
        if(query.Tagged is{} tagged)where.Append(tagged?" AND nullif(trim(payload->>'jobLabel'),'') IS NOT NULL":" AND nullif(trim(payload->>'jobLabel'),'') IS NULL");
        var complete="(payload->>'digitizationState'='Digitado')";
        var pending="(payload->>'progress' IN ('PENDIENTE','MUESTREO','PREPARACION','EQUIPOS') AND NOT coalesce((payload->>'onHold')::boolean,false) AND coalesce((payload->>'inCurrentPlanning')::boolean,true))";
        if(query.Overdue)where.Append(" AND "+pending+" AND (payload->>'dueDate')::date<=@today");
        where.Append(query.State switch{"Digitado"=>" AND "+complete,"Pending"=>" AND "+pending,"Unknown"=>" AND payload->>'digitizationState'='Sin información'","Partial"=>" AND payload->>'digitizationState'='Información incompleta'","NoProgramar"=>" AND (payload->>'noProgram')::boolean","Exceptions"=>" AND (payload->>'hasIncidents')::boolean",null or ""=>"",_=>throw new PlanningValidationException("Estado de consulta inválido.")});
        where.Append(query.Incident switch{"MissingTests"=>" AND payload->>'originalTest' IS NULL","MissingVendor"=>" AND nullif(trim(payload->>'vendor'),'') IS NULL","MissingEquivalence"=>" AND nullif(trim(payload->>'equivalence'),'') IS NULL",null or ""=>"",_=>throw new PlanningValidationException("Incidencia de consulta inválida.")});
        if(!string.IsNullOrWhiteSpace(query.ColumnFilters))
        {
            if(query.ColumnFilters.Length>12000)throw new PlanningValidationException("Demasiados filtros de columna.");
            Dictionary<string,string> filters;
            try{filters=JsonSerializer.Deserialize<Dictionary<string,string>>(query.ColumnFilters)??[];}catch(JsonException){throw new PlanningValidationException("Filtros de columna inválidos.");}
            if(filters.Count>32)throw new PlanningValidationException("Demasiados filtros de columna.");
            foreach(var (column,value) in filters)
            {
                if(!ConsultationColumns.TryGetValue(column,out var field))throw new PlanningValidationException("Columna de consulta inválida.");
                if(string.IsNullOrWhiteSpace(value))continue;
                if(column is "InDate" or "DueDate" or "TestedOn" or "RealizedOn")
                {
                    if(!DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))throw new PlanningValidationException("Fecha de filtro inválida.");
                    DateBound(field,day,"=");
                }
                else if(column is "OnHold" or "NoProgram" or "InCurrentPlanning")
                {if(!bool.TryParse(value,out var flag))throw new PlanningValidationException("Estado de filtro inválido.");Flag(field,flag);}
                else if(column=="Usd")
                {
                    if(!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount))throw new PlanningValidationException("USD debe ser un número con punto decimal.");
                    var parameter="filter"+args.Count.ToString(CultureInfo.InvariantCulture);args.Add((parameter,amount));where.Append(CultureInfo.InvariantCulture,$" AND (payload->>'usd')::numeric=@{parameter}::numeric");
                }
                else Contains(field,value);
            }
        }
        var size=Math.Clamp(query.PageSize,1,maximum);var page=Math.Clamp(query.Page,1,1000000);args.Add(("size",size));args.Add(("offset",(page-1)*size));
        var sortKey=query.Sort switch{"test"=>"equivalence","inDate"=>"inDate","dueDate"=>"dueDate","jobState"=>"sampleStatus","digitizedAt"=>"sourceTime","testedOn"=>"testedOn","state"=>"digitizationState","progress"=>"progressPercent","realizedOn"=>"realizedOn",_=>query.Sort};
        if(sortKey!="job"&&!ConsultationColumns.Values.Contains(sortKey,StringComparer.Ordinal))throw new PlanningValidationException("Orden de consulta inválido.");
        var sort="payload->>'"+sortKey+"'";if(sortKey is "usd" or "progressPercent")sort="("+sort+")::numeric";
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        var source=await ConsultationSources(c,tx,query.Sort.StartsWith("schedule",StringComparison.Ordinal)||query.ColumnFilters?.Contains("Schedule",StringComparison.Ordinal)==true,ct).ConfigureAwait(false);args.AddRange(source.Args);
        var sql=source.Sql+", filtered AS (SELECT * FROM consultation"+where+"), page AS (SELECT payload FROM filtered ORDER BY "+sort+(query.Descending?" DESC":" ASC")+" NULLS LAST,job_key,classified_key LIMIT @size OFFSET @offset) "+"""
            SELECT count(*)::int,count(DISTINCT job_key)::int,count(*) FILTER(WHERE payload->>'originalTest' IS NOT NULL)::int,
              count(*) FILTER(WHERE payload->>'digitizationState'='Digitado')::int,
              count(*) FILTER(WHERE payload->>'progress' IN ('PENDIENTE','MUESTREO','PREPARACION','EQUIPOS') AND NOT coalesce((payload->>'onHold')::boolean,false) AND coalesce((payload->>'inCurrentPlanning')::boolean,true))::int,
              count(*) FILTER(WHERE payload->>'digitizationState'='Sin información')::int,
              count(*) FILTER(WHERE payload->>'progress' IN ('PENDIENTE','MUESTREO','PREPARACION','EQUIPOS') AND NOT coalesce((payload->>'onHold')::boolean,false) AND coalesce((payload->>'inCurrentPlanning')::boolean,true) AND (payload->>'dueDate')::date<=@today)::int,
              count(*) FILTER(WHERE (payload->>'onHold')::boolean)::int,count(DISTINCT job_key) FILTER(WHERE (payload->>'onHold')::boolean)::int,
              count(DISTINCT job_key) FILTER(WHERE nullif(trim(payload->>'jobLabel'),'') IS NOT NULL)::int,
              count(*) FILTER(WHERE payload->>'originalTest' IS NULL)::int,count(*) FILTER(WHERE payload->>'dueDate' IS NULL)::int,
              coalesce((SELECT jsonb_agg(payload) FROM page),'[]'::jsonb)::text FROM filtered
            """;
        int total;PlanningCounts counts;PlanningScopeInfo scope;IReadOnlyList<PlanningRow> rows;
        await using(var cmd=Command(c,tx,sql,args.ToArray()))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            await r.ReadAsync(ct).ConfigureAwait(false);total=r.GetInt32(0);counts=new(r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),total,r.GetInt32(6),r.GetInt32(7),r.GetInt32(8),r.GetInt32(9));
            scope=new(query.Scope,dueFrom,today,r.GetInt32(10),r.GetInt32(11),counts.Unknown,source.Notice+(search.Length>0?" Búsqueda de JOB sin recorte automático de 20 días; los rangos elegidos se conservan.":""));
            rows=Read<PlanningRow[]>(r.GetString(12));
        }
        // Review metadata belongs only to unambiguous native executions; it never supplies tracking progress.
        var enriched=rows.ToList();await EnrichScheduleReviews(c,tx,enriched,ct).ConfigureAwait(false);await EnrichWorkflows(c,tx,enriched,ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(enriched,total,page,size,counts,scope,"Jobs");
    }
}
