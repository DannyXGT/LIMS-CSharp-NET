using System.Data;
using System.Security.Cryptography;
using System.Text;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    // The source of a repeat stays in history; only its new execution is scheduled.
    private const string WorkflowEligibleSql="""
        NOT EXISTS(SELECT 1 FROM planning.execution_workflows wf WHERE
          (wf.execution_id=x.id AND (wf.state='Open' OR (wf.generated_execution_id IS NOT NULL AND wf.state='Resolved')))
          OR (wf.generated_execution_id=x.id AND wf.state='Cancelled'))
        """;
    private static async Task<bool> HasWorkflowSchema(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        await using var cmd=Command(c,tx,"SELECT to_regclass('planning.execution_workflows') IS NOT NULL AND to_regclass('planning.workflow_requests') IS NOT NULL");
        return (bool)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }
    private static async Task RequireWorkflows(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {
        if(!await HasWorkflowSchema(c,tx,ct).ConfigureAwait(false))throw new PlanningValidationException("Gestiones de pruebas requiere la actualización AddExecutionWorkflows de Planificación en el servidor.");
    }
    private static string WorkflowHash<T>(T request)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(request))));
    private static async Task<T?> WorkflowReplay<T>(NpgsqlConnection c,NpgsqlTransaction tx,Guid id,int actor,string hash,CancellationToken ct)where T:class
    {
        await using var cmd=Command(c,tx,"SELECT actor_id,hash,result::text FROM planning.workflow_requests WHERE id=@id",("id",id));
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if(!await r.ReadAsync(ct).ConfigureAwait(false))return null;
        if(r.GetInt32(0)!=actor||r.GetString(1)!=hash)throw new PlanningConflictException("La solicitud ya se usó con otros datos o con otro usuario.");
        return Read<T>(r.GetString(2));
    }
    private static Task SaveWorkflowRequest<T>(NpgsqlConnection c,NpgsqlTransaction tx,Guid id,int actor,string hash,T result,CancellationToken ct)=>
        Execute(c,tx,"INSERT INTO planning.workflow_requests(id,actor_id,hash,result) VALUES(@id,@actor,@hash,@result::jsonb)",ct,("id",id),("actor",actor),("hash",hash),("result",Serialize(result)));

    private static async Task<List<PlanningWorkflowTarget>> WorkflowTargets(NpgsqlConnection c,NpgsqlTransaction tx,Guid[] ids,string[] jobs,ReportCatalogue catalogue,CancellationToken ct)
    {
        var result=new List<PlanningWorkflowTarget>();
        await using var cmd=Command(c,tx,catalogue.Sql+"""
            SELECT x.id,x.version,e.job,coalesce(nullif(trim(x.equivalence),''),x.original_test),x.original_test,x.laboratory,
              x.digitized_at IS NOT NULL AND x.tested_on IS NOT NULL,
              x.no_program OR upper(coalesce(trim(x.laboratory),''))='NO PROGRAMAR',
              (SELECT kind FROM planning.execution_workflows w WHERE w.execution_id=x.id AND w.state='Open'),
            """+WorkflowEligibleSql+"""
              ,nullif(trim(x.equivalence),'') IS NOT NULL AND upper(trim(x.equivalence))<>'SIN EQUIVALENCIA',
              EXISTS(SELECT 1 FROM planning.execution_workflows parent WHERE parent.generated_execution_id=x.id AND parent.state='Open'),e.in_date,e.due_date
            FROM WORKFLOW_EXECUTIONS x JOIN planning.episodes e ON e.id=x.episode_id
            WHERE x.id=ANY(@ids) OR upper(trim(e.job))=ANY(@jobs) ORDER BY e.job,x.original_test,x.id LIMIT 501
            """.Replace("WORKFLOW_EXECUTIONS",catalogue.Sql.Length>0?"report_executions":"planning.executions",StringComparison.Ordinal),catalogue.Args.Concat(new(string,object?)[]{("ids",ids),("jobs",jobs)}).ToArray());
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while(await r.ReadAsync(ct).ConfigureAwait(false))result.Add(new(r.GetGuid(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),NullableString(r,5),r.GetBoolean(6),r.GetBoolean(7),
            NullableString(r,8)??(r.GetBoolean(9)?null:"Historical"),r.GetBoolean(10),r.GetBoolean(11),NullableDate(r,12),NullableDate(r,13)));
        return result;
    }
    public async Task<PlanningWorkflowPreview> PreviewWorkflowAsync(PlanningWorkflowSelection selection,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if(selection.ExecutionIds is null||selection.Jobs is null||selection.ExecutionIds.Count>500||selection.Jobs.Count>100||
            (selection.ExecutionIds.Count==0)==(selection.Jobs.Count==0)||selection.ExecutionIds.Any(id=>id==Guid.Empty)||selection.Jobs.Any(j=>string.IsNullOrWhiteSpace(j)||j.Length>200))
            throw new PlanningValidationException("Seleccione pruebas concretas o JOBs completos; máximo 500 pruebas y 100 JOBs.");
        var ids=selection.ExecutionIds.Distinct().ToArray();var jobs=selection.Jobs.Select(j=>j.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        await RequireWorkflows(c,tx,ct).ConfigureAwait(false);
        var catalogue=await ReadReportCatalogue(c,tx,ct).ConfigureAwait(false);
        var rows=await WorkflowTargets(c,tx,ids,jobs,catalogue,ct).ConfigureAwait(false);
        if(rows.Count>500)throw new PlanningValidationException("La selección supera 500 pruebas. Divídala en grupos más pequeños.");
        if(rows.Count==0||ids.Any(id=>rows.All(r=>r.ExecutionId!=id))||jobs.Any(j=>rows.All(r=>!r.Job.Equals(j,StringComparison.OrdinalIgnoreCase))))
            throw new PlanningConflictException("Hay pruebas o JOBs sin ejecuciones persistidas. Concilie sus identidades antes de gestionarlos.");
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(rows,catalogue.Revision(0));
    }

    public async Task<PlanningWorkflowSaved> CreateWorkflowAsync(PlanningWorkflowCreate request,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);var reason=Reason(request.Reason);
        if(request.RequestId==Guid.Empty||!PlanningWorkflowKinds.All.Contains(request.Kind,StringComparer.Ordinal)||request.Targets is null||request.Targets.Count is <1 or >500||request.Targets.Any(t=>t is null)||request.Targets.Select(t=>t.ExecutionId).Distinct().Count()!=request.Targets.Count)
            throw new PlanningValidationException("Seleccione un tipo de gestión y de 1 a 500 pruebas distintas.");
        var destination=string.IsNullOrWhiteSpace(request.Destination)?null:Required(request.Destination,200,"Destino");
        if(request.Kind=="Subcontract"&&destination is null)throw new PlanningValidationException("Indique el laboratorio o proveedor de subcontrato.");
        var hash=WorkflowHash(request);
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await RequireWorkflows(c,tx,ct).ConfigureAwait(false);await Revision(c,tx,true,ct).ConfigureAwait(false);
        if(await WorkflowReplay<PlanningWorkflowSaved>(c,tx,request.RequestId,actor,hash,ct).ConfigureAwait(false)is{} replay)return replay;
        if(request.Kind=="Reprocess")
        {
            await using var ready=Command(c,tx,"SELECT EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='planning.execution_workflows'::regclass AND conname='execution_workflows_generated_identity' AND convalidated)");
            if(await ready.ExecuteScalarAsync(ct).ConfigureAwait(false)is not true)
                throw new PlanningValidationException("Para enviar un reproceso con su propio check, actualice Planning con scripts/daily-programming/20261215_02_reprocess_execution.sql y la API. La solicitud no se ha guardado.");
        }
        var catalogue=await ReadReportCatalogue(c,tx,ct).ConfigureAwait(false);
        if(catalogue.Revision(0)!=request.Revision)throw new PlanningConflictException("El catálogo cambió desde la selección. Cierre esta ventana y vuelva a seleccionar las pruebas.");
        var targets=await WorkflowTargets(c,tx,request.Targets.Select(t=>t.ExecutionId).ToArray(),[],catalogue,ct).ConfigureAwait(false);
        var expected=request.Targets.ToDictionary(t=>t.ExecutionId);
        if(targets.Count!=expected.Count||targets.Any(t=>expected[t.ExecutionId] is{} old&&(old.Version!=t.Version||old.Job!=t.Job||old.OriginalTest!=t.OriginalTest||old.Test!=t.Test||old.Laboratory!=t.Laboratory||old.NoProgram!=t.NoProgram)))
            throw new PlanningConflictException("Alguna ejecución seleccionada cambió o ya no existe. Actualice la selección.");
        if(targets.Any(t=>t.ActiveKind is not null))throw new PlanningConflictException("Alguna prueba ya tiene una gestión abierta o fue sustituida por otra ejecución. Revise Gestiones de pruebas.");
        var repeats=PlanningWorkflowKinds.Repeats(request.Kind);
        if(repeats&&targets.Any(t=>t.RepeatInProgress))throw new PlanningConflictException("Finalice el seguimiento de la repetición actual antes de solicitar otra repetición de esa ejecución.");
        if(repeats&&targets.Any(t=>t.NoProgram||!t.Classified||string.IsNullOrWhiteSpace(t.Laboratory)))
            throw new PlanningValidationException("Revise equivalencia, laboratorio y NO PROGRAMAR antes de solicitar otra ejecución.");
        var cases=new List<Guid>();
        foreach(var target in targets)
        {
            var id=Guid.NewGuid();Guid? generated=repeats?Guid.NewGuid():null;Guid episode;
            await using(var cmd=Command(c,tx,"SELECT episode_id FROM planning.executions WHERE id=@id FOR UPDATE",("id",target.ExecutionId)))episode=(Guid)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            if(generated is{} child)
                await Execute(c,tx,"""
                    INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,no_program,origin,execution_type,responsible)
                    SELECT @id,episode_id,original_test,test_key,@equivalence,@laboratory,false,'Manual',@type,responsible
                    FROM planning.executions WHERE id=@parent
                    """,ct,("id",child),("type",request.Kind+":v1"),("parent",target.ExecutionId),("equivalence",target.Test),("laboratory",target.Laboratory)).ConfigureAwait(false);
            await Execute(c,tx,"""
                INSERT INTO planning.execution_workflows(id,kind,execution_id,generated_execution_id,reason,destination,created_by)
                VALUES(@id,@kind,@source,@generated::uuid,@reason,@destination,@actor)
                """,ct,("id",id),("kind",request.Kind),("source",target.ExecutionId),("generated",generated),("reason",reason),("destination",destination),("actor",actor)).ConfigureAwait(false);
            await Audit(c,tx,episode,"ExecutionWorkflowCreated",actor,reason,new{CaseId=id,request.Kind,SourceExecutionId=target.ExecutionId,GeneratedExecutionId=generated,Destination=destination},ct).ConfigureAwait(false);
            cases.Add(id);
        }
        var saved=new PlanningWorkflowSaved(cases,targets.Count,repeats?targets.Count:0);
        await SaveWorkflowRequest(c,tx,request.RequestId,actor,hash,saved,ct).ConfigureAwait(false);await Bump(c,tx,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return saved;
    }

    private const string WorkflowCaseColumns="""
        w.id,w.kind,w.state,e.id,w.execution_id,w.generated_execution_id,e.job,
        coalesce(nullif(trim(coalesce(g.equivalence,x.equivalence)),''),coalesce(g.original_test,x.original_test)),
        coalesce(g.original_test,x.original_test),coalesce(g.laboratory,x.laboratory),w.reason,w.destination,
        a.nombre,w.created_at,w.version,CASE WHEN w.generated_execution_id IS NULL THEN x.digitized_at IS NOT NULL AND x.tested_on IS NOT NULL ELSE g.digitized_at IS NOT NULL AND g.tested_on IS NOT NULL END,
        w.resolution,ra.nombre,w.resolved_at
        """;
    private const string WorkflowCaseFrom="""
        FROM planning.execution_workflows w JOIN planning.executions x ON x.id=w.execution_id JOIN planning.episodes e ON e.id=x.episode_id
        LEFT JOIN planning.executions g ON g.id=w.generated_execution_id JOIN planning.actors a ON a.id=w.created_by
        LEFT JOIN planning.actors ra ON ra.id=w.resolved_by
        """;
    private static PlanningWorkflowCase WorkflowCase(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetGuid(3),r.GetGuid(4),r.IsDBNull(5)?null:r.GetGuid(5),r.GetString(6),r.GetString(7),r.GetString(8),NullableString(r,9),r.GetString(10),NullableString(r,11),r.GetString(12),r.GetFieldValue<DateTimeOffset>(13),r.GetInt64(14),r.GetBoolean(15),NullableString(r,16),NullableString(r,17),r.IsDBNull(18)?null:r.GetFieldValue<DateTimeOffset>(18));
    private static async Task<PlanningWorkflowCase> ReadWorkflow(NpgsqlConnection c,NpgsqlTransaction tx,Guid id,CancellationToken ct)
    {
        await using var cmd=Command(c,tx,"SELECT "+WorkflowCaseColumns+" "+WorkflowCaseFrom+" WHERE w.id=@id",("id",id));await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("La gestión no existe.");return WorkflowCase(r);
    }
    public async Task<PlanningWorkflowPage> WorkflowsAsync(PlanningWorkflowQuery query,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if(query.Kind is not null&&!PlanningWorkflowKinds.All.Contains(query.Kind,StringComparer.Ordinal)||query.State is not ("Open" or "Resolved" or "Cancelled" or "All")||query.Search?.Length>500)
            throw new PlanningValidationException("Revise los filtros de Gestiones de pruebas.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);await RequireWorkflows(c,tx,ct).ConfigureAwait(false);
        var counts=new List<PlanningWorkflowCount>();
        await using(var cmd=Command(c,tx,"SELECT kind,count(*) FILTER(WHERE state='Open')::int,count(*) FILTER(WHERE state='Resolved')::int,count(*) FILTER(WHERE state='Cancelled')::int FROM planning.execution_workflows GROUP BY kind"))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))counts.Add(new(r.GetString(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3)));
        const string filter=" WHERE (@kind='' OR w.kind=@kind) AND (@state='All' OR w.state=@state) AND (@search='' OR strpos(lower(concat_ws(' ',e.job,CASE WHEN w.kind='Reanalysis' THEN 'RE'||e.job END,x.original_test,x.equivalence,x.laboratory,g.original_test,g.equivalence,g.laboratory,w.destination,w.reason)),lower(@search))>0)";
        var page=Math.Clamp(query.Page,1,1000000);var size=Math.Clamp(query.PageSize,1,100);var args=new(string,object?)[]{("kind",query.Kind??""),("state",query.State),("search",query.Search?.Trim()??""),("size",size),("skip",(page-1)*size)};
        int total;await using(var cmd=Command(c,tx,"SELECT count(*)::int "+WorkflowCaseFrom+filter,args))total=(int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        var rows=new List<PlanningWorkflowCase>();
        await using(var cmd=Command(c,tx,"SELECT "+WorkflowCaseColumns+" "+WorkflowCaseFrom+filter+" ORDER BY w.created_at DESC,w.id LIMIT @size OFFSET @skip",args))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))rows.Add(WorkflowCase(r));
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(rows,total,page,size,counts);
    }
    public async Task<PlanningWorkflowCase> DecideWorkflowAsync(Guid id,PlanningWorkflowDecision request,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);var reason=Reason(request.Reason);
        if(request.RequestId==Guid.Empty||request.State is not ("Resolved" or "Cancelled"))throw new PlanningValidationException("Seleccione finalizar o cancelar la gestión.");
        var hash=WorkflowHash(new{id,Request=request});
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await RequireWorkflows(c,tx,ct).ConfigureAwait(false);await Revision(c,tx,true,ct).ConfigureAwait(false);
        if(await WorkflowReplay<PlanningWorkflowCase>(c,tx,request.RequestId,actor,hash,ct).ConfigureAwait(false)is{} replay)return replay;
        var before=await ReadWorkflow(c,tx,id,ct).ConfigureAwait(false);
        if(before.State!="Open"||before.Version!=request.Version)throw new PlanningConflictException("La gestión cambió. Actualice la bandeja antes de continuar.");
        if(before.GeneratedExecutionId is{} generated)
        {
            bool hasCapture,complete,hasDescendants;
            await using(var cmd=Command(c,tx,"SELECT (digitized_at IS NOT NULL OR tested_on IS NOT NULL),digitized_at IS NOT NULL AND tested_on IS NOT NULL,EXISTS(SELECT 1 FROM planning.execution_workflows w WHERE w.execution_id=x.id) FROM planning.executions x WHERE id=@id FOR UPDATE",("id",generated)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false)){await r.ReadAsync(ct).ConfigureAwait(false);hasCapture=r.GetBoolean(0);complete=r.GetBoolean(1);hasDescendants=r.GetBoolean(2);}
            if(request.State=="Resolved"&&!complete)throw new PlanningValidationException("La nueva ejecución necesita su propio check de Report List antes de finalizar la repetición.");
            if(request.State=="Cancelled"&&(hasCapture||hasDescendants))throw new PlanningValidationException("La nueva ejecución ya tiene digitación o gestiones posteriores. Conserve su historial; no puede cancelar esta solicitud.");
        }
        await Execute(c,tx,"UPDATE planning.execution_workflows SET state=@state,resolution=@reason,resolved_by=@actor,resolved_at=clock_timestamp(),version=version+1 WHERE id=@id",ct,("state",request.State),("reason",reason),("actor",actor),("id",id)).ConfigureAwait(false);
        await Audit(c,tx,before.EpisodeId,"ExecutionWorkflowDecided",actor,reason,new{CaseId=id,Before=before.State,After=request.State,before.ExecutionId,before.GeneratedExecutionId},ct).ConfigureAwait(false);
        var saved=await ReadWorkflow(c,tx,id,ct).ConfigureAwait(false);await SaveWorkflowRequest(c,tx,request.RequestId,actor,hash,saved,ct).ConfigureAwait(false);await Bump(c,tx,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return saved;
    }

    private static async Task EnsureWorkflowEligible(NpgsqlConnection c,NpgsqlTransaction tx,Guid id,CancellationToken ct)
    {
        if(!await HasWorkflowSchema(c,tx,ct).ConfigureAwait(false))return;
        await using var cmd=Command(c,tx,"SELECT "+WorkflowEligibleSql+" FROM planning.executions x WHERE x.id=@id",("id",id));
        if(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)is not true)throw new PlanningConflictException("Esta ejecución está fuera de programación por una gestión de pruebas. Actualice la bandeja y use la ejecución vigente.");
    }
    private static async Task EnrichWorkflows(NpgsqlConnection c,NpgsqlTransaction tx,List<PlanningRow> rows,CancellationToken ct)
    {
        if(rows.Count==0||!await HasWorkflowSchema(c,tx,ct).ConfigureAwait(false))return;
        var states=new Dictionary<Guid,(string Kind,string Label,bool Eligible)>();
        var ids=rows.SelectMany(row=>row.ConsultationSources?.Where(s=>s.ExecutionId is not null).Select(s=>s.ExecutionId!.Value)??(row.ExecutionId is{} id?[id]:Array.Empty<Guid>())).Distinct().ToArray();
        if(ids.Length==0)return;
        await using(var cmd=Command(c,tx,"""
            SELECT x.id,w.kind,w.state,w.generated_execution_id=x.id,
            """+WorkflowEligibleSql+"""
            FROM planning.executions x JOIN planning.execution_workflows w ON w.execution_id=x.id OR w.generated_execution_id=x.id
            WHERE x.id=ANY(@ids) ORDER BY w.created_at,w.id
            """,("ids",ids)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var state=r.GetString(2);if(state=="Cancelled"&&!r.GetBoolean(3))continue;
            states[r.GetGuid(0)]=(r.GetString(1),PlanningWorkflowKinds.Label(r.GetString(1))+" · "+PlanningWorkflowKinds.StateLabel(state),r.GetBoolean(4));
        }
        for(var i=0;i<rows.Count;i++)
        {
            var row=rows[i];var keys=(row.ConsultationSources?.Where(s=>s.ExecutionId is not null).Select(s=>s.ExecutionId!.Value)??(row.ExecutionId is{} id?[id]:Array.Empty<Guid>())).Distinct().ToArray();
            var matches=keys.Where(states.ContainsKey).Select(id=>states[id]).ToArray();if(matches.Length==0)continue;
            var labels=string.Join(" / ",matches.Select(m=>m.Label).Distinct(StringComparer.Ordinal));
            if(keys.Length>1)labels+=$" ({matches.Length}/{keys.Length} ejecuciones)";
            rows[i]=row with{WorkflowKind=matches.Select(m=>m.Kind).Distinct(StringComparer.Ordinal).Count()==1?matches[0].Kind:"Multiple",WorkflowLabel=labels,
                InCurrentPlanning=keys.Any(id=>!states.TryGetValue(id,out var s)||s.Eligible)?row.InCurrentPlanning:false};
        }
    }
}
