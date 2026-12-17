using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;
using Npgsql;
using Lims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

var json=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
try
{
var cs=new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LIMS_BIBLIOTECA_DEV_CONNECTION")??throw new InvalidOperationException("Defina LIMS_BIBLIOTECA_DEV_CONNECTION para la base sintética local."));
if(cs.Host!="127.0.0.1"||cs.Port!=55441||cs.Database!="lims_biblioteca_dev")throw new InvalidOperationException("Este ejecutable solo acepta 127.0.0.1:55441/lims_biblioteca_dev. No accede a producción ni a la copia operativa.");
var command=args.ElementAtOrDefault(0)??"status";
if(command=="init")
{
    var admin=new NpgsqlConnectionStringBuilder(cs.ConnectionString){Database="postgres"};await using var c=new NpgsqlConnection(admin.ConnectionString);await c.OpenAsync();
    await using var check=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_database WHERE datname='lims_biblioteca_dev')",c);
    if(await check.ExecuteScalarAsync() is not true){await using var create=new NpgsqlCommand("CREATE DATABASE lims_biblioteca_dev",c);await create.ExecuteNonQueryAsync();}
}
await using var database=new PlanningDatabase(cs.ConnectionString);var library=new PostgresBiblioteca(database);
if(command=="init")
{
    await using(var c=await database.Source.OpenConnectionAsync())
    {
        await using var exists=new NpgsqlCommand("SELECT to_regclass('planning.executions') IS NOT NULL",c);
        if(await exists.ExecuteScalarAsync() is not true)
        {
            var sql="CREATE TABLE public.usuarios(id integer PRIMARY KEY,nombre text,activo boolean); INSERT INTO public.usuarios VALUES(1,'Validación sintética Biblioteca',true);"+
                PlanningSchema.Sql+PlanningNotesSchema.Sql+PlanningControlsSchema.Sql+PlanningOfficialSchema.Sql+PlanningReviewSchema.Sql+PlanningIdentitySchema.Sql+PlanningIdentitySchema.AccessSql+ReportListSchema.Sql+ReportScheduleSchema.Sql+ReportClosureSchema.Sql+
                await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"SyntheticReact.sql"))+ReactPlanningSchema.Sql;
            await using var setup=new NpgsqlCommand(sql,c);await setup.ExecuteNonQueryAsync();
        }
        await using var schema=new NpgsqlCommand(BibliotecaSchema.Sql,c);await schema.ExecuteNonQueryAsync();
    }
    await using var identity=new PlanningIdentityDatabase(cs.ConnectionString);await identity.RegisterActorAsync(database,1,default);
    var path=args.ElementAtOrDefault(1)??throw new InvalidOperationException("Indique el ZIP proporcionado.");var imported=await library.ImportBundleAsync(await File.ReadAllBytesAsync(path),Path.GetFileName(path),1,default);
    await library.ActivateAsync(new(true,"Activación exclusiva en base sintética de desarrollo"),1,default);
    Console.WriteLine(JsonSerializer.Serialize(imported,json));
}
else if(command=="evidence")
{
    var path=args.ElementAtOrDefault(1)??throw new InvalidOperationException("Indique CSV/XLSX acreditado.");var kind=args.ElementAtOrDefault(2)??"RESULTADO_AFIRM";
    Console.WriteLine(JsonSerializer.Serialize(await library.ImportEvidenceAsync(await File.ReadAllBytesAsync(path),Path.GetFileName(path),kind,1,default),json));
}
else if(command=="demo")
{
    var store=new PostgresPlanningStore(database);var run=Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    var rows=new List<PlanningSourceRow>();
    foreach(var (suffix,test) in new[]{("OPEN","Nickel Release"),("CLOSED","Nickel Spot Test"),("UNKNOWN","SYNTHETIC UNKNOWN")})
    {
        var job="SYNTH"+run+suffix;rows.Add(new("Summary","S",rows.Count+2,job,null,new("Synthetic Buyer","Synthetic Vendor","Regular",new(2026,12,17),new(2027,1,15),null,null,null),"{}",suffix=="CLOSED"?new(SampleStatus:"Report Closed"):null));
        rows.Add(new("Report List","R",rows.Count+2,job,test,null,"{}"));
    }
    var input=new PlanningImportInput(new("Noon",new(2026,12,17),"HtmlReact"),[1],[2],"synthetic-summary.xlsx","synthetic-report.xlsx",Guid.NewGuid().ToString("N"),[],rows,[]);
    var preview=await store.PreviewAsync(input,1,default);await store.ConfirmAsync(preview.Id,1,default);
    var open=(await store.ReportListAsync(new(Search:"SYNTH"+run,View:"All"),default)).Items;
    var resolution=await library.ResolveAsync(new("SYNTHFAN"+run,"A","Determination of Phthalates","CPSC-CH-C1001-09.4 Modified","FANATICS"));
    var result=new{database="lims_biblioteca_dev",classifier="PostgreSQL Biblioteca",preview.Id,preview.NewTests,reportList=open.Select(r=>new{r.Execution.Job,r.Execution.OriginalTest,r.Execution.Equivalence,r.Execution.Laboratory}),fanatics=resolution,openJobDifferences=await library.RecalculateOpenAsync(new("Vista previa de actualización de todos los abiertos sintéticos"),1,default)};
    var output=args.ElementAtOrDefault(1);var text=JsonSerializer.Serialize(result,json);if(output is not null){Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);await File.WriteAllTextAsync(output,text);}else Console.WriteLine(text);
}
else if(command=="status")Console.WriteLine(JsonSerializer.Serialize(await library.QueryAsync(null,1,1,default),json));
else if(command=="metrics")
{
    await using var c=await database.Source.OpenConnectionAsync();await using var cmd=new NpgsqlCommand("SELECT jsonb_build_object('database',current_database(),'active_names',(SELECT count(*) FROM biblioteca.entries e JOIN biblioteca.state s ON s.version=e.version),'method_variants',(SELECT count(*) FROM biblioteca.references r JOIN biblioteca.state s ON s.version=r.version WHERE r.kind='metodo'),'reference_panels',(SELECT count(*) FROM biblioteca.references r JOIN biblioteca.state s ON s.version=r.version WHERE r.kind='panel'),'evidence_sources',(SELECT count(*) FROM biblioteca.sources),'observations',(SELECT count(*) FROM biblioteca.observations),'observed_cas_sets',(SELECT count(DISTINCT signature) FROM biblioteca.observations),'independent_reports',(SELECT count(DISTINCT report_base) FROM biblioteca.observations),'review_cases',(SELECT count(*) FROM biblioteca.anomalies),'snapshots',(SELECT count(*) FROM biblioteca.snapshots))::text",c);
    var text=(string)(await cmd.ExecuteScalarAsync())!;var output=args.ElementAtOrDefault(1);if(output is null)Console.WriteLine(text);else await File.WriteAllTextAsync(output,text);
}
else if(command=="cases")
{
    var requests=new[]{new ReportTestRequest("GUAT26027660","Cd","Total Cadmium","REACH Annex XVII"),new ReportTestRequest("GUAT26027660","Hg","Total Mercury","REACH Annex XVII"),new ReportTestRequest("GUAT26027660","Pb-substrate","Total Lead Content in Substrate Materials","CPSC-CH-E1001-08.3"),new ReportTestRequest("GUAT26027660","Pb-coating","Total Lead Content in Surface Coatings","CPSC-CH-E1003-09.1"),new ReportTestRequest("GUAT26027777","O5","Determination of Bisphenols",Buyer:"O5 GROUP")};
    var results=new List<BibliotecaResolution>();foreach(var request in requests)results.Add(await library.ResolveAsync(request));var text=JsonSerializer.Serialize(results,json);
    var output=args.ElementAtOrDefault(1);if(output is null)Console.WriteLine(text);else await File.WriteAllTextAsync(output,text);
}
else if(command=="compare")
{
    var path=args.ElementAtOrDefault(1)??throw new InvalidOperationException("Indique el CSV anterior para comparación.");var output=args.ElementAtOrDefault(2)??throw new InvalidOperationException("Indique el archivo JSON de diferencias.");
    var old=BibliotecaFiles.Csv(await File.ReadAllBytesAsync(path));if(old.Any(r=>!r.ContainsKey("nombre_prueba_plan")))throw new PlanningValidationException("La comparación requiere nombre_prueba_plan del mapa anterior.");
    var entries=new List<BibliotecaEntry>();var page=1;BibliotecaPage result;do{result=await library.QueryAsync(null,page++,500,default);entries.AddRange(result.Items);}while(entries.Count<result.Total);
    var byName=old.ToLookup(r=>BibliotecaEngine.Key(BibliotecaFiles.Get(r,"test_name_tecnico","nombre_tecnico")),StringComparer.Ordinal);
    var differences=entries.Select(e=>new{e.Code,e.TestName,e.PlanningName,e.Laboratory,previous=byName[BibliotecaEngine.Key(e.TestName)].Select(r=>new{name=r["nombre_prueba_plan"],laboratory=r.GetValueOrDefault("lab")}).Distinct().ToArray()})
        .Where(e=>e.previous.Length!=1||e.previous[0].name!=e.PlanningName||e.previous[0].laboratory!=e.Laboratory).ToArray();
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new{source=Path.GetFileName(path),field="nombre_prueba_plan",oldRows=old.Count,libraryNames=entries.Count,differences},json));
    Console.WriteLine(JsonSerializer.Serialize(new{oldRows=old.Count,libraryNames=entries.Count,changedOrNew=differences.Length},json));
}
else if(command=="export-sql")
{
    var output=args.ElementAtOrDefault(1)??throw new InvalidOperationException("Indique el archivo SQL de desarrollo.");
    await File.WriteAllTextAsync(output,"-- Solo desarrollo. Usar la migración EF oficial al desplegar.\nBEGIN;\nDO $$ BEGIN IF current_database() NOT LIKE 'lims_biblioteca_%' AND current_database() NOT LIKE 'lims_planning_ci_%' THEN RAISE EXCEPTION 'Solo base aislada Biblioteca/CI'; END IF; IF to_regclass('planning.executions') IS NULL THEN RAISE EXCEPTION 'Falta Planning'; END IF; END $$;\n"+BibliotecaSchema.Sql+"\nCOMMIT;\n");
}
else if(command=="export-ef-sql")
{
    var output=args.ElementAtOrDefault(1)??throw new InvalidOperationException("Indique el script de migración EF.");
    await using var context=new LimsDbContext(new DbContextOptionsBuilder<LimsDbContext>().UseNpgsql(cs.ConnectionString).Options);
    const string target="20261217120000_AddBibliotecaEvidence";
    var previous=context.GetService<IMigrationsAssembly>().Migrations.Keys.Where(k=>string.CompareOrdinal(k,target)<0).Order(StringComparer.Ordinal).Last();
    var script=context.GetService<IMigrator>().GenerateScript(previous,target,MigrationsSqlGenerationOptions.Idempotent);
    const string preflight="""
        -- GENERATED BY EF CORE: only AddBibliotecaEvidence, no host-module migrations.
        -- NOT EXECUTED ON PRODUCTION. Review the API's effective Planning connection first.
        DO $biblioteca_preflight$ BEGIN
          IF current_setting('server_version_num')::integer<150000 THEN RAISE EXCEPTION 'PostgreSQL 15+ requerido'; END IF;
          IF to_regclass('planning.executions') IS NULL OR to_regclass('planning.actors') IS NULL THEN RAISE EXCEPTION 'Falta esquema base Planning'; END IF;
          IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN RAISE EXCEPTION 'Falta historial EF; investigar antes de migrar'; END IF;
          IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261214120000_AddExecutionWorkflows') THEN RAISE EXCEPTION 'Instale primero la actualización Planning de Cierres/Gestiones'; END IF;
        END $biblioteca_preflight$;

        """;
    await File.WriteAllTextAsync(output,preflight+script);
}
else throw new InvalidOperationException("Comandos: init ZIP | evidence CSV/XLSX ORIGEN | demo [archivo.json] | status");
}
catch(Exception e)when(e is InvalidOperationException or PlanningValidationException or IOException or NpgsqlException)
{Console.Error.WriteLine("Biblioteca: "+e.Message);Environment.ExitCode=1;}
