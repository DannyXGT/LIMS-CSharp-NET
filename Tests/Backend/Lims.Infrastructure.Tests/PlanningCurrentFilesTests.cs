using System.Diagnostics;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;
using Npgsql;

namespace Lims.Infrastructure.Tests;

public sealed class ExplicitImportWorkbooksFactAttribute : FactAttribute
{
    public ExplicitImportWorkbooksFactAttribute()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"))||
            !File.Exists(Environment.GetEnvironmentVariable("LIMS_IMPORT_SUMMARY"))||!File.Exists(Environment.GetEnvironmentVariable("LIMS_IMPORT_REPORT")))
            Skip="Requiere los dos XLSX explícitos y PostgreSQL CI local aislado.";
    }
}
public sealed class ExplicitReactSnapshotFactAttribute : FactAttribute
{
    private static readonly string[] RequiredFiles=["LIMS_IMPORT_SUMMARY","LIMS_IMPORT_REPORT","LIMS_IMPORT_SNAPSHOT","LIMS_IMPORT_REFERENCE"];
    public ExplicitReactSnapshotFactAttribute()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"))||
            RequiredFiles.Any(name=>!File.Exists(Environment.GetEnvironmentVariable(name))))
            Skip="Requiere los XLSX, la instantánea de solo lectura y el resultado del lector React en PostgreSQL CI aislado.";
    }
}
public sealed partial class PlanningPostgresTests
{
    [ExplicitReactSnapshotFact]
    public async Task ExplicitWorkbooksMatchReactIncrementalProjectionWithTheSameReadOnlySnapshot()
    {
        var snapshotPath=Environment.GetEnvironmentVariable("LIMS_IMPORT_SNAPSHOT");
        var referencePath=Environment.GetEnvironmentVariable("LIMS_IMPORT_REFERENCE");
        Assert.NotNull(snapshotPath);Assert.NotNull(referencePath);
        var summary=Environment.GetEnvironmentVariable("LIMS_IMPORT_SUMMARY")!;var report=Environment.GetEnvironmentVariable("LIMS_IMPORT_REPORT")!;
        var input=PlanningImportReader.Read(Path.GetFileName(summary),await File.ReadAllBytesAsync(summary),Path.GetFileName(report),await File.ReadAllBytesAsync(report),new("Noon",new(2026,12,2),"HtmlReact"));
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql+"CREATE TABLE public.planificacion_nombre(id bigint PRIMARY KEY,nombre_planificacion text);");
        using var snapshot=JsonDocument.Parse(await File.ReadAllTextAsync(snapshotPath));
        await using(var connection=new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db.ConnectionString){Pooling=false}.ConnectionString))
        {
            await connection.OpenAsync();
            foreach(var (table,columns) in new[]{
                ("planificacion_nombre","id,nombre_planificacion"),
                ("planificacion_test_map","id,nombre_tecnico,nombre_planificacion,lab,activo,planificacion_nombre_id"),
                ("planificacion_no_programar","tecnico_norm"),
                ("planificacion_activa","id,job_prueba,jobs,report_no,prueba,nombre_prueba_plan,test_name_tecnico,laboratorio,lab,fecha_ingreso,reg_date,due_date,delivery_date"),
                ("planificacion_archivada","id,job_prueba,archived_reason")})
            {
                if(!snapshot.RootElement.TryGetProperty(table,out var rows))continue;
                await using var cmd=new NpgsqlCommand($"INSERT INTO public.{table}({columns}) SELECT {columns} FROM jsonb_populate_recordset(NULL::public.{table},@rows::jsonb)",connection);
                cmd.Parameters.AddWithValue("rows",rows.GetRawText());await cmd.ExecuteNonQueryAsync();
                if(columns.StartsWith("id,",StringComparison.Ordinal)&&table!="planificacion_nombre")
                    await db.Sql($"SELECT setval(pg_get_serial_sequence('public.{table}','id'),greatest(coalesce((SELECT max(id) FROM public.{table}),0),1))");
            }
        }
        var preview=await db.Store.PreviewAsync(input,1,default);
        var inspection=(await db.Store.InspectImportAsync(preview.Id,default))!;
        var actual=Assert.IsType<PlanningOperationalImport>(preview.Operational);
        var evidence=Environment.GetEnvironmentVariable("LIMS_IMPORT_EVIDENCE");
        if(evidence is not null)await File.WriteAllTextAsync(evidence,JsonSerializer.Serialize(new{Boundary="Actual XLSX and local read-only snapshot; disposable database only",Actual=actual,Inspection=inspection}));
        using var reference=JsonDocument.Parse(await File.ReadAllTextAsync(referencePath));var expected=reference.RootElement.GetProperty("preview");
        Assert.Equal(expected.GetProperty("new_job_prueba_count").GetInt32(),actual.NewTests);
        Assert.Equal(expected.GetProperty("new_jobs_count").GetInt32(),actual.NewJobs);
        Assert.Equal(expected.GetProperty("existing_job_prueba_count").GetInt32(),actual.ExistingTests);
        Assert.Equal(expected.GetProperty("ready_job_prueba_count").GetInt32(),actual.ReadyTests);
        Assert.Equal(expected.GetProperty("unresolved_job_prueba_count").GetInt32(),actual.PendingTests);
        Assert.Equal(expected.GetProperty("emergency_count").GetInt32(),inspection.NewEmergencies);
        Assert.DoesNotContain(inspection.Items,r=>r.Category=="SummaryWithoutReport");
        var expectedUrgencies=expected.GetProperty("emergency_items").EnumerateArray().Select(r=>r.GetProperty("job").GetString()+" - "+r.GetProperty("prueba").GetString()).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedUrgencies,inspection.Items.Where(r=>r.Category=="Emergency").Select(r=>r.Job+" - "+r.PlanningTest).Order(StringComparer.Ordinal).ToArray());
        var missing=expected.GetProperty("missing_test_maps").EnumerateArray().Select(r=>r.GetProperty("technical_name").GetString()).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(missing,inspection.Items.Where(r=>r.Category=="MissingEquivalence").Select(r=>r.OriginalTest).Order(StringComparer.Ordinal).ToArray());
        await db.Store.ConfirmAsync(preview.Id,1,default);
        Assert.Equal((long)input.Rows.Count,await db.Scalar("SELECT count(*) FROM planning.source_rows"));
        foreach(var job in new[]{"GUAT26026994","GUAT26026995"})
        {
            var visible=(await db.Store.QueryAsync(new(Search:job,Scope:"Operational"),default)).Items;
            Assert.NotEmpty(visible);Assert.All(visible,r=>Assert.NotNull(r.Equivalence));
        }
        Assert.True((await db.Store.ConfirmAsync(preview.Id,1,default)).AlreadyApplied);
    }
    [ExplicitImportWorkbooksFact]
    public async Task ExplicitWorkbooksCompletePreviewInspectionAndImportInDisposableDatabase()
    {
        var summaryPath=Environment.GetEnvironmentVariable("LIMS_IMPORT_SUMMARY")!;
        var reportPath=Environment.GetEnvironmentVariable("LIMS_IMPORT_REPORT")!;
        var timer=Stopwatch.StartNew();
        var input=PlanningImportReader.Read(Path.GetFileName(summaryPath),await File.ReadAllBytesAsync(summaryPath),
            Path.GetFileName(reportPath),await File.ReadAllBytesAsync(reportPath),new("First",new(2026,12,2),"HtmlReact"));
        var readMs=timer.ElapsedMilliseconds;
        Assert.DoesNotContain(input.Issues,i=>i.Blocking);
        await using var db=await TestDatabase.Create();
        await db.Sql(ReactFixture+ReactPlanningSchema.Sql);
        timer.Restart();
        var preview=await db.Store.PreviewAsync(input,1,default);
        var previewMs=timer.ElapsedMilliseconds;
        Assert.DoesNotContain(preview.Issues,i=>i.Blocking);
        timer.Restart();
        var inspection=(await db.Store.InspectImportAsync(preview.Id,default))!;
        var inspectMs=timer.ElapsedMilliseconds;
        timer.Restart();
        var result=await db.Store.ConfirmAsync(preview.Id,1,default);
        var confirmMs=timer.ElapsedMilliseconds;
        Assert.Equal("Applied",result.Status);
        Assert.Equal((long)input.Rows.Count,await db.Scalar("SELECT count(*) FROM planning.source_rows"));
        Assert.True((await db.Store.ConfirmAsync(preview.Id,1,default)).AlreadyApplied);
        var output=Environment.GetEnvironmentVariable("LIMS_IMPORT_EVIDENCE");
        if(output is not null)await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new{Rows=input.Rows.Count,ReadMs=readMs,PreviewMs=previewMs,InspectMs=inspectMs,ConfirmMs=confirmMs,Queue="Running"}));
        timer.Restart();
        var queue=await db.Store.ReviewWorkspaceAsync(new(Category:"SummaryWithoutReport",PageSize:20),default);
        var queueMs=timer.ElapsedMilliseconds;
        if(output is not null)await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new{
            Boundary="Actual XLSX; disposable local PostgreSQL; empty classification catalogue; no production writes",
            Summary=Path.GetFileName(summaryPath),Report=Path.GetFileName(reportPath),Rows=input.Rows.Count,
            ReadMs=readMs,PreviewMs=previewMs,InspectMs=inspectMs,ConfirmMs=confirmMs,QueueMs=queueMs,
            preview.NewJobs,preview.NewTests,MissingTests=inspection.Items.Count(i=>i.Category=="SummaryWithoutReport"),QueueCases=queue.Total
        }));
    }
}
