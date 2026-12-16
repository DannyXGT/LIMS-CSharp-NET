using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;
using Lims.Contracts.Planning;
using Lims.Infrastructure.DailyProgramming;
using Lims.Infrastructure.Planning;

namespace Lims.Infrastructure.Tests;

public sealed class DailyDatabaseTheoryAttribute : TheoryAttribute
{
    public DailyDatabaseTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION")))
            Skip = "Requiere PostgreSQL CI local aislado.";
    }
}

public sealed partial class PlanningPostgresTests
{
    private static readonly DateOnly DailyDay = new(2026, 12, 15);
    private static async Task<DailyProgrammingStore> DailySetup(TestDatabase db)
    {
        await db.Sql(DailyProgrammingSchema.Sql);
        await db.Sql("INSERT INTO planning.actors VALUES(2,'Técnico sintético B'),(3,'Técnico sin asignación');");
        var preview = await db.Store.PreviewAsync(Input(Summary(), Report()), 1, default);
        await db.Store.ConfirmAsync(preview.Id, 1, default);
        await db.Sql("UPDATE planning.executions SET laboratory='PHYSICAL',equivalence=original_test");
        var row = Assert.Single((await db.Store.QueryAsync(new(), default)).Items, r => r.ExecutionId is not null);
        var store = new DailyProgrammingStore(db._database, TimeProvider.System);
        await store.SaveRuleAsync(new(Guid.NewGuid(), null, 0, row.Equivalence ?? row.OriginalTest!, 1, "Group", true, "Asignación sintética explícita"), 1, default);
        return store;
    }
    private static async Task PublishDaily(DailyProgrammingStore store, DateOnly? day = null)
    {
        var preview = await store.PreviewAsync(day ?? DailyDay, default);
        await store.PublishAsync(new(Guid.NewGuid(), day ?? DailyDay, preview.Fingerprint, "Publicación sintética aislada"), 1, default);
    }
    private static Task<DailyPage> DailyPage(DailyProgrammingStore store, int actor = 1, bool all = true, DateOnly? day = null) =>
        store.QueryAsync(new(day ?? DailyDay), actor, all, true, all, default);

    [PlanningDatabaseFact]
    public async Task DailyProgrammingAssignmentCatalogueUsesOnlyEligiblePhysicalWorkAndPreservesConfirmedRules()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var original = Assert.Single(await store.AssignmentTestsAsync(default));
        await db.Sql("""
            INSERT INTO planning.episodes(id,job,in_date) VALUES('abc00000-0000-4000-8000-000000000001','CATALOGUE','2026-12-14');
            INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin,digitized_at,tested_on)
            VALUES
              ('abc00000-0000-4000-8000-000000000002','abc00000-0000-4000-8000-000000000001','WASHING','WASHING',' washing ','PHYSICAL','Manual',NULL,NULL),
              ('abc00000-0000-4000-8000-000000000003','abc00000-0000-4000-8000-000000000001','CHEMICAL','CHEMICAL','CHEMICAL','CHEMICAL','Manual',NULL,NULL),
              ('abc00000-0000-4000-8000-000000000004','abc00000-0000-4000-8000-000000000001','CHECKED','CHECKED','CHECKED','PHYSICAL','Manual',now(),'2026-12-15'),
              ('abc00000-0000-4000-8000-000000000005','abc00000-0000-4000-8000-000000000001','PARTIAL','PARTIAL','PARTIAL','PHYSICAL','Manual',now(),NULL);
            """);
        var tests = await store.AssignmentTestsAsync(default);
        Assert.Contains(original, tests); Assert.Contains("WASHING", tests); Assert.Contains("PARTIAL", tests);
        Assert.DoesNotContain("CHEMICAL", tests); Assert.DoesNotContain("CHECKED", tests);
        await db.Sql("UPDATE planning.executions SET digitized_at=now(),tested_on='2026-12-15'");
        Assert.Equal([original], await store.AssignmentTestsAsync(default));
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.daily_days"));
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingRequiresExplicitSchemaAndRulesWithoutInventingAssignments()
    {
        await using var db = await TestDatabase.Create();
        var store = new DailyProgrammingStore(db._database, TimeProvider.System);
        await Assert.ThrowsAsync<DailyProgrammingUnavailableException>(() => store.QueryAsync(new(DailyDay), 1, true, true, true, default));
        await db.Sql(DailyProgrammingSchema.Sql);
        await db.Sql(DailyProgrammingSchema.Sql);
        Assert.Empty((await store.PreviewAsync(DailyDay, default)).Items);
        var empty = await DailyPage(store);
        Assert.Null(empty.PublishedAt); Assert.Empty(empty.Items);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingPreservesIdentityAcrossSharedTechniciansAndDoesNotDigitize()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var rule = Assert.Single(await store.RulesAsync(default));
        await store.SaveRuleAsync(new(Guid.NewGuid(), null, 0, rule.Test, 2, "Color", true, "Asignación compartida sintética"), 1, default);
        await PublishDaily(store);
        var a = Assert.Single((await DailyPage(store, 1, false)).Items);
        var b = Assert.Single((await DailyPage(store, 2, false)).Items);
        Assert.Equal(a.Id, b.Id); Assert.Equal(2, a.Assignments.Count);
        await store.MarkAsync(new(Guid.NewGuid(), [new(a.Id, a.Version)], "Prepare"), 1, false, default);
        b = Assert.Single((await DailyPage(store, 2, false)).Items);
        Assert.True(b.Prepared); Assert.Equal("Actor sintético local", b.PreparedBy);
        await store.MarkAsync(new(Guid.NewGuid(), [new(b.Id, b.Version)], "Complete"), 2, false, default);
        var completed = Assert.Single((await DailyPage(store)).Items);
        Assert.True(completed.Completed); Assert.Equal("Actor sintético local", completed.PreparedBy); Assert.Equal("Técnico sintético B", completed.CompletedBy);
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.executions WHERE digitized_at IS NOT NULL OR tested_on IS NOT NULL"));
        Assert.Equal(1, (await DailyPage(store)).Summary.Total);
        Assert.Equal(2, (await DailyPage(store)).Team.Count);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingReplaysSameRequestAndRejectsConflictingVersionsAtomically()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db); await PublishDaily(store);
        var row = Assert.Single((await DailyPage(store)).Items);
        var mark = new DailyMark(Guid.NewGuid(), [new(row.Id, row.Version)], "Prepare");
        await store.MarkAsync(mark, 1, false, default); await store.MarkAsync(mark, 1, false, default);
        Assert.Equal(1L, await db.Scalar("SELECT count(*) FROM planning.daily_events WHERE action='Prepare'"));
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.MarkAsync(mark with { Action = "Complete" }, 1, false, default));
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.MarkAsync(mark with { RequestId = Guid.NewGuid() }, 1, false, default));
        var current = Assert.Single((await DailyPage(store)).Items);
        await Assert.ThrowsAsync<DailyProgrammingAccessException>(() => store.MarkAsync(new(Guid.NewGuid(), [new(current.Id, current.Version)], "Complete"), 3, false, default));
        Assert.False(Assert.Single((await DailyPage(store)).Items).Completed);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingRepublishRetainsMarksNotesAndHistoryAndRejectsStalePreview()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db); await PublishDaily(store);
        var row = Assert.Single((await DailyPage(store)).Items);
        await store.CommentAsync(row.Id, new(Guid.NewGuid(), row.Version, "Observación sintética conservada"), 1, false, default);
        row = Assert.Single((await DailyPage(store)).Items);
        await store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Prepare"), 1, false, default);
        var preview = await store.PreviewAsync(DailyDay, default);
        var rule = Assert.Single(await store.RulesAsync(default));
        await store.SaveRuleAsync(new(Guid.NewGuid(), rule.Id, rule.Version, rule.Test, rule.TechnicianId, "Color", true, "Cambio de clasificación sintético"), 1, default);
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.PublishAsync(new(Guid.NewGuid(), DailyDay, preview.Fingerprint, "Publicación con revisión desactualizada"), 1, default));
        await PublishDaily(store);
        var after = Assert.Single((await DailyPage(store)).Items);
        Assert.Equal(row.Id, after.Id); Assert.True(after.Prepared); Assert.Equal(1, after.Comments);
        Assert.Contains(await store.EventsAsync(DailyDay, row.Id, 1, true, default), e => e.Action == "Comment" && e.Reason == "Observación sintética conservada");
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingSynchronizesSameExecutionAcrossPublishedDatesAndPreservesPreparationOwner()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db); await PublishDaily(store); await PublishDaily(store, DailyDay.AddDays(1));
        var row = Assert.Single((await DailyPage(store)).Items);
        await store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Complete"), 1, false, default);
        var tomorrow = Assert.Single((await DailyPage(store, day: DailyDay.AddDays(1))).Items);
        Assert.True(tomorrow.Completed); Assert.NotEqual(row.Id, tomorrow.Id); Assert.Equal(row.ExecutionId, tomorrow.ExecutionId);
        Assert.Single((await store.PreviewAsync(DailyDay.AddDays(2), default)).Items);
        Assert.True(Assert.Single((await DailyPage(store, day: DailyDay.AddDays(2))).Items).Completed);
        Assert.Contains(await store.EventsAsync(DailyDay.AddDays(1), tomorrow.Id, 1, true, default), e => e.Action == "Complete");
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingOwnScopeAndRetiredSourceCannotBeMarked()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db); await PublishDaily(store);
        Assert.Empty((await DailyPage(store, 3, false)).Items);
        await Assert.ThrowsAsync<DailyProgrammingAccessException>(() => store.QueryAsync(new(DailyDay, TechnicianId: 1), 3, false, true, false, default));
        var row = Assert.Single((await DailyPage(store)).Items);
        await db.Sql($"UPDATE planning.executions SET no_program=true WHERE id='{row.ExecutionId:D}'");
        var retired = Assert.Single((await store.QueryAsync(new(DailyDay, State: "Retired"), 1, true, true, true, default)).Items);
        Assert.True(retired.Retired); Assert.False(retired.CanMark);
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Complete"), 1, false, default));
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.daily_events WHERE action='Complete'"));
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingNeverPropagatesMarksToAnotherExecutionWithTheSameJobAndTest()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql($"INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT '{Guid.NewGuid():D}',episode_id,original_test,test_key,equivalence,laboratory,'Manual' FROM planning.executions LIMIT 1");
        await PublishDaily(store); var rows = (await DailyPage(store)).Items;
        Assert.Equal(2, rows.Count); Assert.Equal(rows[0].Job, rows[1].Job); Assert.Equal(rows[0].Test, rows[1].Test);
        Assert.NotEqual(rows[0].ExecutionId, rows[1].ExecutionId); Assert.All(rows, row => Assert.False(row.ClosingCandidate));
        await store.MarkAsync(new(Guid.NewGuid(), [new(rows[0].Id, rows[0].Version)], "Complete"), 1, false, default);
        var after = (await DailyPage(store)).Items;
        Assert.Single(after, row => row.Completed); Assert.Single(after, row => !row.Completed);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingBulkConflictRollsBackEveryMarkAndItsAuditEvents()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql($"INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT '{Guid.NewGuid():D}',episode_id,original_test,test_key,equivalence,laboratory,'Manual' FROM planning.executions LIMIT 1");
        await PublishDaily(store); var rows = (await DailyPage(store)).Items.OrderBy(r => r.Id).ToArray();
        var request = new DailyMark(Guid.NewGuid(), [new(rows[0].Id, rows[0].Version), new(rows[1].Id, rows[1].Version + 10)], "Prepare");
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.MarkAsync(request, 1, false, default));
        Assert.All((await DailyPage(store)).Items, row => Assert.False(row.Prepared));
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.daily_events WHERE action='Prepare'"));
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingIncompleteDigitizationRemainsPendingUntilTheReportListCheckIsComplete()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql("UPDATE planning.executions SET tested_on='2026-12-15' WHERE digitized_at IS NULL");
        var preview = await store.PreviewAsync(DailyDay, default);
        Assert.Single(preview.Items); Assert.Equal(1, preview.IncompleteDigitization);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingCorrectionsRequireTheOriginalActorOrManagePermissionAndAReason()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var rule = Assert.Single(await store.RulesAsync(default));
        await store.SaveRuleAsync(new(Guid.NewGuid(), null, 0, rule.Test, 2, "Group", true, "Asignación compartida"), 1, default);
        await PublishDaily(store); var row = Assert.Single((await DailyPage(store)).Items);
        await store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Prepare"), 1, false, default);
        row = Assert.Single((await DailyPage(store)).Items);
        var correction = new DailyMark(Guid.NewGuid(), [new(row.Id, row.Version)], "UndoPrepare", "Corrección sintética autorizada");
        await Assert.ThrowsAsync<DailyProgrammingAccessException>(() => store.MarkAsync(correction, 2, false, default));
        await Assert.ThrowsAsync<PlanningValidationException>(() => store.MarkAsync(correction with { Reason = "" }, 1, false, default));
        await store.MarkAsync(correction, 1, false, default);
        Assert.False(Assert.Single((await DailyPage(store)).Items).Prepared);
        Assert.Contains(await store.EventsAsync(DailyDay, row.Id, 1, true, default), e => e.Action == "UndoPrepare" && e.Reason == correction.Reason);
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingCanRetireEveryAssignmentWithoutDeletingEvidence()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db); await PublishDaily(store);
        var row = Assert.Single((await DailyPage(store)).Items);
        await store.CommentAsync(row.Id, new(Guid.NewGuid(), row.Version, "Nota sintética antes del retiro"), 1, false, default);
        var rule = Assert.Single(await store.RulesAsync(default));
        await store.SaveRuleAsync(new(Guid.NewGuid(), rule.Id, rule.Version, rule.Test, rule.TechnicianId, rule.Category, false, "Retiro sintético de asignación"), 1, default);
        var preview = await store.PreviewAsync(DailyDay, default);
        Assert.Empty(preview.Items); Assert.True(preview.HasPublishedPlan);
        await PublishDaily(store);
        var retired = Assert.Single((await store.QueryAsync(new(DailyDay, State: "Retired"), 1, true, true, true, default)).Items);
        Assert.True(retired.Retired); Assert.Equal(1, retired.Comments); Assert.Equal(row.Id, retired.Id);
        Assert.Contains(await store.EventsAsync(DailyDay, row.Id, 1, true, default), e => e.Action == "Retired");
    }
    [PlanningDatabaseFact]
    public async Task DailyProgrammingUserAssignmentsKeepIdentityHistoryAndIgnoreLegacyClassification()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var original = Assert.Single(await store.RulesAsync(default));
        var legacy = await store.SaveRuleAsync(new(Guid.NewGuid(), original.Id, original.Version, original.Test, 1, "Color", true, "Clasificación histórica sintética"), 1, default);
        var removed = await store.SaveUserRuleAsync(new(Guid.NewGuid(), legacy.Id, legacy.Version, legacy.Test, 1, false, "Retiro de prueba del usuario"), 1, default);
        var request = new DailyUserRuleEdit(Guid.NewGuid(), removed.Id, removed.Version, removed.Test, 1, true, "Restauración del trabajo del usuario");
        var restored = await store.SaveUserRuleAsync(request, 1, default);
        Assert.Equal(restored, await store.SaveUserRuleAsync(request, 1, default));
        Assert.Equal(original.Id, restored.Id); Assert.True(restored.Active);
        var stored = Assert.Single(await store.RulesAsync(default));
        Assert.Equal("Color", stored.Category); Assert.Equal(restored.Version, stored.Version);
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.SaveUserRuleAsync(request with { RequestId = Guid.NewGuid(), Id = null }, 1, default));
        Assert.Single(await store.RulesAsync(default));
        Assert.Equal(4L, await db.Scalar("SELECT count(*) FROM planning.daily_events WHERE action='AssignmentChanged'"));
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingAutomaticallyIncludesYesterdayAndOlderButNotTodayOrFutureAdmissions()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql("UPDATE planning.episodes SET in_date='2026-12-14'");
        var yesterday = Assert.Single((await DailyPage(store)).Items); // No preview or publication.
        var audit = await db.Scalar("SELECT count(*) FROM planning.daily_events");
        var unchanged = Assert.Single((await DailyPage(store)).Items);
        Assert.Equal(yesterday.Version, unchanged.Version);
        Assert.Equal(audit, await db.Scalar("SELECT count(*) FROM planning.daily_events"));
        await db.Sql("UPDATE planning.episodes SET in_date='2026-12-15'");
        Assert.Empty((await DailyPage(store)).Items);
        await db.Sql("UPDATE planning.episodes SET in_date='2026-12-16'");
        Assert.Empty((await DailyPage(store)).Items);
        await db.Sql("UPDATE planning.episodes SET in_date='2026-12-01'");
        Assert.Equal(yesterday.Id, Assert.Single((await DailyPage(store)).Items).Id);
        await db.Sql("INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT gen_random_uuid(),episode_id,'CHEMICAL SIBLING','CHEMICAL SIBLING','CHEMICAL SIBLING','CHEMICAL','Manual' FROM planning.executions LIMIT 1");
        Assert.False(Assert.Single((await DailyPage(store)).Items).ClosingCandidate);
        await db.Sql("UPDATE planning.executions SET laboratory='CHEMICAL'");
        Assert.Empty((await DailyPage(store)).Items);
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingReportListCheckRemovesEvenCompletedLabWorkAndUncheckRestoresItsHistory()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var row = Assert.Single((await DailyPage(store)).Items);
        await store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Complete"), 1, false, default);
        Assert.True(Assert.Single((await DailyPage(store, day: DailyDay.AddDays(1))).Items).Completed);
        var report = Assert.Single((await db.Store.ReportListAsync(new(), default)).Items);
        await db.Store.CheckReportAsync(new([new(row.ExecutionId, report.Version)], true, "Check real de Report List en fixture", AdminOverride: true), 1, true, default);
        Assert.Empty((await DailyPage(store)).Items);
        Assert.Empty((await DailyPage(store, day: DailyDay.AddDays(1))).Items);
        await Assert.ThrowsAsync<PlanningConflictException>(() => store.MarkAsync(new(Guid.NewGuid(), [new(row.Id, row.Version)], "Prepare"), 1, false, default));
        report = Assert.Single((await db.Store.ReportListAsync(new(View: "Checked"), default)).Items);
        await db.Store.CheckReportAsync(new([new(row.ExecutionId, report.Version)], false, "Corrección real de Report List en fixture", AdminOverride: true), 1, true, default);
        var restored = Assert.Single((await DailyPage(store)).Items);
        Assert.Equal(row.Id, restored.Id); Assert.True(restored.Completed);
        Assert.Contains(await store.EventsAsync(DailyDay, row.Id, 1, true, default), e => e.Action == "Complete");
    }

    [DailyDatabaseTheory]
    [InlineData("Subcontract")][InlineData("AwaitingSample")]
    public async Task DailyProgrammingCentralWorkflowImmediatelyRemovesWorkAndRestoresItWhenReleased(string kind)
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql(PlanningWorkflowSchema.Sql + ReprocessExecutionSchema.Sql);
        var row = Assert.Single((await DailyPage(store)).Items);
        var preview = await db.Store.PreviewWorkflowAsync(new([row.ExecutionId], []), default);
        var saved = await db.Store.CreateWorkflowAsync(new(Guid.NewGuid(), kind, preview.Items, preview.Revision, "Gestión central sintética", kind == "Subcontract" ? "Proveedor de prueba" : null), 1, default);
        Assert.Empty((await DailyPage(store)).Items);
        var workflow = Assert.Single((await db.Store.WorkflowsAsync(new(), default)).Items);
        await db.Store.DecideWorkflowAsync(saved.CaseIds[0], new(Guid.NewGuid(), workflow.Version, "Resolved", "Regreso de la prueba al laboratorio"), 1, default);
        Assert.Equal(row.Id, Assert.Single((await DailyPage(store)).Items).Id);
    }

    [DailyDatabaseTheory]
    [InlineData("Reprocess")][InlineData("Reanalysis")]
    public async Task DailyProgrammingRepeatUsesItsOwnExecutionAndRemainsUntilItsOwnReportCheck(string kind)
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql(PlanningWorkflowSchema.Sql + ReprocessExecutionSchema.Sql);
        var original = Assert.Single((await DailyPage(store)).Items);
        await store.MarkAsync(new(Guid.NewGuid(), [new(original.Id, original.Version)], "Complete"), 1, false, default);
        var source = Assert.Single((await db.Store.ReportListAsync(new(), default)).Items);
        await db.Store.CheckReportAsync(new([new(original.ExecutionId, source.Version)], true, "Check de la ejecución original", AdminOverride: true), 1, true, default);
        var preview = await db.Store.PreviewWorkflowAsync(new([original.ExecutionId], []), default);
        await db.Store.CreateWorkflowAsync(new(Guid.NewGuid(), kind, preview.Items, preview.Revision, "Nueva ejecución de prueba sintética"), 1, default);
        var childId = Assert.Single((await db.Store.WorkflowsAsync(new(), default)).Items).GeneratedExecutionId;
        var imported = await db.Store.PreviewAsync(Input(Summary(), Report()), 1, default);
        await db.Store.ConfirmAsync(imported.Id, 1, default);
        Assert.Equal(2L, await db.Scalar("SELECT count(*) FROM planning.executions"));
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.source_rows s JOIN planning.executions x ON x.id=s.execution_id WHERE x.execution_type IN ('Reprocess:v1','Reanalysis:v1')"));
        // A repeat is explicitly reissued even for a closed JOB and same-day admission.
        await db.Sql("UPDATE planning.episodes SET in_date='2026-12-15',official_fields='{" + "\"sampleStatus\":\"Report Closed\"}'::jsonb");
        var repeat = Assert.Single((await DailyPage(store)).Items);
        Assert.NotEqual(original.ExecutionId, repeat.ExecutionId); Assert.False(repeat.Completed); Assert.False(repeat.Prepared);
        Assert.Equal(kind + ":v1", repeat.ExecutionType);
        Assert.Equal(childId, repeat.ExecutionId);
        var central = Assert.Single((await db.Store.QueryAsync(new(Search: original.Job, Projection: "Jobs"), default)).Items, r => r.ExecutionId == repeat.ExecutionId);
        Assert.Equal(kind, central.WorkflowKind); Assert.True(central.InCurrentPlanning);
        Assert.Equal(repeat.ExecutionId, Assert.Single((await DailyPage(store, day: DailyDay.AddDays(1))).Items).ExecutionId);
        var pending = Assert.Single((await db.Store.ReportListAsync(new(), default)).Items);
        await db.Store.CheckReportAsync(new([new(repeat.ExecutionId, pending.Version)], true, "Check propio de la repetición", AdminOverride: true), 1, true, default);
        Assert.Empty((await DailyPage(store)).Items);
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingReprocessUpgradeKeepsLegacySuspensionsAndFailsClearlyBeforeInstalling()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        await db.Sql(PlanningWorkflowSchema.Sql);
        var row = Assert.Single((await DailyPage(store)).Items);
        var preview = await db.Store.PreviewWorkflowAsync(new([row.ExecutionId], []), default);
        var request = new PlanningWorkflowCreate(Guid.NewGuid(), "Reprocess", preview.Items, preview.Revision, "Reproceso sintético independiente");
        var error = await Assert.ThrowsAsync<PlanningValidationException>(() => db.Store.CreateWorkflowAsync(request, 1, default));
        Assert.Contains("20261215_02_reprocess_execution.sql", error.Message);
        Assert.Equal(0L, await db.Scalar("SELECT count(*) FROM planning.execution_workflows"));
        await db.Sql($"INSERT INTO planning.execution_workflows(id,kind,execution_id,reason,created_by) VALUES(gen_random_uuid(),'Reprocess','{row.ExecutionId:D}','Suspensión histórica sintética',1)");
        var workspace = new DirectoryInfo(AppContext.BaseDirectory);
        const string relative = "scripts/daily-programming/20261215_02_reprocess_execution.sql";
        while (workspace is not null && !File.Exists(Path.Combine(workspace.FullName, relative))) workspace = workspace.Parent;
        Assert.NotNull(workspace);
        var deployment = await File.ReadAllTextAsync(Path.Combine(workspace.FullName, relative));
        await db.Sql(deployment);
        await db.Sql(deployment);
        var legacy = Assert.Single((await db.Store.WorkflowsAsync(new(), default)).Items);
        Assert.Null(legacy.GeneratedExecutionId); Assert.Equal(row.ExecutionId, legacy.ExecutionId);
        Assert.Empty((await DailyPage(store)).Items);
        await db.Store.DecideWorkflowAsync(legacy.Id, new(Guid.NewGuid(), legacy.Version, "Resolved", "Retomar suspensión histórica"), 1, default);
        Assert.Equal(row.ExecutionId, Assert.Single((await DailyPage(store)).Items).ExecutionId);
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingCentralArchiveAndDeletionRemoveTheWorkWithoutDeletingExecutionOrNotes()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var row = Assert.Single((await DailyPage(store)).Items);
        await store.CommentAsync(row.Id, new(Guid.NewGuid(), row.Version, "Nota anterior al retiro central"), 1, false, default);
        await db.Sql("CREATE TABLE public.planificacion_activa(id bigserial PRIMARY KEY);" + ReactPlanningSchema.Sql);
        await db.Sql($"INSERT INTO public.planificacion_activa(id) VALUES(10); INSERT INTO planning.react_execution_links(execution_id,react_row_id,disposition,reason,policy_version) VALUES('{row.ExecutionId:D}',10,'Active','Admisión explícita de fixture','fixture')");
        Assert.Equal(row.Id, Assert.Single((await DailyPage(store)).Items).Id);
        await db.Sql("UPDATE planning.react_execution_links SET disposition='ManualArchived'");
        Assert.Empty((await DailyPage(store)).Items);
        await db.Sql("UPDATE planning.react_execution_links SET disposition='Active'");
        Assert.Equal(1, Assert.Single((await DailyPage(store)).Items).Comments);
        await db.Sql("DELETE FROM public.planificacion_activa WHERE id=10");
        Assert.Empty((await DailyPage(store)).Items);
        Assert.Empty((await DailyPage(store, day: DailyDay.AddDays(1))).Items);
        Assert.Equal(1L, await db.Scalar("SELECT count(*) FROM planning.executions"));
        Assert.Contains(await store.EventsAsync(DailyDay, row.Id, 1, true, default), e => e.Reason == "Nota anterior al retiro central");
    }

    [PlanningDatabaseFact]
    public async Task DailyProgrammingClosingUsesTheWholeReportListJobAcrossDatesLaboratoriesAndLabCompletion()
    {
        await using var db = await TestDatabase.Create(); var store = await DailySetup(db);
        var original = Assert.Single((await DailyPage(store)).Items);
        Assert.True(original.ClosingCandidate); Assert.True(original.Overdue);
        var episode = Guid.NewGuid(); var other = Guid.NewGuid();
        await db.Sql($"""
            INSERT INTO planning.episodes(id,job,source_in_date,in_date,due_date)
            VALUES('{episode:D}','J1','2026-12-15','2026-12-15','2026-12-18');
            INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin)
            VALUES('{other:D}','{episode:D}','AZO','AZO','AZO','PHYSICAL','Manual');
            """);
        Assert.Equal(2, (await db.Store.ReportListAsync(new(Search: "J1"), default)).Total);
        // The new admission is outside today's queue, but it still prevents a false closing label.
        Assert.False(Assert.Single((await DailyPage(store)).Items).ClosingCandidate);
        await db.Sql($"UPDATE planning.executions SET laboratory='CHEMICAL' WHERE id='{other:D}'");
        Assert.False(Assert.Single((await store.QueryAsync(new(DailyDay, TechnicianId: 1, Search: original.Job), 1, false, true, false, default)).Items).ClosingCandidate);
        var remaining = Assert.Single((await db.Store.ReportListAsync(new(Search: "J1"), default)).Items, r => r.Execution.ExecutionId == other);
        await db.Store.CheckReportAsync(new([new(other, remaining.Version)], true, "Check de la otra prueba del JOB", AdminOverride: true), 1, true, default);
        var closing = Assert.Single((await DailyPage(store)).Items);
        Assert.True(closing.ClosingCandidate); Assert.True(closing.Overdue);
        await store.MarkAsync(new(Guid.NewGuid(), [new(closing.Id, closing.Version)], "Complete"), 1, false, default);
        var completed = Assert.Single((await DailyPage(store)).Items);
        Assert.True(completed.Completed); Assert.True(completed.ClosingCandidate); Assert.True(completed.Overdue);
        var own = Assert.Single((await db.Store.ReportListAsync(new(Search: "J1"), default)).Items);
        await db.Store.CheckReportAsync(new([new(original.ExecutionId, own.Version)], true, "Check de la última prueba del JOB", AdminOverride: true), 1, true, default);
        Assert.Empty((await DailyPage(store)).Items);
    }
}
