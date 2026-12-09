using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalPlanningLoadsWithoutInstallingTrackingTablesAndDoesNotInventStationStates()
    {
        await using var db=await TestDatabase.Create();
        await db.Sql($"INSERT INTO planning.episodes(id,job,buyer,vendor,service,in_date,due_date) VALUES('{PhysicalEpisode}','SYNTHETICPHYSICAL','Synthetic buyer','Synthetic vendor','Regular',current_date,current_date);INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) VALUES('{PhysicalExecution}','{PhysicalEpisode}','CROCKING','CROCKING','CROCKING','PHYSICAL','Manual');");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var status=await store.AvailabilityAsync(default);Assert.False(status.TrackingReady);Assert.Contains("physical_runs",status.MissingRelations);
        var page=await store.QueryAsync(new(),default);var row=Assert.Single(page.Items);Assert.False(page.Availability!.TrackingReady);Assert.Null(row.RunId);Assert.All(row.States.Values,s=>Assert.Equal("Unavailable",s));
        Assert.Empty((await store.QueryAsync(new(PendingStation:"Cut"),default)).Items);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default));
        Assert.Equal(0L,await db.Scalar("SELECT count(*) FROM pg_tables WHERE schemaname='planning' AND tablename='physical_runs'"));
        await db.Sql(PhysicalSchema.Sql);
        await db.Sql($"UPDATE planning.executions SET digitized_at=now() WHERE id='{PhysicalExecution}'");
        Assert.True((await store.AvailabilityAsync(default)).TrackingReady);
        var enabled=Assert.Single((await store.QueryAsync(new(),default)).Items);Assert.Equal("Pending",enabled.States["Cut"]);Assert.Equal("NA",enabled.States["Laundry"]);Assert.Null(enabled.Schedule);
    }
}
