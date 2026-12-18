using System.Data;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;
using NpgsqlTypes;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresBiblioteca(PlanningDatabase database) : IBibliotecaResolver
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    internal static string Encode<T>(T value)=>JsonSerializer.Serialize(value,Json);
    internal static T Decode<T>(string value)=>JsonSerializer.Deserialize<T>(value,Json)??throw new InvalidDataException("Documento Biblioteca inválido.");
    internal static NpgsqlCommand Cmd(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,params (string,object?)[] args)
    {
        var cmd=new NpgsqlCommand(sql,c,tx);
        foreach(var (name,value) in args)cmd.Parameters.Add(new NpgsqlParameter{ParameterName=name,Value=value??DBNull.Value,NpgsqlDbType=value switch{bool=>NpgsqlDbType.Boolean,int=>NpgsqlDbType.Integer,long=>NpgsqlDbType.Bigint,Guid=>NpgsqlDbType.Uuid,string[]=>NpgsqlDbType.Array|NpgsqlDbType.Text,_=>NpgsqlDbType.Text}});
        return cmd;
    }
    internal static async Task Run(NpgsqlConnection c,NpgsqlTransaction? tx,string sql,CancellationToken ct,params (string,object?)[] args)
    {await using var cmd=Cmd(c,tx,sql,args);await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);}
    internal static async Task<bool> Enabled(NpgsqlConnection c,NpgsqlTransaction? tx,CancellationToken ct)
    {
        await using(var exists=Cmd(c,tx,"SELECT to_regclass('biblioteca.state') IS NOT NULL"))if(await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)return false;
        await using var cmd=Cmd(c,tx,"SELECT enabled FROM biblioteca.state WHERE id=1");return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
    }
    internal static async Task<string> StateToken(NpgsqlConnection c,NpgsqlTransaction? tx,CancellationToken ct)
    {
        await using var cmd=Cmd(c,tx,"SELECT concat(enabled,':',version,':',(SELECT coalesce(max(id),0) FROM biblioteca.decisions),':',(SELECT coalesce(max(id),0) FROM biblioteca.classification_rules),':',(SELECT count(*) FROM biblioteca.sources)) FROM biblioteca.state WHERE id=1");
        return (string)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }
    internal sealed record Catalogue(long Version,IReadOnlyList<BibliotecaEntry> Entries,IReadOnlyList<BibliotecaObservation> Observations,
        IReadOnlyList<BibliotecaDecision> Decisions,IReadOnlyDictionary<string,IReadOnlyList<BibliotecaCas>> Profiles,IReadOnlyList<BibliotecaClassificationRule> Rules,IReadOnlyList<BibliotecaReferencePanel> References,IReadOnlyDictionary<string,IReadOnlyList<BibliotecaCas>> Identities)
    {
        private readonly IReadOnlyDictionary<string,BibliotecaEntry> _entries=Entries.ToDictionary(e=>BibliotecaEngine.Key(e.TestName),StringComparer.Ordinal);
        private readonly ILookup<string,BibliotecaObservation> _observations=Observations.ToLookup(o=>BibliotecaEngine.Key(o.Context.TestName),StringComparer.Ordinal);
        internal BibliotecaResolution Resolve(ReportTestRequest request)
        {
            var key=BibliotecaEngine.Key(request.TestName);var entry=_entries.GetValueOrDefault(key);var observations=_observations[key].ToArray();
            var rules=Rules.Where(r=>BibliotecaEngine.Key(r.TestName)==BibliotecaEngine.Key(request.TestName)&&(r.ReportNo is null||BibliotecaEngine.Key(r.ReportNo)==BibliotecaEngine.Key(request.ReportNo))&&
                (r.Method is null||BibliotecaEngine.Method(r.Method)==BibliotecaEngine.Method(request.TestMethod))&&(r.Buyer is null||BibliotecaEngine.Key(r.Buyer)==BibliotecaEngine.Key(request.Buyer))&&(r.Matrix is null||BibliotecaEngine.Key(r.Matrix)==BibliotecaEngine.Key(request.Matrix))&&
                (r.Vendor is null||BibliotecaEngine.Key(r.Vendor)==BibliotecaEngine.Key(request.Vendor))&&(r.PackageCode is null||BibliotecaEngine.Key(r.PackageCode)==BibliotecaEngine.Key(request.PackageCode)))
                .GroupBy(r=>(r.ReportNo,r.Method,r.Buyer,r.Matrix,r.Vendor,r.PackageCode)).Select(g=>g.MaxBy(r=>r.Id)!).ToArray();
            if(rules.Length>1){static int Specificity(BibliotecaClassificationRule r)=>(r.ReportNo is null?0:1)+(r.Method is null?0:1)+(r.Buyer is null?0:1)+(r.Matrix is null?0:1)+(r.Vendor is null?0:1)+(r.PackageCode is null?0:1);var priority=rules.Max(Specificity);rules=rules.Where(r=>Specificity(r)==priority).ToArray();}
            if(rules.Select(r=>(r.PlanningName,r.Laboratory)).Distinct().Count()>1)return BibliotecaEngine.Resolve(request,null,observations,Decisions,Profiles) with{DecisionStatus="CONFLICTO",Warnings=["Reglas de clasificación incompatibles; revisar contexto."]};
            if(rules.Length>0&&entry is not null){var rule=rules[0];entry=entry with{PlanningName=rule.PlanningName,Laboratory=rule.Laboratory,SourceJson=Encode(new{rule,entry.SourceJson})};}
            var result=BibliotecaEngine.Resolve(request,entry,observations,Decisions,Profiles);
            if(result.PanelAlternatives.Count==0&&result.DecisionStatus=="SIN_EVIDENCIA")
            {
                var refs=References.Where(p=>BibliotecaEngine.Key(p.Context.TestName)==key&&(string.IsNullOrWhiteSpace(request.Buyer)||BibliotecaEngine.Key(p.Context.Buyer)==BibliotecaEngine.Key(request.Buyer))&&
                    (string.IsNullOrWhiteSpace(request.TestMethod)||BibliotecaEngine.Method(p.Context.TestMethod)==BibliotecaEngine.Method(request.TestMethod))).ToArray();
                var alternatives=refs.GroupBy(p=>BibliotecaEngine.Signature(p.Cas.Select(a=>a.Cas))).Select(g=>new BibliotecaPanel(g.Key,g.First().Cas,0,0,[],[],g.First().Context.Buyer,g.First().Context.TestMethod,g.First().Context.Matrix,[],[],0,Contexts:g.Select(p=>p.Context).ToArray())).ToArray();
                if(alternatives.Length>0)result=result with{PanelAlternatives=alternatives,DecisionStatus=alternatives.Length==1?"PROPUESTA_HISTORICA":"CONFLICTO",AnalitoCandidates=alternatives.Length==1?alternatives[0].Cas:[],Warnings=result.Warnings.Append("Panel de referencia del catálogo: sin enlace comprobado por muestra ni recuento de reportes independientes. No confirma el panel solicitado.").ToArray(),VersionSnapshot=BibliotecaEngine.Hash(result.VersionSnapshot+string.Join('|',alternatives.Select(a=>a.Signature)))};
            }
            if(entry is not null&&result.DecisionStatus=="SIN_EVIDENCIA"&&Identities.TryGetValue(entry.Code,out var identity))result=result with{AnalitoCandidates=identity,Warnings=result.Warnings.Append("Identidad química documentada por nombre; no confirma método, alcance solicitado ni sustancias medidas.").ToArray()};
            return result with{VersionSnapshot=BibliotecaEngine.Hash(Encode(result with{VersionSnapshot=""}))};
        }
    }
    internal static async Task<Catalogue> Load(NpgsqlConnection c,NpgsqlTransaction? tx,CancellationToken ct,string[]? tests=null)
    {
        long version;await using(var cmd=Cmd(c,tx,"SELECT coalesce(version,0) FROM biblioteca.state WHERE id=1"))version=Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false),System.Globalization.CultureInfo.InvariantCulture);
        var entries=new List<BibliotecaEntry>();var observations=new List<BibliotecaObservation>();var decisions=new List<BibliotecaDecision>();var profiles=new Dictionary<string,IReadOnlyList<BibliotecaCas>>(StringComparer.Ordinal);
        await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.entries WHERE version=@v AND (@all OR test_key=ANY(@tests))",("v",version),("all",tests is null),("tests",tests??[])))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))entries.Add(Decode<BibliotecaEntry>(r.GetString(0)));
        await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.observations WHERE @all OR test_key=ANY(@tests)",("all",tests is null),("tests",tests??[])))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))observations.Add(Decode<BibliotecaObservation>(r.GetString(0)));
        var contexts=new List<BibliotecaObservation>();
        await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.method_context WHERE report_base=ANY(@reports)",("reports",observations.Select(o=>BibliotecaEngine.BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).ToArray())))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))contexts.Add(Decode<BibliotecaObservation>(r.GetString(0)));
        for(var i=0;i<observations.Count;i++)
        {
            var o=observations[i];var matches=contexts.Where(m=>BibliotecaEngine.Key(m.Context.ReportNo)==BibliotecaEngine.Key(o.Context.ReportNo)&&BibliotecaEngine.Key(m.Context.TestName)==BibliotecaEngine.Key(o.Context.TestName)&&BibliotecaEngine.Key(m.Context.LineId)==BibliotecaEngine.Key(o.Context.LineId)).ToArray();
            if(matches.Length!=1)continue;var m=matches[0].Context;
            // Enrich missing context only after a unique report/test/sample match. Never overwrite AFIRM.
            static bool Diff(string? a,string? b)=>!string.IsNullOrWhiteSpace(a)&&!string.IsNullOrWhiteSpace(b)&&BibliotecaEngine.Method(a)!=BibliotecaEngine.Method(b);
            var conflict=Diff(o.Context.TestMethod,m.TestMethod)||Diff(o.Context.Matrix,m.Matrix)||Diff(o.Context.Buyer,m.Buyer)||Diff(o.Context.PackageCode,m.PackageCode)||Diff(o.Context.Preparation,m.Preparation)||Diff(o.Context.MethodEdition,m.MethodEdition);
            observations[i]=o with{Context=o.Context with{TestMethod=string.IsNullOrWhiteSpace(o.Context.TestMethod)?m.TestMethod:o.Context.TestMethod,Buyer=string.IsNullOrWhiteSpace(o.Context.Buyer)?m.Buyer:o.Context.Buyer,Vendor=string.IsNullOrWhiteSpace(o.Context.Vendor)?m.Vendor:o.Context.Vendor,Matrix=string.IsNullOrWhiteSpace(o.Context.Matrix)?m.Matrix:o.Context.Matrix,PackageCode=string.IsNullOrWhiteSpace(o.Context.PackageCode)?m.PackageCode:o.Context.PackageCode,Preparation=string.IsNullOrWhiteSpace(o.Context.Preparation)?m.Preparation:o.Context.Preparation,MethodEdition=string.IsNullOrWhiteSpace(o.Context.MethodEdition)?m.MethodEdition:o.Context.MethodEdition},Cas=o.Cas.Select(a=>a with{Source=a.Source+"; contexto TMD="+matches[0].SourceRow}).ToArray(),SourceRow=o.SourceRow+"; TMD="+matches[0].SourceRow+(conflict?"; CONFLICTO_TMD_AFIRM":"")};
        }
        await using(var cmd=Cmd(c,tx,"SELECT id,data::text FROM biblioteca.decisions ORDER BY id"))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))decisions.Add(Decode<BibliotecaDecision>(r.GetString(1)) with{Id=r.GetInt64(0)});
        var signatures=observations.Select(o=>BibliotecaEngine.Signature(o.Cas.Select(a=>a.Cas))).Concat(decisions.Select(d=>d.Signature)).Distinct(StringComparer.Ordinal).ToArray();
        await using(var cmd=Cmd(c,tx,"SELECT signature,cas::text FROM biblioteca.profiles WHERE signature=ANY(@signatures)",("signatures",signatures)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))profiles.Add(r.GetString(0),Decode<BibliotecaCas[]>(r.GetString(1)));
        var rules=new List<BibliotecaClassificationRule>();await using(var cmd=Cmd(c,tx,"SELECT id,data::text FROM biblioteca.classification_rules ORDER BY id"))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))rules.Add(Decode<BibliotecaClassificationRule>(r.GetString(1)) with{Id=r.GetInt64(0)});
        var references=new List<BibliotecaReferencePanel>();await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.references WHERE version=@v AND kind='panel'",("v",version)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var raw=r.GetString(0);var row=Decode<Dictionary<string,string>>(raw);var code=row["panel_codigo"];var cas=row["cas_observados"].Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(cas.Length==0||cas.Any(a=>!BibliotecaEngine.ValidCas(a)))continue;
            // This explicit O5 reference link is documented by the supplied contract, not inferred from a similar name.
            var testName=code=="BISPHENOLS_O5_HISTORICO"?"Determination of Bisphenols":row["nombre_tecnico"];
            references.Add(new(code,new("",code,testName,row.GetValueOrDefault("metodo"),row.GetValueOrDefault("buyer"),row.GetValueOrDefault("vendor")),cas.Select(a=>new BibliotecaCas(a,a,raw,"REFERENCIA_NO_APROBADA")).ToArray(),raw));
        }
        var literals=new List<(string Cas,string Name,bool Verified)>();
        await using(var cmd=Cmd(c,tx,"SELECT data->>'cas',data->>'nombre_analito',false FROM biblioteca.references WHERE version=@v AND kind='analito' AND nullif(data->>'nombre_analito','') IS NOT NULL UNION ALL SELECT cas,alias,true FROM biblioteca.aliases",("v",version)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))if(!r.IsDBNull(0)&&!r.IsDBNull(1))literals.Add((r.GetString(0),r.GetString(1),r.GetBoolean(2)));
        var labels=literals.GroupBy(x=>x.Cas,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Any(x=>x.Verified)?string.Join(" / ",g.Where(x=>x.Verified).Select(x=>x.Name).Distinct(StringComparer.Ordinal)):string.Join(" / ",g.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Take(3))+" (literal histórico; identidad por revisar)",StringComparer.Ordinal);
        BibliotecaCas Label(BibliotecaCas item)=>string.IsNullOrWhiteSpace(item.Name)||item.Name==item.Cas?item with{Name=labels.GetValueOrDefault(item.Cas)??"Nombre pendiente de confirmar"}:item;
        foreach(var signature in profiles.Keys.ToArray())profiles[signature]=profiles[signature].Select(Label).ToArray();
        for(var i=0;i<observations.Count;i++)observations[i]=observations[i] with{Cas=observations[i].Cas.Select(Label).ToArray()};
        for(var i=0;i<references.Count;i++)references[i]=references[i] with{Cas=references[i].Cas.Select(Label).ToArray()};
        var identities=new Dictionary<string,List<BibliotecaCas>>(StringComparer.Ordinal);
        await using(var cmd=Cmd(c,tx,"SELECT code,data::text FROM biblioteca.references WHERE version=@v AND kind='analito' AND data->>'estado'='IDENTIDAD_SOLO'",("v",version)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var row=Decode<Dictionary<string,string>>(r.GetString(1));if(!BibliotecaEngine.ValidCas(row["cas"]))continue;var code=r.GetString(0);if(!identities.TryGetValue(code,out var list))identities.Add(code,list=[]);
            if(list.All(a=>a.Cas!=row["cas"]))list.Add(new(row["cas"],row["nombre_analito"],r.GetString(1),"IDENTIDAD_SOLO"));
        }
        return new(version,entries,observations,decisions,profiles,rules,references,identities.ToDictionary(p=>p.Key,p=>(IReadOnlyList<BibliotecaCas>)p.Value,StringComparer.Ordinal));
    }
    public async Task<BibliotecaResolution> ResolveAsync(ReportTestRequest request,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(request);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        var data=await Load(c,tx,ct,[BibliotecaEngine.Key(request.TestName)]).ConfigureAwait(false);var result=data.Resolve(request);await tx.CommitAsync(ct).ConfigureAwait(false);return result;
    }
    private static string Reason(string reason)=>string.IsNullOrWhiteSpace(reason)||reason.Length>2000?throw new PlanningValidationException("Indique motivo y fuente (hasta 2000 caracteres)."):reason.Trim();
    internal static Task Event(NpgsqlConnection c,NpgsqlTransaction tx,int actor,string action,string reason,object? before,object? after,CancellationToken ct)=>
        Run(c,tx,"INSERT INTO biblioteca.events(actor,action,reason,before_data,after_data) VALUES(@a,@op,@why,@before::jsonb,@after::jsonb)",ct,("a",actor),("op",action),("why",Reason(reason)),("before",Encode(before)),("after",Encode(after)));
    public async Task<BibliotecaPage> QueryAsync(string? search,int page,int size,CancellationToken ct)
    {
        page=Math.Clamp(page,1,1000000);size=Math.Clamp(size,1,500);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        var enabled=await Enabled(c,tx,ct).ConfigureAwait(false);const string filter=" FROM biblioteca.entries e JOIN biblioteca.state s ON s.version=e.version WHERE strpos(lower(e.data::text),lower(@q))>0 OR EXISTS(SELECT 1 FROM biblioteca.references r WHERE r.version=e.version AND r.code=e.code AND strpos(lower(r.data::text),lower(@q))>0) OR EXISTS(SELECT 1 FROM biblioteca.aliases a JOIN biblioteca.references r ON r.code=e.code AND r.version=e.version WHERE r.data->>'cas'=a.cas AND strpos(lower(a.alias),lower(@q))>0) OR EXISTS(SELECT 1 FROM biblioteca.observations o WHERE o.test_key=e.test_key AND (strpos(lower(o.data::text),lower(@q))>0 OR EXISTS(SELECT 1 FROM biblioteca.observation_sources os JOIN biblioteca.sources src ON src.hash=os.source WHERE os.observation=o.hash AND strpos(lower(src.name),lower(@q))>0)))";
        long total;await using(var cmd=Cmd(c,tx,"SELECT count(*)"+filter,("q",search??"")))total=(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        var items=new List<BibliotecaEntry>();await using(var cmd=Cmd(c,tx,"SELECT e.data::text"+filter+" ORDER BY e.test_key LIMIT @take OFFSET @skip",("q",search??""),("take",size),("skip",(page-1)*size)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))items.Add(Decode<BibliotecaEntry>(r.GetString(0)));
        long version;await using(var cmd=Cmd(c,tx,"SELECT coalesce(version,0) FROM biblioteca.state WHERE id=1"))version=(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        await EnrichCataloguePage(c,tx,items,ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(items,total,page,size,enabled,version);
    }
    public async Task<BibliotecaDetail> DetailAsync(string code,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        BibliotecaEntry entry;await using(var cmd=Cmd(c,tx,"SELECT e.data::text FROM biblioteca.entries e JOIN biblioteca.state s ON s.version=e.version WHERE e.code=@code",("code",code)))entry=Decode<BibliotecaEntry>((string?)await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)??throw new PlanningValidationException("Nombre no encontrado."));
        var methods=new List<string>();var cas=new List<BibliotecaCas>();await using(var cmd=Cmd(c,tx,"SELECT kind,data::text FROM biblioteca.references WHERE version=@v AND code=@code",("v",entry.Version),("code",code)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))
        {if(r.GetString(0)=="metodo")methods.Add(r.GetString(1));else if(r.GetString(0)=="analito"){var a=Decode<Dictionary<string,string>>(r.GetString(1));cas.Add(new(a.GetValueOrDefault("cas")??"",a.GetValueOrDefault("nombre_analito")??"",r.GetString(1),"REFERENCIA_NO_APROBADA"));}}
        var data=await Load(c,tx,ct,[BibliotecaEngine.Key(entry.TestName)]).ConfigureAwait(false);var history=new List<string>();
        await using(var cmd=Cmd(c,tx,"SELECT jsonb_build_object('usuario',actor,'fecha',created_at,'accion',action,'motivo',reason,'antes',before_data,'despues',after_data)::text FROM biblioteca.events WHERE after_data->>'code'=@code OR action IN ('CatalogueImported','Activation') ORDER BY id DESC LIMIT 200",("code",code)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))history.Add(r.GetString(0));
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(entry,methods,cas,data.Observations,data.Decisions.Where(d=>BibliotecaEngine.Key(d.TestName)==BibliotecaEngine.Key(entry.TestName)).ToArray(),history,data.References.Where(p=>BibliotecaEngine.Key(p.Context.TestName)==BibliotecaEngine.Key(entry.TestName)).ToArray());
    }
    public async Task ActivateAsync(BibliotecaActivation request,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        var before=await Enabled(c,tx,ct).ConfigureAwait(false);if(request.Enabled){await using var cmd=Cmd(c,tx,"SELECT count(*) FROM biblioteca.entries e JOIN biblioteca.state s ON s.version=e.version");if((long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! ==0)throw new PlanningValidationException("Importe una versión completa antes de activar.");}
        await Run(c,tx,"UPDATE biblioteca.state SET enabled=@on WHERE id=1",ct,("on",request.Enabled)).ConfigureAwait(false);await Event(c,tx,actor,"Activation",request.Reason,before,request,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);
    }
    public async Task PublishAsync(string code,BibliotecaEdit edit,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edit);Reason(edit.Reason);if(string.IsNullOrWhiteSpace(edit.PlanningName)||string.IsNullOrWhiteSpace(edit.Laboratory))throw new PlanningValidationException("Nombre de planificación y laboratorio son obligatorios.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        var data=await Load(c,tx,ct,[]).ConfigureAwait(false);if(data.Version!=edit.ExpectedVersion)throw new PlanningConflictException("La Biblioteca cambió; recargue las diferencias.");
        BibliotecaEntry before;await using(var cmd=Cmd(c,tx,"SELECT data::text FROM biblioteca.entries WHERE version=@v AND code=@code",("v",data.Version),("code",code)))before=Decode<BibliotecaEntry>((string?)await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)??throw new PlanningValidationException("Nombre no encontrado."));
        long version;await using(var cmd=Cmd(c,tx,"INSERT INTO biblioteca.versions(fingerprint,actor,reason) VALUES(@f,@a,@why) RETURNING id",("f",Guid.NewGuid().ToString("N")),("a",actor),("why",edit.Reason)))version=(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        var after=before with{Version=version,PlanningName=edit.PlanningName.Trim(),Laboratory=edit.Laboratory.Trim()};
        await Run(c,tx,"INSERT INTO biblioteca.entries SELECT @v,code,test_key,jsonb_set(data,'{version}',to_jsonb(@v::bigint)) FROM biblioteca.entries WHERE version=@old AND code<>@code; INSERT INTO biblioteca.entries VALUES(@v,@code,@key,@data::jsonb); INSERT INTO biblioteca.references SELECT @v,kind,code,data FROM biblioteca.references WHERE version=@old; UPDATE biblioteca.state SET version=@v WHERE id=1",ct,("v",version),("old",data.Version),("code",code),("key",BibliotecaEngine.Key(before.TestName)),("data",Encode(after))).ConfigureAwait(false);
        await Event(c,tx,actor,"ClassificationPublished",edit.Reason,before,after,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);
    }
    public async Task AddAliasAsync(BibliotecaAlias alias,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alias);if(!alias.ChemicallyVerified||!BibliotecaEngine.ValidCas(alias.Cas)||string.IsNullOrWhiteSpace(alias.Alias))throw new PlanningValidationException("Alias requiere CAS válido y correspondencia química verificada.");Reason(alias.Source);
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await Run(c,tx,"INSERT INTO biblioteca.aliases(cas,alias,source,actor) VALUES(@cas,@alias,@source,@a) ON CONFLICT DO NOTHING",ct,("cas",alias.Cas),("alias",alias.Alias.Trim()),("source",alias.Source),("a",actor)).ConfigureAwait(false);
        await Event(c,tx,actor,"AliasVerified",alias.Source,null,alias,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);
    }
    public async Task<BibliotecaIssuePage> IssuesAsync(string? search,int page,int size,CancellationToken ct)
    {
        page=Math.Clamp(page,1,1000000);size=Math.Clamp(size,1,500);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);
        const string sql="""
            WITH issues AS (
              SELECT 'Evidencia: '||s.name AS source,a.reason,a.data,a.id AS ordinal FROM biblioteca.anomalies a JOIN biblioteca.sources s ON s.hash=a.source
                WHERE NOT EXISTS(SELECT 1 FROM biblioteca.entries e JOIN biblioteca.state st ON st.version=e.version
                  WHERE e.test_key=upper(regexp_replace(trim(a.data->'context'->>'testName'),'[[:space:]]+',' ','g')) AND upper(e.data->>'laboratory')='PHYSICAL')
              UNION ALL SELECT 'Ejecución: '||x.execution_id::text,'Clasificación pendiente de revisión',x.data,x.id FROM biblioteca.snapshots x
                WHERE x.id=(SELECT max(latest.id) FROM biblioteca.snapshots latest WHERE latest.execution_id=x.execution_id) AND (x.data->'resolvedPlanning'='null'::jsonb OR x.data->'resolvedPlanning'->>'planningName' LIKE 'POR %')
              UNION ALL SELECT 'Registro de Planificación: '||x.source_id::text,'Sin correspondencia válida en Biblioteca',x.after_data,x.id FROM biblioteca.legacy_snapshots x
                WHERE x.id=(SELECT max(latest.id) FROM biblioteca.legacy_snapshots latest WHERE latest.source_id=x.source_id) AND (x.after_data->'resolvedPlanning'='null'::jsonb OR x.after_data->'resolvedPlanning'->>'planningName' LIKE 'POR %')
            )
            """;
        const string filter=" WHERE strpos(lower(source||' '||reason||' '||data::text),lower(@q))>0";
        long total;await using(var cmd=Cmd(c,tx,sql+" SELECT count(*) FROM issues"+filter,("q",search??"")))total=(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        var items=new List<BibliotecaIssue>();await using(var cmd=Cmd(c,tx,sql+" SELECT source,reason,data::text FROM issues"+filter+" ORDER BY source,ordinal DESC LIMIT @take OFFSET @skip",("q",search??""),("take",size),("skip",(page-1)*size)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))items.Add(new(r.GetString(0),r.GetString(1),r.GetString(2)));
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(items,total,page,size);
    }
}
