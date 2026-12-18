using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Planning;
using Npgsql;
using NpgsqlTypes;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore(PlanningDatabase database,PhysicalOptions options,IPhysicalDocumentRenderer renderer)
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static string Encode(object? value)=>JsonSerializer.Serialize(value,Json);
    private static T Decode<T>(string value)=>JsonSerializer.Deserialize<T>(value,Json)??throw new PlanningValidationException("Datos físicos incompletos.");
    private static NpgsqlCommand Cmd(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,params (string Key,object? Value)[] args)
    {
        var cmd=new NpgsqlCommand(sql,c,tx);
        foreach(var (key,value) in args){var parameter=new NpgsqlParameter(key,value??DBNull.Value);if(value is null)parameter.NpgsqlDbType=NpgsqlDbType.Text;cmd.Parameters.Add(parameter);}
        return cmd;
    }
    private static async Task Exec(NpgsqlConnection c,NpgsqlTransaction tx,string sql,CancellationToken ct,params (string,object?)[] args)
    {await using var cmd=Cmd(c,tx,sql,args);await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);}
    private static async Task<object?> Scalar(NpgsqlConnection c,NpgsqlTransaction tx,string sql,CancellationToken ct,params (string,object?)[] args)
    {await using var cmd=Cmd(c,tx,sql,args);return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);}
    private static string? Text(NpgsqlDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);
    private static DateOnly? Date(NpgsqlDataReader r,int i)=>r.IsDBNull(i)?null:r.GetFieldValue<DateOnly>(i);
    private static string Fingerprint(object value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Encode(value))));
    private async Task<T> Mutate<T>(Guid request,int actor,object input,Func<NpgsqlConnection,NpgsqlTransaction,Task<T>> operation,CancellationToken ct)
    {
        if(request==Guid.Empty)throw new PlanningValidationException("La operación requiere identidad de solicitud.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await RequireTracking(c,tx,ct).ConfigureAwait(false);
        await Scalar(c,tx,"SELECT pg_advisory_xact_lock(hashtextextended(@id,31))",ct,("id",request.ToString())).ConfigureAwait(false);
        var fingerprint=Fingerprint(input);
        await using(var read=Cmd(c,tx,"SELECT actor_id,fingerprint,response::text FROM planning.physical_requests WHERE id=@id",("id",request)))
        await using(var r=await read.ExecuteReaderAsync(ct).ConfigureAwait(false))
        if(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            if(r.GetInt32(0)!=actor||r.GetString(1)!=fingerprint)throw new PlanningConflictException("La solicitud ya se utilizó con otra operación.");
            return Decode<T>(r.GetString(2));
        }
        var result=await operation(c,tx).ConfigureAwait(false);
        await Exec(c,tx,"INSERT INTO planning.physical_requests VALUES(@id,@actor,@hash,@response::jsonb)",ct,("id",request),("actor",actor),("hash",fingerprint),("response",Encode(result))).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);return result;
    }
    private static Task Event(NpgsqlConnection c,NpgsqlTransaction tx,Guid? run,string action,int actor,string station,string reason,object before,object after,CancellationToken ct)=>
        Exec(c,tx,"INSERT INTO planning.physical_events(id,run_id,action,actor_id,station,reason,before_value,after_value) VALUES(@id,@run::uuid,@action,@actor,@station,@reason,@before::jsonb,@after::jsonb)",ct,
            ("id",Guid.NewGuid()),("run",run),("action",action),("actor",actor),("station",station),("reason",reason),("before",Encode(before)),("after",Encode(after)));
    private static string Reason(string? reason)=>!string.IsNullOrWhiteSpace(reason)&&reason.Trim().Length is >=3 and <=2000?reason.Trim():throw new PlanningValidationException("Indique un motivo de 3 a 2000 caracteres.");
    public async Task<PhysicalPage> QueryAsync(PhysicalQuery query,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        var availability=await Availability(c,tx,ct).ConfigureAwait(false);
        var result=await Query(c,tx,query,ct,availability:availability).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return result;
    }
    private static async Task<PhysicalPage> Query(NpgsqlConnection c,NpgsqlTransaction tx,PhysicalQuery q,CancellationToken ct,string? exactJob=null,PhysicalAvailability? availability=null)
    {
        if(q.Search?.Length>200||q.Test?.Length>200||q.Customer?.Length>200||q.Priority?.Length>200||q.Page<1||q.Page>1000000||q.PageSize<1||q.PageSize>500)throw new PlanningValidationException("Consulta fuera de límites (máximo 500 registros por página).");
        if(q.Tab is not null&&q.Tab!="General"&&q.Tab!="Unconfigured"&&!PhysicalStations.All.Contains(q.Tab,StringComparer.Ordinal))throw new PlanningValidationException("Pestaña inválida.");
        if(q.PendingStation is not null&&!PhysicalStations.All.Contains(q.PendingStation,StringComparer.Ordinal))throw new PlanningValidationException("Estación inválida.");
        var source=await PostgresPlanningStore.PhysicalSource(c,tx,ct).ConfigureAwait(false);
        var from="""
            FROM planning.episodes e JOIN EXECUTIONS x ON x.episode_id=e.id SOURCEJOIN
            LEFT JOIN planning.job_controls jc ON jc.job=upper(trim(e.job))
            LEFT JOIN LATERAL(SELECT * FROM planning.physical_runs rr WHERE rr.execution_id=x.id ORDER BY number DESC LIMIT 1) r ON true
            LEFT JOIN LATERAL(SELECT route FROM planning.physical_routes pr WHERE pr.test=upper(trim(coalesce(x.equivalence,x.original_test))) AND pr.method='' ORDER BY revision DESC LIMIT 1) rt ON true
            WHERE upper(trim(x.laboratory))='PHYSICAL'
            AND (@id::uuid IS NULL OR x.id=@id::uuid) AND (@job::text IS NULL OR upper(trim(e.job))=@job::text)
            """.Replace("EXECUTIONS",source.Executions,StringComparison.Ordinal).Replace("SOURCEJOIN",source.Join,StringComparison.Ordinal)
            .Replace("[CUSTOMER]",source.Customer,StringComparison.Ordinal).Replace("[PRIORITY]",source.Priority,StringComparison.Ordinal).Replace("[SCHEDULE]",source.Schedule,StringComparison.Ordinal);
        if(availability is {TrackingReady:false})
        {
            from=from.Replace("LEFT JOIN LATERAL(SELECT * FROM planning.physical_runs rr WHERE rr.execution_id=x.id ORDER BY number DESC LIMIT 1) r ON true",
                "LEFT JOIN (SELECT NULL::uuid id,0::int number,0::bigint version,NULL::jsonb states,NULL::jsonb route) r ON true",StringComparison.Ordinal)
                .Replace("LEFT JOIN LATERAL(SELECT route FROM planning.physical_routes pr WHERE pr.test=upper(trim(coalesce(x.equivalence,x.original_test))) AND pr.method='' ORDER BY revision DESC LIMIT 1) rt ON true",
                "LEFT JOIN (SELECT NULL::jsonb route) rt ON true",StringComparison.Ordinal);
        }
        if(!q.IncludeInactive)from+=" AND ("+source.Active+")";
        var matches="""
            (@search='' OR strpos(lower(CASE WHEN x.execution_type='Reanalysis:v1' THEN 'RE'||e.job ELSE e.job END||' '||coalesce(x.equivalence,x.original_test)||' '||coalesce(e.buyer,'')||' '||coalesce(e.vendor,'')||' '||coalesce([CUSTOMER],'')||' '||coalesce([PRIORITY],'')||' '||coalesce([SCHEDULE],'')),lower(@search))>0)
            AND (@test='' OR strpos(lower(coalesce(x.equivalence,x.original_test)),lower(@test))>0)
            AND (@customer='' OR strpos(lower(coalesce([CUSTOMER],'')),lower(@customer))>0)
            AND (@priority='' OR strpos(lower(coalesce([PRIORITY],'')),lower(@priority))>0)
            """.Replace("[CUSTOMER]",source.Customer,StringComparison.Ordinal).Replace("[PRIORITY]",source.Priority,StringComparison.Ordinal).Replace("[SCHEDULE]",source.Schedule,StringComparison.Ordinal);
        if(q.PendingStation is not null)matches+=" AND (r.states->>@pending IN ('Pending','Partial') OR (r.id IS NULL AND rt.route->'order' ? @pending))";
        var tabs=PhysicalStations.All.Append("Unconfigured").ToArray();
        var flags=PhysicalStations.All.Select(s=>TabPredicate(s)).Append(availability is {TrackingReady:false}?"false":"coalesce(jsonb_array_length(coalesce(r.route,rt.route)->'order'),0)=0");
        var member=q.Tab is null or "General"?"true":"coalesce(stage"+Array.IndexOf(tabs,q.Tab)+",false)";
        var eligible="matches AND "+member;
        var args=source.Args.Concat(new (string,object?)[]{("id",q.ExecutionId),("job",exactJob),("search",q.Search?.Trim()??""),("test",q.Test?.Trim()??""),("customer",q.Customer?.Trim()??""),("priority",q.Priority?.Trim()??""),("pending",q.PendingStation??""),("limit",q.PageSize),("offset",(q.Page-1)*q.PageSize)}).ToArray();
        var projection="""
            SELECT x.id,e.id,e.job,coalesce(x.equivalence,x.original_test),e.buyer,e.vendor,e.service,e.in_date,e.due_date,
            coalesce(e.official_fields->>'sampleStatus',e.official_fields->>'jobStatus'),(ACTIVE),coalesce(jc.on_hold,false),
            SCHEDULE,r.id,coalesce(r.number,0),coalesce(r.version,0),r.states::text,rt.route::text,PRIORITY,CUSTOMER,coalesce(r.route,rt.route)::text,x.execution_type
            """.Replace("ACTIVE",source.Active,StringComparison.Ordinal).Replace("SCHEDULE",source.Schedule,StringComparison.Ordinal).Replace("PRIORITY",source.Priority,StringComparison.Ordinal).Replace("CUSTOMER",source.Customer,StringComparison.Ordinal);
        var prefix=source.Prefix.Length==0?"WITH ":source.Prefix+", ";
        var sql=prefix+"physical_source(execution_id,episode_id,job,test,buyer,vendor,service,in_date,due_date,admin,active,on_hold,schedule,run_id,number,version,states,configured_route,priority,customer,route,execution_type,matches,stage0,stage1,stage2,stage3,stage4) AS MATERIALIZED ("+
            projection+", ("+matches+"), "+string.Join(",",flags)+" "+from+"), totals AS (SELECT count(*) FILTER(WHERE "+eligible+")::int AS total,count(*)::int AS general,"+
            string.Join(",",tabs.Select((_,i)=>"count(*) FILTER(WHERE stage"+i+")::int AS count"+i))+" FROM physical_source) "+
            "SELECT p.*,totals.* FROM totals LEFT JOIN LATERAL (SELECT * FROM physical_source WHERE "+eligible+
            " ORDER BY upper(trim(job)),execution_id LIMIT @limit OFFSET @offset) p ON true ORDER BY upper(trim(p.job)),p.execution_id";
        Dictionary<string,int>? counts=null;var total=0;
        var items=new List<PhysicalRow>();
        await using(var cmd=Cmd(c,tx,sql,args))
        await using(var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
        while(await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            total=reader.GetInt32(28);
            if(availability is not null&&counts is null){counts=new(StringComparer.Ordinal){{"General",reader.GetInt32(29)}};for(var i=0;i<tabs.Length;i++)counts.Add(tabs[i],availability.TrackingReady?reader.GetInt32(30+i):0);}
            if(reader.IsDBNull(0))continue;
            var states=availability is {TrackingReady:false}?PhysicalStations.All.ToDictionary(s=>s,_=>"Unavailable"):Text(reader,16) is {} saved?Decode<Dictionary<string,string>>(saved):Text(reader,17) is {} route?PhysicalRules.Initial(Decode<PhysicalRoute>(route)):PhysicalStations.All.ToDictionary(s=>s,_=>"Unconfigured");
            items.Add(new(reader.GetGuid(0),reader.GetGuid(1),reader.GetString(2),reader.GetString(3),Text(reader,4),Text(reader,5),Text(reader,6),Date(reader,7),Date(reader,8),Text(reader,9),reader.GetBoolean(10),reader.GetBoolean(11),Text(reader,12),Text(reader,18),reader.IsDBNull(13)?null:reader.GetGuid(13),reader.GetInt32(14),reader.GetInt64(15),states,Text(reader,19),Text(reader,20) is {} definition?Decode<PhysicalRoute>(definition).Order:[]){ExecutionType=Text(reader,21)});
        }
        }
        if(availability is not {TrackingReady:false})await ReadStamps(c,tx,items,ct).ConfigureAwait(false);
        return new(items,total,q.Page,q.PageSize,availability,counts);
    }
    private static async Task<PhysicalRow> Row(NpgsqlConnection c,NpgsqlTransaction tx,Guid execution,CancellationToken ct,bool active=true)
    {
        var page=await Query(c,tx,new(ExecutionId:execution,IncludeInactive:!active),ct).ConfigureAwait(false);
        return page.Items.SingleOrDefault()??throw new PlanningValidationException("La ejecución no está activa en PHYSICAL, está retenida o fue retirada de Planificación.");
    }
    private static async Task LockExecution(NpgsqlConnection c,NpgsqlTransaction tx,Guid execution,CancellationToken ct)
    {
        // Imports update these same rows. Hold the source while validating and mutating an operational record.
        if(await Scalar(c,tx,"SELECT x.id FROM planning.executions x JOIN planning.episodes e ON e.id=x.episode_id WHERE x.id=@id FOR UPDATE OF x,e",ct,("id",execution)).ConfigureAwait(false) is null)throw new PlanningValidationException("Ejecución desconocida.");
    }
    private static async Task<(PhysicalRoute Route,Dictionary<string,string> States,long Version,Guid Execution)> Run(NpgsqlConnection c,NpgsqlTransaction tx,Guid run,CancellationToken ct)
    {
        var execution=await Scalar(c,tx,"SELECT execution_id FROM planning.physical_runs WHERE id=@id",ct,("id",run)).ConfigureAwait(false);
        if(execution is not Guid executionId)throw new PlanningValidationException("Ejecución física desconocida.");
        await LockExecution(c,tx,executionId,ct).ConfigureAwait(false);
        await using var cmd=Cmd(c,tx,"SELECT route::text,states::text,version,execution_id FROM planning.physical_runs WHERE id=@id FOR UPDATE",("id",run));
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("Ejecución física desconocida.");
        return(Decode<PhysicalRoute>(r.GetString(0)),Decode<Dictionary<string,string>>(r.GetString(1)),r.GetInt64(2),r.GetGuid(3));
    }
    private static async Task<Guid> EnsureRun(NpgsqlConnection c,NpgsqlTransaction tx,PhysicalRow row,CancellationToken ct,IReadOnlyDictionary<string,string>? configured=null)
    {
        if(row.RunId is {} id)return id;
        var raw=configured is not null?configured.GetValueOrDefault(row.Test.Trim().ToUpperInvariant()):await Scalar(c,tx,"SELECT route::text FROM planning.physical_routes WHERE test=upper(trim(@test)) AND method='' ORDER BY revision DESC LIMIT 1",ct,("test",row.Test)).ConfigureAwait(false) as string;
        // Identity can precede route configuration. Unknown tests must never inherit Crocking's route or N/A stations.
        var route=raw is null?new PhysicalRoute(row.Test,null,0,[]):Decode<PhysicalRoute>(raw);var run=Guid.NewGuid();
        var states=route.Revision==0?PhysicalStations.All.ToDictionary(s=>s,_=>"Unconfigured",StringComparer.Ordinal):PhysicalRules.Initial(route);
        await Exec(c,tx,"INSERT INTO planning.physical_runs(id,execution_id,number,route,states) VALUES(@id,@execution,1,@route::jsonb,@states::jsonb)",ct,("id",run),("execution",row.ExecutionId),("route",Encode(route)),("states",Encode(states))).ConfigureAwait(false);return run;
    }
    private static async Task<PhysicalSticker> NewSticker(NpgsqlConnection c,NpgsqlTransaction tx,Guid run,PhysicalRow row,int actor,string reason,CancellationToken ct)
    {
        var id=(long)(await Scalar(c,tx,"INSERT INTO planning.physical_stickers(run_id,sequence) SELECT @run,coalesce(max(sequence),0)+1 FROM planning.physical_stickers WHERE run_id=@run RETURNING id",ct,("run",run)).ConfigureAwait(false))!;
        var code=PhysicalBarcode.Sticker(id);await Exec(c,tx,"UPDATE planning.physical_stickers SET barcode=@code WHERE id=@id",ct,("code",code),("id",id)).ConfigureAwait(false);
        await QueuePrint(c,tx,id,actor,reason,ct).ConfigureAwait(false);
        await Event(c,tx,run,"StickerCreated",actor,"Stickers",reason,new{},new{id,code},ct).ConfigureAwait(false);
        return new(id,run,row.Job,row.Test,code,DateTimeOffset.UtcNow);
    }
    private static Task QueuePrint(NpgsqlConnection c,NpgsqlTransaction tx,long sticker,int actor,string reason,CancellationToken ct)=>
        Exec(c,tx,"INSERT INTO planning.physical_prints(id,sticker_id,actor_id,state,reason) VALUES(@id,@sticker,@actor,'Queued',@reason)",ct,("id",Guid.NewGuid()),("sticker",sticker),("actor",actor),("reason",reason));
    public async Task<PhysicalScanResult> ScanAsync(PhysicalScan request,int actor,CancellationToken ct)
    {
        _=PhysicalPermissions.ForMode(request.Mode);
        if(string.IsNullOrWhiteSpace(request.Station)||request.Station.Length>100||request.Code.Length>200||request.CompletedForms?.Count>200||request.Shift is not (null or "Diurno" or "Nocturno"))throw new PlanningValidationException("Código o estación inválidos.");
        var result=await Mutate(request.RequestId,actor,new{Operation="Scan",Request=request},async(c,tx)=>
        {
            if(request.Mode=="Stickers")
            {
                string job;try{job=PhysicalBarcode.Worksheet(request.Code);}catch(ArgumentException ex){throw new PlanningValidationException(ex.Message);}
                var page=await Query(c,tx,new(),ct,job).ConfigureAwait(false);
                if(page.Total==0)throw new PlanningValidationException("La worksheet no tiene pruebas activas de PHYSICAL.");
                if(page.Total>500||page.Items.Select(r=>r.EpisodeId).Distinct().Count()!=1)throw new PlanningValidationException("Worksheet ambigua: seleccione el episodio en Planificación.");
                await Exec(c,tx,"SELECT x.id FROM planning.executions x JOIN planning.episodes e ON e.id=x.episode_id WHERE x.id=ANY(@ids) ORDER BY x.id FOR UPDATE OF x,e",ct,("ids",page.Items.Select(r=>r.ExecutionId).ToArray())).ConfigureAwait(false);
                page=await Query(c,tx,new(),ct,job).ConfigureAwait(false);
                var routes=new Dictionary<string,string>(StringComparer.Ordinal);var identified=new HashSet<Guid>();
                await using(var cmd=Cmd(c,tx,"SELECT DISTINCT ON(test) test,route::text FROM planning.physical_routes WHERE method='' AND test=ANY(@tests) ORDER BY test,revision DESC",("tests",page.Items.Select(r=>r.Test.Trim().ToUpperInvariant()).Distinct().ToArray())))
                await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))routes.Add(r.GetString(0),r.GetString(1));
                await using(var cmd=Cmd(c,tx,"SELECT DISTINCT run_id FROM planning.physical_stickers WHERE run_id=ANY(@runs)",("runs",page.Items.Where(r=>r.RunId is not null).Select(r=>r.RunId!.Value).ToArray())))
                await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))identified.Add(r.GetGuid(0));
                var created=new List<PhysicalSticker>();
                foreach(var current in page.Items.OrderBy(r=>r.ExecutionId))
                {
                    var run=await EnsureRun(c,tx,current,ct,routes).ConfigureAwait(false);
                    if(!identified.Contains(run))
                        created.Add(await NewSticker(c,tx,run,current,actor,"Identificación inicial",ct).ConfigureAwait(false));
                }
                return new PhysicalScanResult(created.Count==0?"Duplicate":"Success",created.Count==0?"Las identificaciones ya existen; use reimpresión explícita.":$"{created.Count} identificaciones en cola. Corte sigue pendiente.",null,created);
            }
            if(PhysicalBarcode.FormId(request.Code) is {} formId)return await PaperScan(c,tx,request,formId,actor,ct).ConfigureAwait(false);
            var sticker=PhysicalBarcode.StickerId(request.Code)??throw new PlanningValidationException("Sticker físico o código de hoja desconocido.");
            Guid runId,execution;
            await using(var cmd=Cmd(c,tx,"SELECT s.run_id,r.execution_id FROM planning.physical_stickers s JOIN planning.physical_runs r ON r.id=s.run_id WHERE s.id=@id AND s.barcode=@code",("id",sticker),("code",PhysicalBarcode.Sticker(sticker))))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("Sticker desconocido.");runId=r.GetGuid(0);execution=r.GetGuid(1);}
            await LockExecution(c,tx,execution,ct).ConfigureAwait(false);var row=await Row(c,tx,execution,ct).ConfigureAwait(false);
            if(row.RunId!=runId)throw new PlanningValidationException("El sticker pertenece a una ejecución anterior. Consulte el historial.");
            var runData=await Run(c,tx,runId,ct).ConfigureAwait(false);var states=runData.States;var before=Encode(states);
            if(runData.Route.Revision==0)throw new PlanningValidationException("La identificación es válida, pero falta configurar explícitamente la ruta de esta prueba. No se modificó ninguna estación.");
            if(request.Mode=="Prepare"&&request.CompletedForms is null)
            {
                if(states["Verify"]=="Done")return new PhysicalScanResult("Duplicate","Este trabajo ya está verificado. No se generó otra hoja.",row,[]);
                if(states["Prepare"]=="Done")return new PhysicalScanResult("Duplicate","Este trabajo ya fue enviado a verificación. No se generó otra entrega.",row,[]);
                var index=runData.Route.Order.ToList().IndexOf("Prepare");
                if(index<0||runData.Route.Order.Take(index).Any(s=>states[s]!="Done"))throw new PlanningValidationException("Complete las estaciones anteriores antes de imprimir la hoja del ensayo.");
                return new PhysicalScanResult("Open","Seleccione el formato que va a imprimir. Al terminar el ensayo, escanee el código de la hoja.",row,[]);
            }
            if(request.Mode is "Forms" or "Verify")
            {
                if(states["Verify"]=="Done")return new PhysicalScanResult("Duplicate","Este trabajo ya está verificado. No se duplicó el registro.",row,[]);
                var available=await Forms(c,tx,runId,ct).ConfigureAwait(false);
                if(request.Mode=="Verify")
                {
                    var ready=available.Where(f=>f.State!="Voided"&&f.Prepared&&f.DocumentState!="Stored").ToArray();
                    if(ready.Length==0)throw new PlanningValidationException("No hay hojas pendientes entregadas a verificación. Escanee el código de la hoja terminada.");
                    return new PhysicalScanResult("Open","Seleccione la hoja entregada para transcribir y verificar.",row,[],FormId:ready.Length==1?ready[0].Id:null);
                }
                if(states["Prepare"]=="Done")return new PhysicalScanResult("Duplicate","Este trabajo ya fue enviado a verificación. No se generó otra hoja.",row,[]);
                if(states["Cut"]!="Done"&&states["Cut"]!="NA")throw new PlanningValidationException("Complete Corte antes de continuar.");
                return new PhysicalScanResult("Open","Seleccione el formato que va a imprimir.",row,[]);
            }
            var changed=PhysicalRules.Mark(runData.Route,states,request.Mode);
            if(changed&&request.Mode=="Prepare")
            {
                var forms=await Forms(c,tx,runId,ct).ConfigureAwait(false);var active=forms.Where(f=>f.State!="Voided").ToArray();
                if(active.Length==0)throw new PlanningValidationException("Genere los formatos antes de completar preparación.");
                var selected=request.CompletedForms?.ToHashSet()??[];
                if(selected.Any(id=>!active.Any(f=>f.Id==id)))throw new PlanningValidationException("Formato ajeno a esta ejecución.");
                // A sticker scan completes the sole known component; multiple components require an explicit selection.
                if(active.Length==1&&selected.Count==0)selected.Add(active[0].Id);
                if(active.Length>1&&selected.Count==0)throw new PlanningValidationException("Hay varios componentes; seleccione los formatos terminados en la ventana de formatos.");
                foreach(var id in selected)await Exec(c,tx,"UPDATE planning.physical_forms SET prepared=true WHERE id=@id",ct,("id",id)).ConfigureAwait(false);
                if(active.Any(f=>!f.Prepared&&!selected.Contains(f.Id)))states["Prepare"]="Partial";
                changed=active.Any(f=>!f.Prepared&&selected.Contains(f.Id))||Encode(states)!=before;
            }
            if(changed)
            {
                await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@id",ct,("states",Encode(states)),("id",runId)).ConfigureAwait(false);
                await Event(c,tx,runId,"StationCompleted",actor,request.Station,"Escaneo "+request.Mode,Decode<JsonElement>(before),new{States=states,CompletedForms=request.CompletedForms??[],request.Shift},ct).ConfigureAwait(false);
            }
            return new PhysicalScanResult(changed?"Success":"Duplicate",changed?(states[request.Mode]=="Partial"?"Preparación parcial registrada.":"Operación confirmada por el servidor."):"Ya estaba realizado.",await Row(c,tx,execution,ct).ConfigureAwait(false),[]);
        },ct).ConfigureAwait(false);
        var summary=await QueryAsync(new(PageSize:1),ct).ConfigureAwait(false);
        return result with{Counts=summary.Counts};
    }
    public Task<PhysicalSticker> StickerActionAsync(PhysicalStickerAction request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="StickerAction",Request=request},async(c,tx)=>
    {
        var reason=Reason(request.Reason);var run=await Run(c,tx,request.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=request.RunId)throw new PlanningValidationException("Use la ejecución activa.");
        if(request.Additional)return await NewSticker(c,tx,request.RunId,row,actor,reason,ct).ConfigureAwait(false);
        var id=request.StickerId??throw new PlanningValidationException("Seleccione el sticker a reimprimir.");
        if(await Scalar(c,tx,"SELECT EXISTS(SELECT 1 FROM planning.physical_stickers WHERE id=@id AND run_id=@run)",ct,("id",id),("run",request.RunId)).ConfigureAwait(false) is not true)throw new PlanningValidationException("Sticker ajeno a la ejecución.");
        await QueuePrint(c,tx,id,actor,reason,ct).ConfigureAwait(false);await Event(c,tx,request.RunId,"StickerReprint",actor,"Stickers",reason,new{},new{id},ct).ConfigureAwait(false);
        return new PhysicalSticker(id,request.RunId,row.Job,row.Test,PhysicalBarcode.Sticker(id),DateTimeOffset.UtcNow);
    },ct);
    public async Task<IReadOnlyList<PhysicalEvent>> HistoryAsync(Guid run,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd=Cmd(c,null,"SELECT h.id,h.run_id,h.action,h.actor_id,a.nombre,h.station,h.at,h.reason,h.before_value::text,h.after_value::text FROM planning.physical_events h JOIN planning.actors a ON a.id=h.actor_id WHERE h.run_id=@run ORDER BY h.at DESC,h.id LIMIT 500",("run",run));
        var items=new List<PhysicalEvent>();await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while(await r.ReadAsync(ct).ConfigureAwait(false))items.Add(new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetInt32(3),r.GetString(4),r.GetString(5),r.GetFieldValue<DateTimeOffset>(6),r.GetString(7),r.GetString(8),r.GetString(9)));return items;
    }
    public Task<PhysicalRoute> ConfigureRouteAsync(Guid request,PhysicalRoute route,string reason,int actor,CancellationToken ct)=>Mutate(request,actor,new{Operation="Route",route,reason},async(c,tx)=>
    {
        PhysicalRules.ValidateRoute(route);reason=Reason(reason);
        await Exec(c,tx,"INSERT INTO planning.physical_routes(test,method,revision,route) VALUES(upper(trim(@test)),@method,@revision,@route::jsonb)",ct,("test",route.Test),("method",route.Method??""),("revision",route.Revision),("route",Encode(route))).ConfigureAwait(false);
        await Event(c,tx,null,"RouteConfigured",actor,"Configuration",reason,new{},route,ct).ConfigureAwait(false);
        if(string.IsNullOrWhiteSpace(route.Method))
        {
            var unstarted=new List<Guid>();
            await using(var cmd=Cmd(c,tx,"SELECT id FROM planning.physical_runs WHERE upper(trim(route->>'test'))=upper(trim(@test)) AND (route->>'revision')::int=0 ORDER BY id FOR UPDATE",("test",route.Test)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))unstarted.Add(r.GetGuid(0));
            foreach(var id in unstarted)
            {
                await Exec(c,tx,"UPDATE planning.physical_runs SET route=@route::jsonb,states=@states::jsonb,version=version+1 WHERE id=@id",ct,("route",Encode(route)),("states",Encode(PhysicalRules.Initial(route))),("id",id)).ConfigureAwait(false);
                await Event(c,tx,id,"RouteInitialized",actor,"Configuration",reason,new{Revision=0},route,ct).ConfigureAwait(false);
            }
        }
        return route;
    },ct);
}
