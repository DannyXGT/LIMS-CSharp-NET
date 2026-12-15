using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    private static async Task<ReportListItem[]> WorkflowFixture(TestDatabase db,bool digitized=false)
    {
        await db.Sql(PlanningWorkflowSchema.Sql + ReprocessExecutionSchema.Sql);
        await db.Store.SaveEquivalenceAsync(new("Technical A","PH","CHEMICAL",false,null,"Fixture"),1,default);
        await db.Store.SaveEquivalenceAsync(new("Technical B","PH","CHEMICAL",false,null,"Fixture"),1,default);
        var preview=await db.Store.PreviewAsync(Input(Summary(),Report(test:"Technical A"),Report(3,"Technical B")),1,default);await db.Store.ConfirmAsync(preview.Id,1,default);
        await db.Sql("UPDATE planning.incidents SET state='Resolved';UPDATE planning.episodes SET due_date=CURRENT_DATE+1;UPDATE planning.executions SET responsible='Responsable original',observation='Resultado e historial original'");
        var rows=(await db.Store.ReportListAsync(new(),default)).Items.ToArray();
        if(digitized){await db.Store.DigitizeReportAsync(Digitization(rows),1,false,default);rows=(await db.Store.ReportListAsync(new(View:"All"),default)).Items.ToArray();}
        return rows;
    }
    private static async Task<PlanningWorkflowCreate> WorkflowRequest(TestDatabase db,string kind,params Guid[] ids)
    {
        var preview=await db.Store.PreviewWorkflowAsync(new(ids,[]),default);
        return new(Guid.NewGuid(),kind,preview.Items,preview.Revision,"Motivo de prueba",kind=="Subcontract"?"Laboratorio externo de fixture":null);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowPartialReanalysisPreservesOriginalResultsAndCreatesOnlyOneIndependentPendingExecution()
    {
        await using var db=await TestDatabase.Create();var originals=await WorkflowFixture(db,true);var source=originals[0];
        var request=await WorkflowRequest(db,"Reanalysis",source.Execution.ExecutionId!.Value);
        var saved=await db.Store.CreateWorkflowAsync(request,1,default);var replay=await db.Store.CreateWorkflowAsync(request,1,default);
        Assert.Equal(saved.CaseIds,replay.CaseIds);Assert.Equal(1,saved.NewExecutions);Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM planning.executions"));
        var item=Assert.Single((await db.Store.WorkflowsAsync(new(Kind:"Reanalysis"),default)).Items);Assert.False(item.Complete);Assert.Equal("REJ1",item.DisplayJob);
        var pending=Assert.Single((await db.Store.ReportListAsync(new(),default)).Items);Assert.Equal(item.GeneratedExecutionId,pending.Execution.ExecutionId);Assert.Null(pending.Execution.DigitizedAt);Assert.Null(pending.Execution.TestedOn);Assert.Equal("REJ1",pending.Execution.DisplayJob);
        var all=(await db.Store.ReportListAsync(new(View:"All"),default)).Items;var old=Assert.Single(all,r=>r.Execution.ExecutionId==source.Execution.ExecutionId);
        Assert.Equal(source.Execution.DigitizedAt,old.Execution.DigitizedAt);Assert.Equal(source.Execution.TestedOn,old.Execution.TestedOn);Assert.Equal(source.Version,old.Version);Assert.Equal("Resultado e historial original",old.Execution.Observation);
        var consultation=await db.Store.QueryAsync(new(Search:"J1",Projection:"Jobs"),default);var repeated=Assert.Single(consultation.Items,r=>r.ExecutionId==item.GeneratedExecutionId);
        Assert.Equal("REJ1",repeated.DisplayJob);Assert.Equal("Reanalysis",repeated.WorkflowKind);
        Assert.Single((await db.Store.QueryAsync(new(Search:"REJ1",SearchMode:"Exact",Projection:"Jobs"),default)).Items);
        Assert.Single((await db.Store.ReportListAsync(new(Search:"REJ1"),default)).Items);
        Assert.Single((await db.Store.QueryAsync(new(Search:"J1",Projection:"Jobs",ColumnFilters:"{\"WorkflowLabel\":\"Reanálisis\"}"),default)).Items,r=>r.ExecutionId==item.GeneratedExecutionId);
        Assert.Contains((await db.Store.DossierAsync(source.Execution.EpisodeId,default))!.History,h=>h.Action=="ExecutionWorkflowCreated");
        Assert.Empty((await db.Store.ClosureWorkspaceAsync(new(),default)).Items);
        await db.Store.DigitizeReportAsync(Digitization([pending]),1,false,default);Assert.Empty((await db.Store.ClosureWorkspaceAsync(new(),default)).Items);
        await db.Store.DecideWorkflowAsync(item.Id,new(Guid.NewGuid(),item.Version,"Resolved","Reanálisis comprobado"),1,default);
        Assert.Equal(2,Assert.Single((await db.Store.ClosureWorkspaceAsync(new(),default)).Items).Required);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowNonRepeatCategoriesSuspendOnlySelectedTestsAndResumeWithoutDeletingTheirHistory()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);var selected=rows[0].Execution.ExecutionId!.Value;
        foreach(var kind in new[]{"Subcontract","AwaitingSample"})
        {
            var request=await WorkflowRequest(db,kind,selected);await db.Store.CreateWorkflowAsync(request,1,default);
            var queue=Assert.Single((await db.Store.WorkflowsAsync(new(Kind:kind),default)).Items);Assert.Null(queue.GeneratedExecutionId);
            Assert.DoesNotContain((await db.Store.ReportListAsync(new(),default)).Items,r=>r.Execution.ExecutionId==selected);
            Assert.Single((await db.Store.ReportListAsync(new(),default)).Items);
            var consultation=await db.Store.QueryAsync(new(Search:"J1",Projection:"Jobs"),default);Assert.Contains(consultation.Items,r=>r.WorkflowLabel?.Contains(PlanningWorkflowKinds.Label(kind),StringComparison.Ordinal)==true);
            await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.DigitizeReportAsync(Digitization([rows[0]]),1,false,default));
            var decision=new PlanningWorkflowDecision(Guid.NewGuid(),queue.Version,"Resolved","Volver a programar");
            var resolved=await db.Store.DecideWorkflowAsync(queue.Id,decision,1,default);var retry=await db.Store.DecideWorkflowAsync(queue.Id,decision,1,default);Assert.Equal(resolved,retry);
            Assert.Equal(2,(await db.Store.ReportListAsync(new(),default)).Items.Count);Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.executions"));
            Assert.Single((await db.Store.WorkflowsAsync(new(Kind:kind,State:"Resolved"),default)).Items);
        }
    }
    [PlanningDatabaseFact]
    public async Task WorkflowRepeatCannotFinishWithoutItsOwnCaptureAndResolvedRepeatDoesNotRescheduleTheSource()
    {
        await using var db=await TestDatabase.Create();var originals=await WorkflowFixture(db);var id=originals[0].Execution.ExecutionId!.Value;
        await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"Revalidation",id),1,default);var row=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>db.Store.DecideWorkflowAsync(row.Id,new(Guid.NewGuid(),row.Version,"Resolved","No hay digitación nueva"),1,default));
        var child=Assert.Single((await db.Store.ReportListAsync(new(),default)).Items,r=>r.Execution.ExecutionId==row.GeneratedExecutionId);
        await db.Store.DigitizeReportAsync(Digitization([child]),1,false,default);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>db.Store.DecideWorkflowAsync(row.Id,new(Guid.NewGuid(),row.Version,"Cancelled","Conservar captura"),1,default));
        await db.Store.DecideWorkflowAsync(row.Id,new(Guid.NewGuid(),row.Version,"Resolved","Revalidación terminada"),1,default);
        Assert.DoesNotContain((await db.Store.ReportListAsync(new(),default)).Items,r=>r.Execution.ExecutionId==id);
        Assert.Null(Assert.Single((await db.Store.ReportListAsync(new(View:"All"),default)).Items,r=>r.Execution.ExecutionId==id).Execution.DigitizedAt);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowCancelledRepeatRetainsBothIdentitiesAndRestoresOnlyTheOriginal()
    {
        await using var db=await TestDatabase.Create();var originals=await WorkflowFixture(db);var source=originals[0].Execution.ExecutionId!.Value;
        await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"Reanalysis",source),1,default);var row=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
        await db.Store.DecideWorkflowAsync(row.Id,new(Guid.NewGuid(),row.Version,"Cancelled","Solicitud capturada por error"),1,default);
        var pending=(await db.Store.ReportListAsync(new(),default)).Items;Assert.Contains(pending,r=>r.Execution.ExecutionId==source);Assert.DoesNotContain(pending,r=>r.Execution.ExecutionId==row.GeneratedExecutionId);
        Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM planning.executions"));Assert.Single((await db.Store.WorkflowsAsync(new(State:"Cancelled"),default)).Items);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowBatchIsAtomicSnapshotCheckedAndIdempotencyRejectsDifferentContent()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);var ids=rows.Select(r=>r.Execution.ExecutionId!.Value).ToArray();
        var stale=await WorkflowRequest(db,"Reanalysis",ids);var first=await WorkflowRequest(db,"AwaitingSample",ids[0]);await db.Store.CreateWorkflowAsync(first,1,default);
        await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.CreateWorkflowAsync(stale,1,default));
        var conflict=await WorkflowRequest(db,"Reanalysis",ids);await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.CreateWorkflowAsync(conflict,1,default));
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.executions"));Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
        await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.CreateWorkflowAsync(first with{Reason="Contenido diferente"},1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>db.Store.CreateWorkflowAsync(conflict with{Kind="Subcontract",Destination=null},1,default));
    }
    [PlanningDatabaseFact]
    public async Task WorkflowWholeJobPreviewIsIndependentOfVisiblePageAndLetsTheCallerChooseOneTest()
    {
        await using var db=await TestDatabase.Create();await WorkflowFixture(db);
        var page=await db.Store.QueryAsync(new(PageSize:1),default);Assert.Single(page.Items);Assert.Equal(2,page.Total);
        var preview=await db.Store.PreviewWorkflowAsync(new([], [page.Items[0].Job]),default);Assert.Equal(2,preview.Items.Count);
        await db.Store.CreateWorkflowAsync(new(Guid.NewGuid(),"Reprocess",[preview.Items[1]],preview.Revision,"Una prueba de un JOB"),1,default);
        var row=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);Assert.Equal(preview.Items[1].ExecutionId,row.ExecutionId);
        var pending=(await db.Store.ReportListAsync(new(),default)).Items;
        Assert.Equal(2,pending.Count);Assert.Contains(pending,r=>r.Execution.ExecutionId==row.GeneratedExecutionId);
        Assert.DoesNotContain(pending,r=>r.Execution.ExecutionId==row.ExecutionId);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowReimportKeepsRepeatIdentityAndDoesNotLinkItAsAnOriginalManualTest()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);
        var saved=await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"Reanalysis",rows[0].Execution.ExecutionId!.Value),1,default);
        var child=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items).GeneratedExecutionId;
        var preview=await db.Store.PreviewAsync(Input(Summary(),Report(test:"Technical A"),Report(3,"Technical B")),1,default);await db.Store.ConfirmAsync(preview.Id,1,default);
        Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM planning.executions"));Assert.Equal(child,Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items).GeneratedExecutionId);
        Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM planning.source_rows s JOIN planning.executions x ON x.id=s.execution_id WHERE x.execution_type='Reanalysis:v1'"));
        Assert.Single(saved.CaseIds);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowConcurrentRequestsCannotDuplicateTheSameExecution()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);var request=await WorkflowRequest(db,"Reanalysis",rows[0].Execution.ExecutionId!.Value);
        async Task<Exception?> Create(Guid id){try{await db.Store.CreateWorkflowAsync(request with{RequestId=id},1,default);return null;}catch(Exception e){return e;}}
        var results=await Task.WhenAll(Create(Guid.NewGuid()),Create(Guid.NewGuid()));Assert.Single(results,e=>e is null);Assert.IsType<PlanningConflictException>(Assert.Single(results,e=>e is not null));
        Assert.Equal(3L,await db.Scalar("SELECT count(*) FROM planning.executions"));Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowRepeatUsesCurrentReactClassificationAndDetectsCatalogueChangesBeforeSaving()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);await db.Sql(ReactFixture);
        await db.Sql("INSERT INTO public.planificacion_test_map(nombre_tecnico,nombre_planificacion,lab) VALUES('Technical A','PH REVISADO','Chemical'),('Technical B','PH','Chemical')");
        var request=await WorkflowRequest(db,"Reanalysis",rows.Single(r=>r.Execution.OriginalTest=="Technical A").Execution.ExecutionId!.Value);Assert.Equal("PH REVISADO",Assert.Single(request.Targets).Test);
        await db.Sql("UPDATE public.planificacion_test_map SET nombre_planificacion='PH NUEVO',updated_at=clock_timestamp() WHERE nombre_tecnico='Technical A'");
        await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.CreateWorkflowAsync(request,1,default));
        var fresh=await WorkflowRequest(db,"Reanalysis",request.Targets[0].ExecutionId);await db.Store.CreateWorkflowAsync(fresh,1,default);
        Assert.Equal("PH NUEVO",Assert.Single((await db.Store.ReportListAsync(new(Search:"REJ1"),default)).Items).Execution.Equivalence);
        await db.Sql($"UPDATE planning.executions SET equivalence='OTRA CLASIFICACION' WHERE id='{request.Targets[0].ExecutionId}'");
        Assert.Equal("PH NUEVO",Assert.Single((await db.Store.WorkflowsAsync(new(Search:"PH NUEVO"),default)).Items).Test);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowPhysicalProgrammingUsesTheSameSuspensionAndRepeatEligibilityWithoutRenamingTheSourceJob()
    {
        await using var db=await TestDatabase.Create();await db.Sql(PlanningWorkflowSchema.Sql);await SeedPhysical(db);
        var physical=new Lims.Infrastructure.Physical.PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        Assert.Single((await physical.QueryAsync(new(),default)).Items);
        await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"AwaitingSample",PhysicalExecution),1,default);
        Assert.Empty((await physical.QueryAsync(new(),default)).Items);var paused=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
        await db.Store.DecideWorkflowAsync(paused.Id,new(Guid.NewGuid(),paused.Version,"Resolved","Muestra recibida"),1,default);
        Assert.Single((await physical.QueryAsync(new(),default)).Items);
        await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"Reanalysis",PhysicalExecution),1,default);
        var repeat=Assert.Single((await physical.QueryAsync(new(Search:"RESYNTHETICPHYSICAL"),default)).Items);
        Assert.NotEqual(PhysicalExecution,repeat.ExecutionId);Assert.Equal("RESYNTHETICPHYSICAL",repeat.DisplayJob);Assert.Equal("SYNTHETICPHYSICAL",repeat.Job);
        Assert.Equal(2,(await physical.QueryAsync(new(IncludeInactive:true),default)).Items.Count);
    }
    [PlanningDatabaseFact]
    public async Task WorkflowReanalysisScannerUsesItsOwnRealReportIdentityAndNeverReusesTheOriginalReport()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);var source=rows[0].Execution.ExecutionId!.Value;
        await db.Sql($"UPDATE planning.executions SET equivalence='AZO',laboratory='ANALYTICAL' WHERE id='{source}';CREATE TABLE public.tabla_programacion_analitica(id bigint PRIMARY KEY,job text,prueba text);INSERT INTO public.tabla_programacion_analitica VALUES(10,'J1','AZO'),(1,'REJ1','AZO')");
        await db.Store.ScanReportAsync(new("AR10TC","Reporte original de fixture"),1,default);
        await db.Store.CreateWorkflowAsync(await WorkflowRequest(db,"Reanalysis",source),1,default);var child=Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items).GeneratedExecutionId;
        await db.Store.ScanReportAsync(new("AR1G0","Reporte propio del reanálisis"),1,default);
        await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.ScanReportAsync(new("AR10TC","No trasladar el reporte original"),1,default));
        var all=(await db.Store.ReportListAsync(new(View:"All"),default)).Items;Assert.True(Assert.Single(all,r=>r.Execution.ExecutionId==child).Execution.Complete);
        Assert.Equal(1,Assert.Single(all,r=>r.Execution.ExecutionId==source).Version);Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.report_scan_links"));
    }
    [PlanningDatabaseFact]
    public async Task WorkflowUnrelatedEditsDoNotInvalidateTheSelectionButSelectedClassificationChangesDo()
    {
        await using var db=await TestDatabase.Create();var rows=await WorkflowFixture(db);var first=rows[0].Execution.ExecutionId!.Value;var second=rows[1].Execution.ExecutionId!.Value;
        var request=await WorkflowRequest(db,"AwaitingSample",first);
        await db.Store.EditNotesAsync(new([new(second,rows[1].Execution.NoteVersion,"Observation","Cambio de otra prueba")],"Trabajo simultáneo"),1,default);
        await db.Store.CreateWorkflowAsync(request,1,default);
        var changed=await WorkflowRequest(db,"Reanalysis",second);await db.Sql($"UPDATE planning.executions SET equivalence='CLASIFICACION ACTUALIZADA' WHERE id='{second}'");
        await Assert.ThrowsAsync<PlanningConflictException>(()=>db.Store.CreateWorkflowAsync(changed,1,default));Assert.Single((await db.Store.WorkflowsAsync(new(),default)).Items);
    }
}
