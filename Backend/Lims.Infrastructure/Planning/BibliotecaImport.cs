using System.IO.Compression;
using System.Text;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresBiblioteca
{
    private static readonly string[] NameColumns=["codigo_origen","nombre_tecnico","planificacion","laboratorio","aprobado"];
    private static byte[] ZipBytes(ZipArchive zip,string name)
    {
        var matches=zip.Entries.Where(e=>e.Name==name).ToArray();if(matches.Length!=1||matches[0].Length>64*1024*1024)throw new PlanningValidationException("Archivo ZIP ausente, repetido o demasiado grande: "+name);
        using var source=matches[0].Open();using var output=new MemoryStream();source.CopyTo(output);return output.ToArray();
    }
    public Task<BibliotecaImportResult> ImportBundleAsync(byte[] bytes,string name,int actor,CancellationToken ct)=>ImportBundleCore(bytes,name,actor,null,ct);
    public Task<BibliotecaImportResult> ImportReviewedBundleAsync(byte[] bytes,string name,int actor,string reviewToken,CancellationToken ct)=>ImportBundleCore(bytes,name,actor,reviewToken,ct);
    private static string BundleToken(byte[] bytes,string state)=>BibliotecaEngine.Hash(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))+"|"+state);
    public async Task<BibliotecaBundlePreview> PreviewBundleAsync(byte[] bytes,CancellationToken ct)
    {
        using var memory=new MemoryStream(bytes);using var zip=new ZipArchive(memory,ZipArchiveMode.Read);using var nested=new MemoryStream(zip.Entries.Any(e=>e.Name=="00_BIBLIOTECA_ORIGINAL.zip")?ZipBytes(zip,"00_BIBLIOTECA_ORIGINAL.zip"):bytes);using var original=new ZipArchive(nested,ZipArchiveMode.Read);
        var names=BibliotecaFiles.Csv(ZipBytes(original,"Catalogo_Nombres_IMPORTAR.csv"));
        _=BibliotecaFiles.Csv(ZipBytes(original,"Catalogo_Metodos_IMPORTAR.csv"));_=BibliotecaFiles.Csv(ZipBytes(original,"Catalogo_Analitos_IMPORTAR.csv"));_=BibliotecaFiles.Csv(ZipBytes(original,"Catalogo_Paneles_IMPORTAR.csv"));
        if(names.Any(r=>NameColumns.Any(k=>!r.ContainsKey(k)))||names.DistinctBy(r=>r["codigo_origen"]).Count()!=names.Count)throw new PlanningValidationException("Catálogo de nombres incompleto o repetido.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct).ConfigureAwait(false);var data=await Load(c,tx,ct).ConfigureAwait(false);
        var previous=data.Entries.ToDictionary(e=>e.Code,StringComparer.Ordinal);var incoming=names.ToDictionary(r=>r["codigo_origen"],StringComparer.Ordinal);var differences=new List<BibliotecaEntryChange>();var added=0;var removed=0;
        foreach(var row in names)
        {
            previous.TryGetValue(row["codigo_origen"],out var old);if(old is null)added++;
            if(old is null||(old.TestName,old.PlanningName,old.Laboratory)!=(row["nombre_tecnico"],row["planificacion"],row["laboratorio"]))differences.Add(new(row["codigo_origen"],row["nombre_tecnico"],old?.PlanningName,old?.Laboratory,row["planificacion"],row["laboratorio"]));
        }
        foreach(var old in data.Entries.Where(e=>!incoming.ContainsKey(e.Code))){removed++;differences.Add(new(old.Code,old.TestName,old.PlanningName,old.Laboratory,null,null));}
        var token=BundleToken(bytes,await StateToken(c,tx,ct).ConfigureAwait(false));await tx.CommitAsync(ct).ConfigureAwait(false);return new(token,data.Version,names.Count,added,removed,differences.Count-added-removed,differences);
    }
    private async Task<BibliotecaImportResult> ImportBundleCore(byte[] bytes,string name,int actor,string? expectedToken,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bytes);var fingerprint=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        using var memory=new MemoryStream(bytes);using var outer=new ZipArchive(memory,ZipArchiveMode.Read);
        var nested=outer.Entries.Any(e=>e.Name=="00_BIBLIOTECA_ORIGINAL.zip");
        using var originalMemory=new MemoryStream(nested?ZipBytes(outer,"00_BIBLIOTECA_ORIGINAL.zip"):bytes);using var original=new ZipArchive(originalMemory,ZipArchiveMode.Read);
        // Parse and validate all four CSVs before publishing anything. No external SQL is executed.
        var nameBytes=ZipBytes(original,"Catalogo_Nombres_IMPORTAR.csv");var methodBytes=ZipBytes(original,"Catalogo_Metodos_IMPORTAR.csv");var analyteBytes=ZipBytes(original,"Catalogo_Analitos_IMPORTAR.csv");var panelBytes=ZipBytes(original,"Catalogo_Paneles_IMPORTAR.csv");
        fingerprint=BibliotecaEngine.Hash(string.Join('|',new[]{nameBytes,methodBytes,analyteBytes,panelBytes}.Select(b=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b)))));
        var names=BibliotecaFiles.Csv(nameBytes);var methods=BibliotecaFiles.Csv(methodBytes);var analytes=BibliotecaFiles.Csv(analyteBytes);var panels=BibliotecaFiles.Csv(panelBytes);
        foreach(var row in names)if(NameColumns.Any(k=>!row.ContainsKey(k))||string.IsNullOrWhiteSpace(row["codigo_origen"])||string.IsNullOrWhiteSpace(row["nombre_tecnico"]))throw new PlanningValidationException("Catálogo de nombres incompleto.");
        if(names.Count==0||names.DistinctBy(r=>r["codigo_origen"]).Count()!=names.Count||names.DistinctBy(r=>BibliotecaEngine.Key(r["nombre_tecnico"])).Count()!=names.Count)throw new PlanningValidationException("Nombres/códigos vacíos o repetidos; no se publicó el lote.");
        var codes=names.Select(r=>r["codigo_origen"]).ToHashSet(StringComparer.Ordinal);
        foreach(var row in methods.Concat(analytes))if(!codes.Contains(row.GetValueOrDefault("codigo_origen")??""))throw new PlanningValidationException("Método o analito sin nombre de origen.");
        foreach(var row in methods)if(!row.ContainsKey("metodo_literal")||!row.ContainsKey("detalle_literal"))throw new PlanningValidationException("CSV de métodos incompleto.");
        foreach(var row in analytes)if(!row.ContainsKey("cas")||!row.ContainsKey("nombre_analito"))throw new PlanningValidationException("CSV de analitos incompleto.");
        foreach(var row in panels)if(!row.ContainsKey("panel_codigo")||!row.ContainsKey("cas_observados"))throw new PlanningValidationException("CSV de paneles incompleto.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        await using(var previous=Cmd(c,tx,"SELECT id FROM biblioteca.versions WHERE fingerprint=@f",("f",fingerprint)))
        if(await previous.ExecuteScalarAsync(ct).ConfigureAwait(false) is long old){await tx.CommitAsync(ct).ConfigureAwait(false);return new(old,names.Count,methods.Count,analytes.Count,panels.Count,0,0,true);}
        if(expectedToken is not null&&expectedToken!=BundleToken(bytes,await StateToken(c,tx,ct).ConfigureAwait(false)))throw new PlanningConflictException("Cambió el archivo o la Biblioteca después de revisar; vuelva a comparar las diferencias.");
        long version;await using(var cmd=Cmd(c,tx,"INSERT INTO biblioteca.versions(fingerprint,actor,reason) VALUES(@f,@a,@why) RETURNING id",("f",fingerprint),("a",actor),("why","Biblioteca importada: "+name)))version=(long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        await using(var batch=new NpgsqlBatch(c,tx))
        {
            foreach(var row in names)
            {
                var entry=new BibliotecaEntry(row["codigo_origen"],row["nombre_tecnico"],row["planificacion"],row["laboratorio"],version,"VALIDACION_TECNICA_PENDIENTE","ACTIVO_DESARROLLO",Encode(row));
                var cmd=new NpgsqlBatchCommand("INSERT INTO biblioteca.entries(version,code,test_key,data) VALUES($1,$2,$3,$4::jsonb)");cmd.Parameters.AddWithValue(version);cmd.Parameters.AddWithValue(entry.Code);cmd.Parameters.AddWithValue(BibliotecaEngine.Key(entry.TestName));cmd.Parameters.AddWithValue(Encode(entry));batch.BatchCommands.Add(cmd);
            }
            foreach(var (kind,rows) in new[]{("metodo",methods),("analito",analytes),("panel",panels)})foreach(var row in rows)
            {
                var cmd=new NpgsqlBatchCommand("INSERT INTO biblioteca.references(version,kind,code,data) VALUES($1,$2,$3,$4::jsonb)");cmd.Parameters.AddWithValue(version);cmd.Parameters.AddWithValue(kind);cmd.Parameters.AddWithValue(row.GetValueOrDefault("codigo_origen")??row["panel_codigo"]);cmd.Parameters.AddWithValue(Encode(row));batch.BatchCommands.Add(cmd);
            }
            await batch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        var rejected=0;
        foreach(var panel in panels)
        {
            var cas=panel["cas_observados"].Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(cas.Length==0||cas.Any(a=>!BibliotecaEngine.ValidCas(a))){rejected++;continue;}
            await Profile(c,tx,cas.Select(a=>new BibliotecaCas(a,a,Encode(panel),"REFERENCIA_NO_APROBADA")).ToArray(),ct).ConfigureAwait(false);
        }
        var observationCount=0;
        foreach(var target in new[]{"Total Cadmium","Total Mercury"})
        {
            var rule=new BibliotecaClassificationRule(target,"HMT","CHEMICAL","Excepción contextual confirmada en Biblioteca para GUAT26027660; no generalizar REACH.","REACH Annex XVII",ReportNo:"GUAT26027660");
            await Run(c,tx,"INSERT INTO biblioteca.classification_rules(data,actor) VALUES(@data::jsonb,@a)",ct,("data",Encode(rule)),("a",actor)).ConfigureAwait(false);
        }
        if(nested)
        {
            var evidence=ZipBytes(outer,"03_EVIDENCIA_FANATICS_CAS_POR_REPORTE.csv");
            var observations=BibliotecaFiles.Evidence(evidence,"RESULTADO_AFIRM");
            (observationCount,_,_)=await Ingest(c,tx,evidence,"03_EVIDENCIA_FANATICS_CAS_POR_REPORTE.csv",observations,actor,true,ct).ConfigureAwait(false);
            var declaredReference=BibliotecaFiles.Csv(ZipBytes(outer,"04_PERFILES_FANATICS_RESUMEN.csv")).Single(r=>r["num_cas"]=="24");
            var referenceCas=declaredReference["cas_separados_por_punto_y_coma"].Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            var referenceSignature=BibliotecaEngine.Signature(referenceCas);
            if(referenceSignature!=declaredReference["firma_sha256"])throw new PlanningValidationException("La firma del panel FANATICS de referencia no coincide con sus CAS.");
            var reference=observations.Where(o=>BibliotecaEngine.Key(o.Context.Buyer)=="FANATICS"&&BibliotecaEngine.Key(o.Context.TestName)=="DETERMINATION OF PHTHALATES"&&BibliotecaEngine.Method(o.Context.TestMethod)=="CPSC-CH-C1001-09.4 MODIFIED")
                .Select(o=>o.Cas).FirstOrDefault(a=>BibliotecaEngine.Signature(a.Select(c=>c.Cas))==referenceSignature)??throw new PlanningValidationException("Falta evidencia del conjunto CAS exacto de referencia FANATICS.");
            var signature=await Profile(c,tx,reference,ct).ConfigureAwait(false);
            var decision=new BibliotecaDecision(signature,"Determination of Phthalates","FANATICS","CPSC-CH-C1001-09.4 Modified",null,null,"REFERENCIA","Referencia de 24 CAS autorizada por usuario; no son parámetros solicitados ni resultados.");
            await Run(c,tx,"INSERT INTO biblioteca.decisions(signature,data,actor) VALUES(@s,@data::jsonb,@a)",ct,("s",signature),("data",Encode(decision)),("a",actor)).ConfigureAwait(false);
            await Run(c,tx,"INSERT INTO biblioteca.references(version,kind,code,data) VALUES(@v,'package_knowledge','FANATICS',@data::jsonb)",ct,("v",version),("data",Encode(BibliotecaFiles.Csv(ZipBytes(outer,"05_PAQUETES_DECLARADOS_POR_USUARIO.csv"))))).ConfigureAwait(false);
        }
        await Run(c,tx,"UPDATE biblioteca.state SET version=@v WHERE id=1",ct,("v",version)).ConfigureAwait(false);
        await Event(c,tx,actor,"CatalogueImported","Cuatro CSV completos, evidencia técnica pendiente",null,new{version,names=names.Count,methods=methods.Count,analytes=analytes.Count,panels=panels.Count,rejected},ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);return new(version,names.Count,methods.Count,analytes.Count,panels.Count,observationCount,rejected,false);
    }
    private static async Task<string> Profile(NpgsqlConnection c,NpgsqlTransaction tx,IReadOnlyList<BibliotecaCas> cas,CancellationToken ct)
    {
        if(cas.Count==0||cas.Any(a=>!BibliotecaEngine.ValidCas(a.Cas)))throw new PlanningValidationException("Perfil sin CAS válidos. Las familias sin CAS se conservan como evidencia, no como sustancias inventadas.");
        var signature=BibliotecaEngine.Signature(cas.Select(a=>a.Cas));
        await Run(c,tx,"INSERT INTO biblioteca.profiles(signature,cas) VALUES(@s,@cas::jsonb) ON CONFLICT DO NOTHING",ct,("s",signature),("cas",Encode(cas.DistinctBy(a=>a.Cas).OrderBy(a=>a.Cas,StringComparer.Ordinal)))).ConfigureAwait(false);return signature;
    }
    private static async Task<(int Observations,int Rejected,bool AlreadyImported)> Ingest(NpgsqlConnection c,NpgsqlTransaction tx,byte[] bytes,string name,IReadOnlyList<BibliotecaObservation> observations,int actor,bool strictCas,CancellationToken ct)
    {
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        await using(var exists=Cmd(c,tx,"SELECT EXISTS(SELECT 1 FROM biblioteca.sources WHERE hash=@hash)",("hash",hash)))if(await exists.ExecuteScalarAsync(ct).ConfigureAwait(false) is true)return (0,0,true);
        await Run(c,tx,"INSERT INTO biblioteca.sources(hash,name,kind,actor) VALUES(@hash,@name,'EVIDENCIA',@a)",ct,("hash",hash),("name",Path.GetFileName(name)),("a",actor)).ConfigureAwait(false);
        var accepted=0;var rejected=0;
        foreach(var observation in observations)
        {
            if(observation.SourceType=="TEST_METHOD_DETAIL")
            {
                var contextHash=BibliotecaEngine.Hash(Encode(observation.Context));
                await using(var cmd=Cmd(c,tx,"WITH added AS (INSERT INTO biblioteca.method_context(hash,source,report_base,data) VALUES(@h,@s,@base,@data::jsonb) ON CONFLICT DO NOTHING RETURNING hash) SELECT count(*) FROM added",("h",contextHash),("s",hash),("base",BibliotecaEngine.BaseReport(observation.Context.ReportNo)),("data",Encode(observation))))accepted+=Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false),System.Globalization.CultureInfo.InvariantCulture);
                await Run(c,tx,"INSERT INTO biblioteca.context_sources(context_hash,source,row_reference) VALUES(@h,@s,@row) ON CONFLICT DO NOTHING",ct,("h",contextHash),("s",hash),("row",observation.SourceRow)).ConfigureAwait(false);continue;
            }
            if(observation.SourceType is not ("RESULTADO_AFIRM" or "PARAMETROS_TIPS" or "CONFIRMACION_LAB"))throw new PlanningValidationException("No se entrena con propuestas o predicciones.");
            if(observation.Cas.Count==0){await Run(c,tx,"INSERT INTO biblioteca.anomalies(source,reason,data) VALUES(@s,'Sin CAS: cobertura desconocida; no es panel de cero sustancias',@data::jsonb)",ct,("s",hash),("data",Encode(observation))).ConfigureAwait(false);rejected++;continue;}
            if(observation.Cas.Any(a=>!BibliotecaEngine.ValidCas(a.Cas)))
            {
                if(strictCas)throw new PlanningValidationException("CAS inválido en "+observation.Context.ReportNo+". Lote revertido.");
                await Run(c,tx,"INSERT INTO biblioteca.anomalies(source,reason,data) VALUES(@s,'CAS inválido: observación completa excluida del aprendizaje',@data::jsonb)",ct,("s",hash),("data",Encode(observation))).ConfigureAwait(false);rejected++;continue;
            }
            var signature=await Profile(c,tx,observation.Cas,ct).ConfigureAwait(false);var r=observation.Context;
            var identity=BibliotecaEngine.Hash(Encode(new{report=BibliotecaEngine.Key(r.ReportNo),sample=BibliotecaEngine.Key(r.LineId),test=BibliotecaEngine.Key(r.TestName),method=BibliotecaEngine.Method(r.TestMethod),preparation=BibliotecaEngine.Key(r.Preparation),edition=BibliotecaEngine.Key(r.MethodEdition),buyer=BibliotecaEngine.Key(r.Buyer),vendor=BibliotecaEngine.Key(r.Vendor),matrix=BibliotecaEngine.Key(r.Matrix),package=BibliotecaEngine.Key(r.PackageCode),observation.SourceType,signature}));
            await using(var cmd=Cmd(c,tx,"WITH added AS (INSERT INTO biblioteca.observations(hash,report_base,test_key,method_key,buyer_key,data,signature) VALUES(@hash,@base,@test,@method,@buyer,@data::jsonb,@s) ON CONFLICT DO NOTHING RETURNING hash) SELECT count(*) FROM added",
                ("hash",identity),("base",BibliotecaEngine.BaseReport(r.ReportNo)),("test",BibliotecaEngine.Key(r.TestName)),("method",BibliotecaEngine.Method(r.TestMethod)),("buyer",BibliotecaEngine.Key(r.Buyer)),("data",Encode(observation)),("s",signature)))accepted+=Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false),System.Globalization.CultureInfo.InvariantCulture);
            await Run(c,tx,"INSERT INTO biblioteca.observation_sources(observation,source,row_reference) VALUES(@hash,@source,@row) ON CONFLICT DO NOTHING",ct,("hash",identity),("source",hash),("row",observation.SourceRow)).ConfigureAwait(false);
        }
        await Event(c,tx,actor,"EvidenceImported","Evidencia acreditada; predicciones excluidas",null,new{hash,name,accepted,rejected},ct).ConfigureAwait(false);return (accepted,rejected,false);
    }
    public async Task<BibliotecaImportResult> ImportEvidenceAsync(byte[] bytes,string name,string kind,int actor,CancellationToken ct)
    {
        var observations=name.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)?BibliotecaFiles.EvidenceRows(BibliotecaFiles.Xlsx(bytes,ct),kind):BibliotecaFiles.Evidence(bytes,kind);await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        var result=await Ingest(c,tx,bytes,name,observations,actor,!name.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase),ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);return new(0,0,0,0,0,result.Observations,result.Rejected,result.AlreadyImported);
    }
    public async Task DecidePanelAsync(BibliotecaDecision decision,IReadOnlyList<BibliotecaCas>? cas,int actor,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(decision);Reason(decision.Reason);if(decision.Decision is not ("APROBADO" or "REFERENCIA" or "RECHAZADO" or "REVOCADO")||string.IsNullOrWhiteSpace(decision.TestName))throw new PlanningValidationException("Decisión o ensayo inválido.");
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);await Run(c,tx,"SELECT pg_advisory_xact_lock(17122026)",ct).ConfigureAwait(false);
        if(cas is not null&&await Profile(c,tx,cas,ct).ConfigureAwait(false)!=decision.Signature)throw new PlanningValidationException("La firma no corresponde al conjunto CAS.");
        await Run(c,tx,"INSERT INTO biblioteca.decisions(signature,data,actor) VALUES(@s,@data::jsonb,@a)",ct,("s",decision.Signature),("data",Encode(decision)),("a",actor)).ConfigureAwait(false);
        await Event(c,tx,actor,"PanelDecision",decision.Reason,null,decision,ct).ConfigureAwait(false);await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
