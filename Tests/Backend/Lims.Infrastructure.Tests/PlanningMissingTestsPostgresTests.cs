using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    private static readonly string[] MissingReportSeedJobs=["MANUALJOB","IMPORTEDJOB","WAITINGJOB"];
    private static readonly string[] MissingReportExpectedJobs=["NEWJOB","WAITINGJOB"];
    [PlanningDatabaseFact]
    public async Task SummaryReviewKeepsNewAndOlderUnassignedJobsButDropsAnyAssignedJob()
    {
        await using var db=await TestDatabase.Create();var store=db.Store;
        var summaries=MissingReportSeedJobs.Select((job,i)=>Summary() with{Job=job,Row=i+2}).ToArray();
        var first=await store.PreviewAsync(Input(summaries),1,default);await store.ConfirmAsync(first.Id,1,default);
        var initial=(await store.InspectImportAsync(first.Id,default))!;
        Assert.Equal(3,initial.Items.Count(r=>r.Category=="SummaryWithoutReport"));
        var manual=initial.Items.Single(r=>r.Job=="MANUALJOB"&&r.Category=="SummaryWithoutReport");
        var dossier=(await store.DossierAsync(manual.EpisodeId!.Value,default))!;
        await store.AddManualTestAsync(dossier.EpisodeId,new(dossier.Version,"Manual test","PH","Chemical","Asignación verificada de fixture"),1,default);
        // A persisted unclassified execution is still a test, even outside the selected Report List.
        var report=await store.PreviewAsync(Input(summaries[1],Report() with{Job="IMPORTEDJOB"}),1,default);
        await store.ConfirmAsync(report.Id,1,default);
        var next=await store.PreviewAsync(Input([..summaries,Summary() with{Job="NEWJOB",Row=8}]),1,default);
        Assert.DoesNotContain(next.Reviews,r=>r.Category=="SummaryWithoutReport"&&r.Job is "MANUALJOB" or "IMPORTEDJOB");
        var inspection=(await store.InspectImportAsync(next.Id,default))!;
        Assert.Equal(MissingReportExpectedJobs,inspection.Items.Where(r=>r.Category=="SummaryWithoutReport").Select(r=>r.Job).Order().ToArray());
        // An already-open review must also reflect a subsequent assignment, without deleting history.
        Assert.Equal("WAITINGJOB",Assert.Single((await store.InspectImportAsync(first.Id,default))!.Items,r=>r.Category=="SummaryWithoutReport").Job);
        await store.ConfirmAsync(next.Id,1,default);
        var queue=await store.ReviewWorkspaceAsync(new(Category:"SummaryWithoutReport"),default);
        Assert.Equal(MissingReportExpectedJobs,queue.Items.Where(r=>r.Category=="SummaryWithoutReport").Select(r=>r.Job).Order().ToArray());
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.executions"));
        Assert.Contains((await store.DossierAsync(dossier.EpisodeId,default))!.History,h=>h.Action=="ManualTestAdded");
    }

    [PlanningDatabaseFact]
    public async Task ExistingOperationalTestsAndLateAssignmentsLeaveTheMissingReportCountImmediately()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);
        var input=ReactInput(Summary() with{Job="OLDJOB"},Summary() with{Job="PENDINGJOB",Row=3},Summary() with{Job="NEWJOB",Row=4},Summary() with{Job="ARCHIVEDJOB",Row=5});
        var first=await db.Store.PreviewAsync(input,1,default);await db.Store.ConfirmAsync(first.Id,1,default);
        // Simulate a real assignment through the existing operational host after the preview opened.
        await db.Sql("""
            INSERT INTO public.planificacion_activa(job_prueba,jobs,test_name_tecnico) VALUES('OLDJOB - PH','OLDJOB','PH'),('NEWJOB - ','NEWJOB',NULL);
            ALTER TABLE public.planificacion_archivada ADD COLUMN jobs text,ADD COLUMN test_name_tecnico text;
            INSERT INTO public.planificacion_archivada(job_prueba,jobs,test_name_tecnico) VALUES('ARCHIVEDJOB - PH','ARCHIVEDJOB','PH');
            """);
        var current=(await db.Store.InspectImportAsync(first.Id,default))!;
        Assert.DoesNotContain(current.Items,r=>r.Category=="SummaryWithoutReport"&&r.Job=="OLDJOB");
        Assert.DoesNotContain(current.Items,r=>r.Category=="SummaryWithoutReport"&&r.Job=="ARCHIVEDJOB");
        Assert.Equal(2,current.Items.Count(r=>r.Category=="SummaryWithoutReport"));
        Assert.DoesNotContain((await db.Store.ReviewWorkspaceAsync(new(Category:"SummaryWithoutReport"),default)).Items,r=>r.Job=="OLDJOB");
        Assert.DoesNotContain(await db.Store.ReviewsAsync(default),r=>r.Category=="SummaryWithoutReport"&&r.Job=="OLDJOB");
        var next=await db.Store.PreviewAsync(input with{Fingerprint=Guid.NewGuid().ToString("N")},1,default);
        Assert.DoesNotContain(next.Reviews,r=>r.Category=="SummaryWithoutReport"&&r.Job=="OLDJOB");
        await db.Store.ConfirmAsync(next.Id,1,default);
        Assert.Equal("Resolved",await db.Scalar("SELECT i.state FROM planning.incidents i JOIN planning.episodes e ON e.id=i.episode_id WHERE i.kind='SummaryWithoutReport' AND e.job='OLDJOB'"));
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa"));
    }

    [PlanningDatabaseFact]
    public async Task QueueUsesCurrentJobAssignmentsAndPartyDataInsteadOfStaleIncidents()
    {
        await using var db=await TestDatabase.Create();await db.Sql(ReactFixture+ReactPlanningSchema.Sql);
        var preview=await db.Store.PreviewAsync(ReactInput(Summary() with{Job="CURRENTJOB"}),1,default);
        await db.Store.ConfirmAsync(preview.Id,1,default);
        Assert.NotEmpty((await db.Store.ReviewWorkspaceAsync(new(Category:"SummaryWithoutReport"),default)).Items);
        // Another application assigned the test and completed Vendor; stored incidents remain stale.
        await db.Sql("""
            INSERT INTO public.planificacion_activa(job_prueba,jobs,test_name_tecnico) VALUES('CURRENTJOB - PH',' currentjob ','PH');
            UPDATE planning.episodes SET vendor='Verified vendor' WHERE job='CURRENTJOB';
            """);
        foreach(var category in new[]{"SummaryWithoutReport","MissingTests","MissingParty"})
            Assert.Empty((await db.Store.ReviewWorkspaceAsync(new(Category:category,Search:"CURRENTJOB"),default)).Items);
        Assert.DoesNotContain((await db.Store.InspectImportAsync(preview.Id,default))!.Items,r=>r.Category=="SummaryWithoutReport");
        Assert.Equal("Pending",await db.Scalar("SELECT state FROM planning.incidents WHERE kind='SummaryWithoutReport'"));
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM public.planificacion_activa"));
    }

    [PlanningDatabaseFact]
    public async Task ManualTestOnAnotherEpisodeRemovesTheJobFromBothMissingTestQueues()
    {
        await using var db=await TestDatabase.Create();
        var first=await db.Store.PreviewAsync(Input(Summary()),1,default);await db.Store.ConfirmAsync(first.Id,1,default);
        var next=await db.Store.PreviewAsync(Input(Summary() with{Wip=Summary().Wip! with{InDate=new(2026,11,17)}}),1,default);
        await db.Store.ConfirmAsync(next.Id,1,default);
        var old=(await db.Store.InspectImportAsync(first.Id,default))!.Items.Single(r=>r.Category=="SummaryWithoutReport");
        var dossier=(await db.Store.DossierAsync(old.EpisodeId!.Value,default))!;
        await db.Store.AddManualTestAsync(dossier.EpisodeId,new(dossier.Version,"Verified PH","PH","Chemical","Fuente física verificada"),1,default);
        foreach(var category in new[]{"SummaryWithoutReport","MissingTests"})
            Assert.Empty((await db.Store.ReviewWorkspaceAsync(new(Category:category,Search:"J1"),default)).Items);
        Assert.DoesNotContain((await db.Store.InspectImportAsync(next.Id,default))!.Items,r=>r.Category=="SummaryWithoutReport");
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.episodes"));
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.executions"));
    }
}
