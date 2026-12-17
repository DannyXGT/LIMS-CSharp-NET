using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;
using Npgsql;
using Lims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    private static readonly int[] FanaticsCounts=[12,13,24];
    private static string BibliotecaBundle=>Environment.GetEnvironmentVariable("LIMS_BIBLIOTECA_BUNDLE")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","ENTREGA_CODEX_MOTOR_INVERSO_BIBLIOTECA_LIMS.zip");
    private static async Task<PostgresBiblioteca> Library(TestDatabase db)
    {
        await db.Sql(BibliotecaSchema.Sql);var library=new PostgresBiblioteca(db._database);
        var imported=await library.ImportBundleAsync(await File.ReadAllBytesAsync(BibliotecaBundle),Path.GetFileName(BibliotecaBundle),1,default);Assert.Equal(2443,imported.Names);
        await library.ActivateAsync(new(true,"Fixture sintética aislada"),1,default);return library;
    }
    [PlanningDatabaseFact]public async Task BibliotecaImports2443AtomicNamesAndThreeFanaticsSetsWithIndependentRevisionCounts()
    {
        await using var db=await TestDatabase.Create();var library=await Library(db);var page=await library.QueryAsync(null,1,5000,default);Assert.Equal(2443,page.Total);Assert.Equal(500,page.Items.Count);Assert.All(page.Items,e=>Assert.Equal("VALIDACION_TECNICA_PENDIENTE",e.EvidenceStatus));
        var result=await library.ResolveAsync(new("SYNTH-FAN","A","Determination of Phthalates","CPSC-CH-C1001-09.4 Modified","FANATICS"));
        Assert.Equal("SOLO_REFERENCIA",result.DecisionStatus);Assert.Equal(24,result.AnalitoCandidates.Count);Assert.Equal(FanaticsCounts,result.PanelAlternatives.Select(p=>p.Cas.Count).Order().ToArray());
        Assert.Equal(8,result.PanelAlternatives.Sum(p=>p.IndependentReports));Assert.Equal(9,result.PanelAlternatives.Sum(p=>p.Observations));Assert.All(result.PanelAlternatives,p=>Assert.DoesNotContain(p.Cas,c=>c.Category=="SOLICITADO"));
        var p12=result.PanelAlternatives.Single(p=>p.Cas.Count==12);var p13=result.PanelAlternatives.Single(p=>p.Cas.Count==13);Assert.Equal("605-50-5",Assert.Single(p13.Cas.Select(c=>c.Cas).Except(p12.Cas.Select(c=>c.Cas))));
        Assert.Null(result.Request.PackageCode);Assert.Equal(4,result.PanelAlternatives.Single(p=>p.Cas.Count==24).IndependentReports);
        var duplicate=await library.ImportBundleAsync(await File.ReadAllBytesAsync(BibliotecaBundle),"renamed.zip",1,default);Assert.True(duplicate.AlreadyImported);Assert.Equal(2443L,await db.Scalar("SELECT count(*) FROM biblioteca.entries"));
        await Assert.ThrowsAsync<PostgresException>(()=>db.Sql("UPDATE biblioteca.profiles SET cas='[]'"));
        await library.PublishAsync(page.Items[0].Code,new(page.Version,"NEW NAME",page.Items[0].Laboratory,"Nueva versión sintética"),1,default);Assert.Equal(4886L,await db.Scalar("SELECT count(*) FROM biblioteca.entries"));
    }
    [PlanningDatabaseFact]public async Task BibliotecaNormalImportAndReportListUsePostgresAndPublishingRequiresExplicitOpenJobUpdate()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);var library=await Library(db);
        await db.Sql("INSERT INTO public.planificacion_test_map(nombre_tecnico,nombre_planificacion,nombre_prueba_plan,lab) VALUES('Nickel Release','WRONG OLD NAME','WRONG OLD NAME','ANALYTICAL')");
        var input=ReactInput(Summary() with{Wip=Summary().Wip! with{Vendor="Synthetic Vendor"}},Report(test:"Nickel Release"));
        var preview=await db.Store.PreviewAsync(input,1,default);await db.Store.ConfirmAsync(preview.Id,1,default);
        var row=Assert.Single((await db.Store.ReportListAsync(new(),default)).Items);Assert.Equal("NICKEL RELEASE",row.Execution.Equivalence);Assert.Equal("CHEMICAL",row.Execution.Laboratory);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM biblioteca.snapshots"));
        Assert.Contains((await db.Store.QueryAsync(new(Search:"J1",Projection:"Jobs"),default)).Items,r=>r.Equivalence=="NICKEL RELEASE");
        var definition=Assert.Single((await library.QueryAsync("Nickel Release",1,500,default)).Items,e=>e.TestName=="Nickel Release");
        await library.PublishAsync(definition.Code,new(definition.Version,"NICKEL RELEASE NEW","CHEMICAL","Nueva denominación sintética"),1,default);
        Assert.Equal("NICKEL RELEASE",Assert.Single((await db.Store.ReportListAsync(new(),default)).Items).Execution.Equivalence);
        await db.Sql("UPDATE planning.executions SET equivalence='SYNTHETIC STORED LABEL'");
        var diff=await library.RecalculateOpenAsync(new("Actualizar todo JOB abierto"),1,default);Assert.True(diff.Changed>=1);Assert.False(diff.Applied);Assert.Equal("SYNTHETIC STORED LABEL",Assert.Single(diff.Differences).BeforePlanningName);
        await library.RecalculateOpenAsync(new("Actualizar todo JOB abierto",true,diff.Hash),1,default);
        Assert.Equal("NICKEL RELEASE NEW",Assert.Single((await db.Store.ReportListAsync(new(),default)).Items).Execution.Equivalence);
        await db.Sql("UPDATE planning.episodes SET official_fields='{\"sampleStatus\":\"Report Closed\"}'");
        var next=(await library.QueryAsync("Nickel Release",1,500,default)).Items.Single(e=>e.Code==definition.Code);
        await library.PublishAsync(next.Code,new(next.Version,"CLOSED MUST KEEP","CHEMICAL","No alterar cerrados"),1,default);
        var frozen=await library.RecalculateOpenAsync(new("Omitir cerrados"),1,default);Assert.Equal(0,frozen.Changed);Assert.True(frozen.ClosedSkipped>=1);
        Assert.Equal("NICKEL RELEASE NEW",await db.Scalar("SELECT equivalence FROM planning.executions"));
        var newInput=input with{Fingerprint=Guid.NewGuid().ToString("N"),Rows=input.Rows.Select(r=>r with{Job="J2"}).ToArray()};var nextPreview=await db.Store.PreviewAsync(newInput,1,default);await db.Store.ConfirmAsync(nextPreview.Id,1,default);
        var all=(await db.Store.ReportListAsync(new(View:"All"),default)).Items;Assert.Equal("CLOSED MUST KEEP",Assert.Single(all,r=>r.Execution.Job=="J2").Execution.Equivalence);Assert.Equal("NICKEL RELEASE NEW",Assert.Single(all,r=>r.Execution.Job=="J1").Execution.Equivalence);
        Assert.True((await db.Store.ConfirmAsync(preview.Id,1,default)).AlreadyApplied);
        await library.ActivateAsync(new(false,"Rollback explícito para pruebas"),1,default);Assert.False((await library.QueryAsync(null,1,10,default)).Enabled);
    }
    [PlanningDatabaseFact]public async Task BibliotecaInvalidFourthCsvRollsBackAndEvidenceRejectsInvalidCasAndPredictions()
    {
        await using var db=await TestDatabase.Create();await db.Sql(BibliotecaSchema.Sql);var library=new PostgresBiblioteca(db._database);
        using var original=new ZipArchive(new MemoryStream(await File.ReadAllBytesAsync(BibliotecaBundle)),ZipArchiveMode.Read);
        using var nestedBytes=new MemoryStream();await using(var source=original.GetEntry("00_BIBLIOTECA_ORIGINAL.zip")!.Open())await source.CopyToAsync(nestedBytes);nestedBytes.Position=0;using var nested=new ZipArchive(nestedBytes,ZipArchiveMode.Read);
        using var brokenBytes=new MemoryStream();using(var broken=new ZipArchive(brokenBytes,ZipArchiveMode.Create,true))foreach(var entry in nested.Entries.Where(e=>e.Name.Length>0))
        {await using var target=broken.CreateEntry(entry.FullName).Open();if(entry.Name=="Catalogo_Paneles_IMPORTAR.csv"){await target.WriteAsync(Encoding.UTF8.GetBytes("wrong,headers\n1,2\n"));}else{await using var source=entry.Open();await source.CopyToAsync(target);}}
        await Assert.ThrowsAsync<PlanningValidationException>(()=>library.ImportBundleAsync(brokenBytes.ToArray(),"broken.zip",1,default));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.versions"));
        using var lateFailure=new MemoryStream();using(var broken=new ZipArchive(lateFailure,ZipArchiveMode.Create,true))foreach(var entry in original.Entries)
        {
            await using var target=broken.CreateEntry(entry.FullName).Open();await using var source=entry.Open();
            if(entry.Name=="03_EVIDENCIA_FANATICS_CAS_POR_REPORTE.csv"){using var reader=new StreamReader(source);var csv=(await reader.ReadToEndAsync()).Replace("117-81-7","117-81-8",StringComparison.Ordinal);await target.WriteAsync(Encoding.UTF8.GetBytes(csv));}else await source.CopyToAsync(target);
        }
        await Assert.ThrowsAsync<PlanningValidationException>(()=>library.ImportBundleAsync(lateFailure.ToArray(),"late-failure.zip",1,default));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.entries"));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.profiles"));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.sources"));
        var bad=Encoding.UTF8.GetBytes("ReportNo,SampleId,TestName,cas\nSYNTH,A,Test,7440-43-8\n");await Assert.ThrowsAsync<PlanningValidationException>(()=>library.ImportEvidenceAsync(bad,"bad.csv","RESULTADO_AFIRM",1,default));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.sources"));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>library.ImportEvidenceAsync(bad,"pred.csv","PROPUESTO",1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>library.AddAliasAsync(new("7440-43-9","Cadmium","No validado",false),1,default));
    }
    [PlanningDatabaseFact]public async Task BibliotecaContextRulesKeepCadmiumMercuryAndLeadRequestsSeparateAndDoNotApplyOutsideScope()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);var library=await Library(db);
        var names=new[]{"Total Cadmium","Total Mercury","Total Lead Content in Substrate Materials","Total Lead Content in Surface Coatings"};
        foreach(var test in names)await library.PublishClassificationRuleAsync(new(test,test is "Total Cadmium" or "Total Mercury"?"HMT":"CADMIUM/LEAD","CHEMICAL","Regla sintética contextual verificada","SYNTHETIC METHOD:2026","Synthetic Buyer","TRIM","J1"),1,default);
        var source=new List<PlanningSourceRow>{Summary() with{Wip=Summary().Wip! with{Buyer="Synthetic Buyer",Vendor="Synthetic Vendor"}}};
        source.AddRange(names.Select((test,i)=>Report(i+2,test) with{Fields="{\"Test Method\":\"SYNTHETIC METHOD:2026\",\"Matrix\":\"TRIM\",\"Sample ID\":\"A\"}"}));
        var preview=await db.Store.PreviewAsync(ReactInput(source.ToArray()),1,default);Assert.Equal(4,preview.NewTests);await db.Store.ConfirmAsync(preview.Id,1,default);
        var rows=(await db.Store.ReportListAsync(new(View:"All"),default)).Items;Assert.Equal(4,rows.Count);Assert.Equal(2,rows.Count(r=>r.Execution.Equivalence=="HMT"));Assert.Equal(2,rows.Count(r=>r.Execution.Equivalence=="CADMIUM/LEAD"));Assert.Equal(4,rows.Select(r=>r.Execution.ExecutionId).Distinct().Count());
        var outside=await library.ResolveAsync(new("OTHER","A","Total Mercury","REACH Annex XVII","Synthetic Buyer",Matrix:"TRIM"));Assert.False(BibliotecaEngine.Operative(outside.ResolvedPlanning));Assert.Contains(outside.Warnings,w=>w.Contains("revisión",StringComparison.Ordinal));
        var known=await library.ResolveAsync(new("GUAT26027660","A","Total Mercury","REACH Annex XVII"));Assert.Equal("HMT",known.ResolvedPlanning!.PlanningName);
        var o5=await library.ResolveAsync(new("GUAT26027777","A","Determination of Bisphenols",Buyer:"O5 GROUP"));Assert.Equal("CONFLICTO",o5.DecisionStatus);Assert.Contains(o5.PanelAlternatives,p=>p.Cas.Count==4);Assert.Contains(o5.PanelAlternatives,p=>p.Cas.Any(c=>c.Cas=="1478-61-1"));Assert.DoesNotContain(o5.AnalitoCandidates,c=>c.Category=="SOLICITADO");
    }
    [PlanningDatabaseFact]public async Task BibliotecaMassUpdateHandlesConvergingLegacyNamesAndClearsUnmatchedOpenRowsWithoutTouchingResults()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);var library=await Library(db);
        await db.Sql("INSERT INTO public.planificacion_activa(job_prueba,jobs,test_name_tecnico,nombre_prueba_plan,prueba,lab,laboratorio,horario,fecha_prueba) VALUES ('J1 - OLD A','J1','Total Lead Content in Substrate Materials','OLD A','OLD A','CHEMICAL','CHEMICAL','14:25','2026-12-10'),('J1 - OLD B','J1','Total Lead Content in Surface Coatings','OLD B','OLD B','CHEMICAL','CHEMICAL','14:26','2026-12-11'),('J2 - OLD UNKNOWN','J2','SYNTHETIC UNKNOWN','OLD UNKNOWN','OLD UNKNOWN','CHEMICAL','CHEMICAL','14:27','2026-12-12')");
        var preview=await library.RecalculateOpenAsync(new("Actualizar todos los abiertos"),1,default);Assert.Equal(3,preview.Changed);Assert.Equal(1,preview.Unmatched);
        await library.RecalculateOpenAsync(new("Actualizar todos los abiertos",true,preview.Hash),1,default);
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa WHERE nombre_prueba_plan='CADMIUM/LEAD'"));Assert.Equal(3L,await db.Scalar("SELECT count(DISTINCT job_prueba) FROM public.planificacion_activa"));Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa WHERE horario IS NOT NULL AND fecha_prueba IS NOT NULL"));Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa WHERE nombre_prueba_plan IS NULL AND test_name_tecnico='SYNTHETIC UNKNOWN'"));Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM biblioteca.legacy_snapshots"));
        Assert.True((await library.IssuesAsync("SYNTHETIC UNKNOWN",1,500,default)).Total>0);
    }
    [PlanningDatabaseFact]public async Task BibliotecaIncrementalTipsTmdEvidenceAndPanelDecisionsAreAuditedAndDoNotRetrainOnCandidates()
    {
        await using var db=await TestDatabase.Create();var library=await Library(db);
        var afirm=Encoding.UTF8.GetBytes("ReportNo,SampleId,TestName,TestMethod,cas,SubstanceName\nSYNTHOBS,A,Nickel Release,,7440-02-0,Nickel\n");
        var first=await library.ImportEvidenceAsync(afirm,"afirm.csv","RESULTADO_AFIRM",1,default);Assert.Equal(1,first.Observations);Assert.True((await library.ImportEvidenceAsync(afirm,"renamed.csv","RESULTADO_AFIRM",1,default)).AlreadyImported);
        var repeatedExport=await library.ImportEvidenceAsync(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(afirm)+"\n"),"another-export.csv","RESULTADO_AFIRM",1,default);Assert.Equal(0,repeatedExport.Observations);Assert.False(repeatedExport.AlreadyImported);
        var tmd=Encoding.UTF8.GetBytes("ReportNo,SampleId,TestName,TestMethod,Buyer,Matrix\nSYNTHOBS,A,Nickel Release,EN 1811:2023,SYNTHBUYER,TRIM\n");await library.ImportEvidenceAsync(tmd,"tmd.csv","TEST_METHOD_DETAIL",1,default);
        var request=new ReportTestRequest("SYNTHNEW","A","Nickel Release","EN 1811:2023","SYNTHBUYER",Matrix:"TRIM");var result=await library.ResolveAsync(request);Assert.Equal("PROPUESTA_HISTORICA",result.DecisionStatus);Assert.Equal("7440-02-0",Assert.Single(result.AnalitoCandidates).Cas);Assert.Contains("TMD=",result.PanelAlternatives.Single().Cas.Single().Source,StringComparison.Ordinal);
        var profile=result.PanelAlternatives.Single();await library.DecidePanelAsync(new(profile.Signature,"Nickel Release","SYNTHBUYER","EN 1811:2023","TRIM",null,"APROBADO","Confirmación de laboratorio sintética"),null,1,default);Assert.Equal("REGLA_APROBADA",(await library.ResolveAsync(request)).DecisionStatus);
        var expanded=new[]{new BibliotecaCas("7440-02-0","Nickel","Laboratorio"),new BibliotecaCas("7440-43-9","Cadmium","Laboratorio")};var newSignature=BibliotecaEngine.Signature(expanded.Select(c=>c.Cas));await library.DecidePanelAsync(new(newSignature,"Nickel Release","SYNTHBUYER","EN 1811:2023","TRIM",null,"REFERENCIA","Nueva versión de cobertura sintética"),expanded,1,default);
        Assert.Equal(1L,await db.Scalar("SELECT jsonb_array_length(cas)::bigint FROM biblioteca.profiles WHERE signature='"+profile.Signature+"'"));
        await library.AddAliasAsync(new("7440-02-0","NÍQUEL VERIFICADO SINTÉTICO","Correspondencia química verificada",true),1,default);Assert.True((await library.QueryAsync("NÍQUEL VERIFICADO SINTÉTICO",1,500,default)).Total>0);
        Assert.Equal(10L,await db.Scalar("SELECT count(*) FROM biblioteca.observations"));
        var family=Encoding.UTF8.GetBytes("ReportNo,SampleId,TestName,cas\nSYNTHFAMILY,A,NPEO,NPEO\n");var held=await library.ImportEvidenceAsync(family,"family.csv","RESULTADO_AFIRM",1,default);Assert.Equal(0,held.Observations);Assert.Equal(1,held.Rejected);Assert.True((await library.IssuesAsync("NPEO",1,500,default)).Total>0);Assert.Equal(10L,await db.Scalar("SELECT count(*) FROM biblioteca.observations"));
        var physical=Encoding.UTF8.GetBytes("ReportNo,SampleId,TestName,cas\nSYNTHPHYSICAL,A,Color Fastness to Crocking,Color staining\n");await library.ImportEvidenceAsync(physical,"physical.csv","RESULTADO_AFIRM",1,default);Assert.Equal(0,(await library.IssuesAsync("SYNTHPHYSICAL",1,500,default)).Total);
        var preview=await library.PreviewBundleAsync(await File.ReadAllBytesAsync(BibliotecaBundle),default);Assert.Equal(2443,preview.Names);Assert.Equal(0,preview.Changed);Assert.Empty(preview.Differences);
    }
    [PlanningDatabaseFact]public async Task BibliotecaEfMigrationScriptRejectsMissingBaselineAndAppliesIdempotentlyToSyntheticBaseline()
    {
        await using var db=await TestDatabase.Create();var sql=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"DeploymentSql","upgrade-biblioteca.sql"));
        await Assert.ThrowsAsync<PostgresException>(()=>db.Sql(sql));Assert.Equal(DBNull.Value,await db.Scalar("SELECT to_regclass('biblioteca.state')::text"));
        // Arrange a disposable synthetic EF baseline through the provider's history API.
        // This is test setup, not an instruction to edit any server's migration history.
        await using var context=new LimsDbContext(new DbContextOptionsBuilder<LimsDbContext>().UseNpgsql(db.ConnectionString).Options);var history=context.GetService<IHistoryRepository>();
        await db.Sql(history.GetCreateIfNotExistsScript()+history.GetInsertScript(new HistoryRow("20261214120000_AddExecutionWorkflows","10.0.10")));
        await db.Sql(sql);await db.Sql(sql);Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));Assert.Equal(false,await db.Scalar("SELECT enabled FROM biblioteca.state"));Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM biblioteca.entries"));
    }
    [PlanningDatabaseFact]public async Task BibliotecaMassUpdateAdmitsPreviouslyUnclassifiedOpenExecutionThroughExistingProjection()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);
        var input=ReactInput(Summary() with{Wip=Summary().Wip! with{Vendor="Synthetic Vendor"}},Report(test:"Nickel Release"));var original=await db.Store.PreviewAsync(input,1,default);await db.Store.ConfirmAsync(original.Id,1,default);
        Assert.Empty((await db.Store.ReportListAsync(new(),default)).Items);Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa"));
        var library=await Library(db);var preview=await library.RecalculateOpenAsync(new("Actualizar todos los abiertos anteriores al catálogo"),1,default);Assert.Equal(1,preview.Changed);await library.RecalculateOpenAsync(new("Actualizar todos los abiertos anteriores al catálogo",true,preview.Hash),1,default);
        var item=Assert.Single((await db.Store.ReportListAsync(new(),default)).Items);Assert.Equal("NICKEL RELEASE",item.Execution.Equivalence);Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa"));Assert.Equal("Active",await db.Scalar("SELECT disposition FROM planning.react_execution_links"));
        Assert.Equal(original.Id,await db.Scalar("SELECT batch_id FROM planning.react_execution_links"));
    }
}
