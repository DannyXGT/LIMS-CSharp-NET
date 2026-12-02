using System.Diagnostics;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;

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
public sealed partial class PlanningPostgresTests
{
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
