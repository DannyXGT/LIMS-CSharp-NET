using Lims.Infrastructure.Planning;
using Npgsql;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    private static string DeploymentSql(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"DeploymentSql",name+"-cierres-gestiones.sql"));
    private const string BaseMigrationHistory = """
        CREATE TABLE public."__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY,"ProductVersion" varchar(32) NOT NULL);
        INSERT INTO public."__EFMigrationsHistory" VALUES
          ('20261116190000_AddPlanningWorkspace','10.0.10'),
          ('20261116220000_AddPlanningExecutionNotes','10.0.10'),
          ('20261117220000_AddPlanningJobControls','10.0.10'),
          ('20261118010000_AddPlanningOfficialState','10.0.10'),
          ('20261118180000_AddPlanningReviewDecisions','10.0.10'),
          ('20261119120000_SeparatePlanningIdentity','10.0.10');
        """;

    [Fact]
    public void DeploymentSqlContainsAuthoritativeMigrationDdl()
    {
        var sql=DeploymentSql("upgrade");
        foreach(var ddl in new[]{ReportListSchema.Sql,ReportScheduleSchema.Sql,ReportClosureSchema.Sql,PlanningWorkflowSchema.Sql})
            Assert.Contains(string.Concat(ddl.Where(c=>!char.IsWhiteSpace(c))),string.Concat(sql.Where(c=>!char.IsWhiteSpace(c))),StringComparison.Ordinal);
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlUpgradesBaselinePreservesCaptureAndHistoryAndCanRepeat()
    {
        await using var db=await TestDatabase.Create(false);
        await db.Sql(PlanningIdentitySchema.Sql+PlanningIdentitySchema.AccessSql+BaseMigrationHistory);
        await using var identity=new PlanningIdentityDatabase(db.ConnectionString);
        await identity.RegisterActorAsync(db._database,1,default);
        var preview=await db.Store.PreviewAsync(Input(Summary(),Report()),1,default);
        await db.Store.ConfirmAsync(preview.Id,1,default);
        await db.Sql("UPDATE planning.executions SET digitized_at='2026-12-14 12:00:00+00',tested_on='2026-12-14',digitized_by='Actor original',version=9");
        var before=await db.Scalar("SELECT jsonb_agg(to_jsonb(x) ORDER BY id)::text FROM planning.executions x");
        var audit=await db.Scalar("SELECT jsonb_agg(to_jsonb(h) ORDER BY id)::text FROM planning.history h");
        var revision=await db.Scalar("SELECT value FROM planning.revision");
        await db.Sql(DeploymentSql("preflight"));
        await db.Sql(DeploymentSql("upgrade"));
        await db.Sql(DeploymentSql("upgrade"));
        Assert.Equal(10L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(before,await db.Scalar("SELECT jsonb_agg(to_jsonb(x) ORDER BY id)::text FROM planning.executions x"));
        Assert.Equal(audit,await db.Scalar("SELECT jsonb_agg(to_jsonb(h) ORDER BY id)::text FROM planning.history h"));
        Assert.Equal(revision,await db.Scalar("SELECT value FROM planning.revision"));
        Assert.Empty((await db.Store.WorkflowsAsync(new(),default)).Items);
        await db.Store.ClosureWorkspaceAsync(new(),default);
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlPreservesExistingClosureFollowupsWhenOnlyWorkflowsArePending()
    {
        await using var db=await TestDatabase.Create();
        await db.Sql(BaseMigrationHistory+"""
            INSERT INTO public."__EFMigrationsHistory" VALUES
              ('20261119180000_AddExecutionReportList','10.0.10'),
              ('20261120120000_AddReportScheduleReview','10.0.10'),
              ('20261124150000_AddReportClosureFollowUp','10.0.10');
            INSERT INTO planning.report_closure_followups(job,fingerprint,snapshot,state,notes,updated_by)
              VALUES('LOCAL-FIXTURE','01234567890123456789012345678901','{"preserve":true}','Seen','Seguimiento existente',1);
            """);
        var before=await db.Scalar("SELECT to_jsonb(f)::text FROM planning.report_closure_followups f");
        await db.Sql(DeploymentSql("upgrade"));
        await db.Sql(DeploymentSql("upgrade"));
        Assert.Equal(before,await db.Scalar("SELECT to_jsonb(f)::text FROM planning.report_closure_followups f"));
        Assert.Equal(10L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlReadOnlyDiagnosticWorksWithoutMigrationHistory()
    {
        await using var db=await TestDatabase.Create();
        var revision=await db.Scalar("SELECT value FROM planning.revision");
        await db.Sql(DeploymentSql("preflight"));
        Assert.Equal(revision,await db.Scalar("SELECT value FROM planning.revision"));
        Assert.Equal(true,await db.Scalar("SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NULL"));
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlRejectsMissingBaseMigrationWithoutChanges()
    {
        await using var db=await TestDatabase.Create(false);
        await db.Sql(PlanningIdentitySchema.Sql+BaseMigrationHistory+"DELETE FROM public.\"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%SeparatePlanningIdentity'");
        var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Sql(DeploymentSql("upgrade")));
        Assert.Contains("SeparatePlanningIdentity",error.MessageText,StringComparison.Ordinal);
        Assert.Equal(5L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(true,await db.Scalar("SELECT to_regclass('planning.report_checks') IS NULL"));
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlRejectsUnregisteredExistingObjectsAndRollsBackEarlierMigrations()
    {
        await using var db=await TestDatabase.Create(false);
        await db.Sql(PlanningIdentitySchema.Sql+BaseMigrationHistory+"CREATE TABLE planning.execution_workflows(fixture text); INSERT INTO planning.execution_workflows VALUES('preserve')");
        var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Sql(DeploymentSql("upgrade")));
        Assert.Equal(PostgresErrorCodes.DuplicateTable,error.SqlState);
        Assert.Equal("preserve",await db.Scalar("SELECT fixture FROM planning.execution_workflows"));
        Assert.Equal(6L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(true,await db.Scalar("SELECT to_regclass('planning.report_checks') IS NULL AND to_regclass('planning.report_sessions') IS NULL AND to_regclass('planning.report_closure_followups') IS NULL"));
    }

    [PlanningDatabaseFact]
    public async Task DeploymentSqlRejectsRecordedMigrationWithMissingColumnAndRollsBackWorkflows()
    {
        await using var db=await TestDatabase.Create();
        await db.Sql(BaseMigrationHistory+"""
            INSERT INTO public."__EFMigrationsHistory" VALUES
              ('20261119180000_AddExecutionReportList','10.0.10'),
              ('20261120120000_AddReportScheduleReview','10.0.10'),
              ('20261124150000_AddReportClosureFollowUp','10.0.10');
            ALTER TABLE planning.report_closure_followups DROP COLUMN notes;
            """);
        var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Sql(DeploymentSql("upgrade")));
        Assert.Contains("report_closure_followups.notes",error.MessageText,StringComparison.Ordinal);
        Assert.Equal(9L,await db.Scalar("SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(true,await db.Scalar("SELECT to_regclass('planning.execution_workflows') IS NULL"));
    }
}
