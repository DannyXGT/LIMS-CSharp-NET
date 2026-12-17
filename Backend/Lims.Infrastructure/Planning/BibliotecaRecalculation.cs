using System.Data;
using System.Globalization;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresBiblioteca
{
    public async Task<IReadOnlyList<BibliotecaResolution>> JobSnapshotsAsync(string job,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);var items=new List<BibliotecaResolution>();
        await using var cmd=Cmd(c,null,"SELECT DISTINCT ON(s.execution_id) s.data::text,s.execution_id,s.id FROM biblioteca.snapshots s JOIN planning.executions x ON x.id=s.execution_id JOIN planning.episodes e ON e.id=x.episode_id WHERE e.job=@job ORDER BY s.execution_id,s.id DESC",("job",BibliotecaEngine.Key(job)));
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await r.ReadAsync(ct).ConfigureAwait(false))items.Add(Decode<BibliotecaResolution>(r.GetString(0)));return items;
    }
    public async Task<BibliotecaMassPreview> RecalculateOpenAsync(BibliotecaMassRequest request,int actor,CancellationToken ct,Guid? only=null)
    {
        ArgumentNullException.ThrowIfNull(request);Reason(request.Reason);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        await Run(c,tx,"SELECT value FROM planning.revision WHERE singleton FOR UPDATE; SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);if(!await Enabled(c,tx,ct).ConfigureAwait(false))throw new PlanningValidationException("Active Biblioteca antes de actualizar los JOB abiertos.");
        var data=await Load(c,tx,ct).ConfigureAwait(false);var native=new List<(Guid Id,long Version,string Job,string Original,string? Eq,string? Lab,bool No,string Fields,string? Buyer,string? Vendor,bool Closed)>();
        var fields="(SELECT s.fields::text FROM planning.source_rows s JOIN planning.batches b ON b.id=s.batch_id WHERE s.execution_id=x.id ORDER BY b.applied_at DESC NULLS LAST,b.created_at DESC,s.row_number LIMIT 1)";
        await using(var cmd=Cmd(c,tx,"SELECT to_regclass('planning.execution_workflows') IS NOT NULL"))if(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)
            fields+=",(SELECT s.fields::text FROM planning.execution_workflows w JOIN planning.source_rows s ON s.execution_id=w.execution_id JOIN planning.batches b ON b.id=s.batch_id WHERE w.generated_execution_id=x.id ORDER BY b.applied_at DESC NULLS LAST,b.created_at DESC,s.row_number LIMIT 1)";
        await using(var cmd=Cmd(c,tx,$$"""
            SELECT x.id,x.version,e.job,x.original_test,x.equivalence,x.laboratory,x.no_program,
              coalesce({{fields}},'{}'),e.buyer,e.vendor,e.official_fields::text
            FROM planning.executions x JOIN planning.episodes e ON e.id=x.episode_id WHERE (@all OR x.id=@id::uuid) ORDER BY x.id FOR UPDATE OF x,e
            """,("all",only is null),("id",only?.ToString("D",CultureInfo.InvariantCulture))))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))native.Add((r.GetGuid(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.GetBoolean(6),r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetString(9),PlanningImportRules.IsClosed(Decode<PlanningOfficialState>(r.GetString(10)))));
        var differences=new List<BibliotecaDifference>();var resolutions=new Dictionary<Guid,BibliotecaResolution>();var unmatched=0;var closed=0;
        var closedJobs=native.Where(n=>n.Closed).Select(n=>n.Job).ToHashSet(StringComparer.Ordinal);
        var closedExecutions=native.Where(n=>n.Closed).Select(n=>n.Id).ToHashSet();
        foreach(var item in native)
        {
            if(item.Closed){closed++;continue;}
            var context=BibliotecaFiles.Request(item.Job,item.Id.ToString("D",CultureInfo.InvariantCulture),item.Original,item.Fields,item.Buyer,item.Vendor);
            var after=data.Resolve(context);resolutions.Add(item.Id,after);var entry=after.ResolvedPlanning;
            var classified=BibliotecaEngine.Operative(entry);if(!classified)unmatched++;
            BibliotecaResolution? before;await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.snapshots WHERE execution_id=@id ORDER BY id DESC LIMIT 1",("id",item.Id)))
            {var json=(string?)await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);before=json is null?new(context,new("previous",item.Original,item.Eq??"",item.Lab??"",0,"CLASIFICACION_PREVIA","HISTORICO","{}"),[],[],"SIN_EVIDENCIA","previous",[]):Decode<BibliotecaResolution>(json);}
            if(item.Eq==(classified?entry!.PlanningName:null)&&item.Lab==(classified?entry!.Laboratory:null)&&item.No==(classified&&entry!.Laboratory=="NO PROGRAMAR")&&before.VersionSnapshot==after.VersionSnapshot)continue;
            var hash=BibliotecaEngine.Hash(Encode(new{item.Id,item.Version,Current=new{item.Eq,item.Lab,item.No},before,after}));differences.Add(new(item.Id,item.Version,before,after,hash,false,item.Eq,item.Lab,item.No));
        }
        var legacy=new List<BibliotecaLegacyDifference>();
        if(only is null)
        {
            bool hasReact;await using(var cmd=Cmd(c,tx,"SELECT to_regclass('public.planificacion_activa') IS NOT NULL"))hasReact=await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
            if(hasReact)
            {
                await Run(c,tx,"LOCK TABLE public.planificacion_activa IN SHARE ROW EXCLUSIVE MODE",ct).ConfigureAwait(false);
                var rows=new List<(long Id,string Json)>();await using(var cmd=Cmd(c,tx,"SELECT id,to_jsonb(s)::text FROM public.planificacion_activa s ORDER BY id FOR UPDATE"))
                await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))rows.Add((Convert.ToInt64(r.GetValue(0),CultureInfo.InvariantCulture),r.GetString(1)));
                var links=new Dictionary<long,List<Guid>>();bool hasLinks;await using(var cmd=Cmd(c,tx,"SELECT to_regclass('planning.react_execution_links') IS NOT NULL"))hasLinks=await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
                if(hasLinks){await using var cmd=Cmd(c,tx,"SELECT l.react_row_id,l.execution_id FROM planning.react_execution_links l JOIN public.planificacion_activa a ON a.id=l.react_row_id");await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await r.ReadAsync(ct).ConfigureAwait(false)){var id=r.GetInt64(0);if(!links.TryGetValue(id,out var owners))links.Add(id,owners=[]);owners.Add(r.GetGuid(1));}}
                foreach(var row in rows)
                {
                    using var document=JsonDocument.Parse(row.Json);var j=document.RootElement;
                    string Field(params string[] keys)=>keys.Select(k=>j.TryGetProperty(k,out var v)&&v.ValueKind!=JsonValueKind.Null?v.ToString():null).FirstOrDefault(v=>!string.IsNullOrWhiteSpace(v))??"";
                    var job=Field("jobs","report_no");var original=Field("test_name_tecnico");
                    var official=BibliotecaEngine.Key(Field("sample_status","job_status","status_tips"));
                    if((links.GetValueOrDefault(row.Id)??[]).Any(closedExecutions.Contains)){closed++;continue;}
                    var owned=(links.GetValueOrDefault(row.Id)??[]).Where(resolutions.ContainsKey).Select(id=>resolutions[id]).OrderBy(r=>r.Request.LineId,StringComparer.Ordinal).ToArray();
                    if(owned.Length==0&&closedJobs.Contains(job)||Field("close_date","fecha_cierre").Length>0||official.Contains("REPORT CLOSED",StringComparison.Ordinal)||official.Contains("INVOICE GENERATED",StringComparison.Ordinal)){closed++;continue;}
                    var after=data.Resolve(new(job,"React:"+row.Id.ToString(CultureInfo.InvariantCulture),original,Field("test_method","metodo"),Field("buyer_name","buyer"),Field("vendor"),Field("matrix","matriz")));
                    if(owned.Length>0)
                    {
                        if(owned.Select(r=>(r.ResolvedPlanning?.PlanningName,r.ResolvedPlanning?.Laboratory)).Distinct().Count()==1)after=owned.FirstOrDefault(r=>BibliotecaEngine.Key(r.Request.TestName)==BibliotecaEngine.Key(original))??owned[0];
                        else after=after with{ResolvedPlanning=null,DecisionStatus="CONFLICTO",Warnings=["La proyección reúne ejecuciones con clasificaciones distintas; se conservan sus UUID separados."]};
                    }
                    var e=after.ResolvedPlanning;var classified=BibliotecaEngine.Operative(e);if(!classified)unmatched++;
                    if(Field("nombre_prueba_plan")== (classified?e!.PlanningName:"")&&Field("lab","laboratorio")== (classified?e!.Laboratory:""))continue;
                    legacy.Add(new(row.Id,job,original,row.Json,after));
                }
            }
        }
        var token=BibliotecaEngine.Hash(Encode(new{data.Version,differences,legacy}));
        if(request.Apply)
        {
            if(request.PreviewHash!=token)throw new PlanningConflictException("Cambió el catálogo o algún JOB. Revise nuevamente las diferencias.");
            foreach(var difference in differences)
            {
                var entry=difference.After.ResolvedPlanning;var classified=BibliotecaEngine.Operative(entry);
                await Run(c,tx,"UPDATE planning.executions SET equivalence=@eq,laboratory=@lab,no_program=@no,version=version+1 WHERE id=@id; INSERT INTO biblioteca.snapshots(execution_id,data,actor,reason) VALUES(@id,@data::jsonb,@a,@why)",ct,
                    ("id",difference.ExecutionId),("eq",classified?entry!.PlanningName:null),("lab",classified?entry!.Laboratory:null),("no",classified&&entry!.Laboratory=="NO PROGRAMAR"),("data",Encode(difference.After)),("a",actor),("why",request.Reason)).ConfigureAwait(false);
                await Event(c,tx,actor,"OpenJobReclassified",request.Reason,new{difference.ExecutionId,difference.BeforePlanningName,difference.BeforeLaboratory,difference.BeforeNoProgram,SavedResolution=difference.Before},new{difference.ExecutionId,Resolution=difference.After},ct).ConfigureAwait(false);
                await Run(c,tx,"INSERT INTO planning.history(id,episode_id,action,actor_id,reason,details) SELECT @event,x.episode_id,'BibliotecaReclassified',@a,@why,@data::jsonb FROM planning.executions x WHERE x.id=@id",ct,
                    ("event",Guid.NewGuid()),("a",actor),("why",request.Reason),("data",Encode(new{difference.ExecutionId,difference.BeforePlanningName,difference.BeforeLaboratory,difference.BeforeNoProgram,Before=difference.Before,After=difference.After})),("id",difference.ExecutionId)).ConfigureAwait(false);
            }
            // Free changed projection keys first, so label swaps and many technical names
            // converging on one planning name do not violate the legacy unique key.
            foreach(var difference in legacy)await Run(c,tx,"UPDATE public.planificacion_activa SET job_prueba=@key WHERE id=@id",ct,("key","biblioteca:"+token+":"+difference.Id.ToString(CultureInfo.InvariantCulture)),("id",difference.Id)).ConfigureAwait(false);
            foreach(var difference in legacy)
            {
                var entry=difference.After.ResolvedPlanning;var classified=BibliotecaEngine.Operative(entry);
                await Run(c,tx,"UPDATE public.planificacion_activa SET nombre_prueba_plan=@eq,prueba=@eq,lab=@lab,laboratorio=@lab,job_prueba=CASE WHEN EXISTS(SELECT 1 FROM public.planificacion_activa t WHERE t.job_prueba=@key AND t.id<>@id) THEN @key||' #source='||@id::text ELSE @key END WHERE id=@id; INSERT INTO biblioteca.legacy_snapshots(source_id,before_data,after_data,actor,reason) VALUES(@id,@before::jsonb,@after::jsonb,@a,@why)",ct,
                    ("id",difference.Id),("eq",classified?entry!.PlanningName:null),("lab",classified?entry!.Laboratory:null),("key",difference.Job+" - "+(classified?entry!.PlanningName:difference.TestName)+ (classified?"":" #review="+difference.Id.ToString(CultureInfo.InvariantCulture))),("before",difference.BeforeJson),("after",Encode(difference.After)),("a",actor),("why",request.Reason)).ConfigureAwait(false);
            }
            await PostgresPlanningStore.ReprojectBiblioteca(c,tx,differences.Select(d=>d.ExecutionId).ToArray(),actor,ct).ConfigureAwait(false);
            await Run(c,tx,"UPDATE planning.revision SET value=value+1 WHERE singleton",ct).ConfigureAwait(false);
            await Event(c,tx,actor,"OpenJobsMassUpdate",request.Reason,null,new{token,native=differences.Count,legacy=legacy.Count,unmatched,closed},ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(token,differences.Count+legacy.Count,unmatched,closed,differences.Select(d=>d with{Applied=request.Apply}).ToArray(),request.Apply,legacy);
    }
    public async Task PublishClassificationRuleAsync(BibliotecaClassificationRule rule,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);Reason(rule.Reason);if(string.IsNullOrWhiteSpace(rule.TestName)||string.IsNullOrWhiteSpace(rule.PlanningName)||string.IsNullOrWhiteSpace(rule.Laboratory))throw new PlanningValidationException("Regla incompleta.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        await Run(c,tx,"INSERT INTO biblioteca.classification_rules(data,actor) VALUES(@data::jsonb,@a)",ct,("data",Encode(rule)),("a",actor)).ConfigureAwait(false);await Event(c,tx,actor,"ContextRulePublished",rule.Reason,null,rule,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
