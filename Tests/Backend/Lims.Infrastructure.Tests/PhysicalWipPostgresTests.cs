using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalWipTabsRetainCompletedRowsUseActualPrerequisitesCountsAndPersistentActorStamps()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        await db.Sql("UPDATE planning.actors SET nombre='Synthetic cutting technician' WHERE id=1");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var initial=await store.QueryAsync(new(Tab:"Cut"),default);Assert.Single(initial.Items);Assert.Equal(1,initial.Counts!["Cut"]);Assert.Equal(0,initial.Counts["Laundry"]);Assert.Equal(0,initial.Counts["Prepare"]);
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);
        var request=Scan("Cut",sticker.Barcode) with{Shift="Nocturno"};
        var marked=await store.ScanAsync(request,1,default);Assert.Equal("Success",marked.Outcome);Assert.Equal(1,marked.Counts!["Cut"]);Assert.Equal(1,marked.Counts["Prepare"]);Assert.Equal(0,marked.Counts["Verify"]);
        var stamp=marked.Row!.Stamps!["Cut"];Assert.Equal("Synthetic cutting technician",stamp.ActorName);Assert.Equal(1,stamp.ActorId);Assert.Equal("Nocturno",stamp.Shift);
        Assert.Equal("Duplicate",(await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default)).Outcome);
        Assert.Equal("Success",(await store.ScanAsync(request,1,default)).Outcome);
        Assert.Single((await store.QueryAsync(new(Tab:"Cut"),default)).Items);Assert.Single((await store.QueryAsync(new(Tab:"Prepare"),default)).Items);Assert.Empty((await store.QueryAsync(new(Tab:"Laundry"),default)).Items);
        var filtered=await store.QueryAsync(new(Search:"DOESNOTEXIST",Tab:"Cut"),default);Assert.Empty(filtered.Items);Assert.Equal(1,filtered.Counts!["General"]);Assert.Equal(1,filtered.Counts["Cut"]);
        var reopened=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var persisted=Assert.Single((await reopened.QueryAsync(new(Tab:"Cut"),default)).Items);Assert.Equal(stamp,persisted.Stamps!["Cut"]);Assert.Equal("Done",persisted.States["Cut"]);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_events WHERE action='StationCompleted'"));
        var form=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic Method","","Synthetic fabric",1),1,default));
        await store.ScanAsync(Scan("Prepare",sticker.Barcode),1,default);Assert.Single((await store.QueryAsync(new(Tab:"Verify"),default)).Items);Assert.Single((await store.QueryAsync(new(Tab:"Prepare"),default)).Items);
        var verification=await store.ScanAsync(Scan("Verify",sticker.Barcode),1,default);Assert.Equal("Open",verification.Outcome);Assert.Equal("Pending",verification.Row!.States["Verify"]);Assert.True((await store.FormsAsync(sticker.RunId,default)).Single(f=>f.Id==form.Id).Prepared);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_prints"));
        await store.ConfigureRouteAsync(Guid.NewGuid(),new("CROCKING",null,2,["Cut","Laundry","Prepare","Verify"]),"Synthetic explicit wash route",1,default);
        await db.Sql("INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT gen_random_uuid(),episode_id,original_test,test_key,equivalence,laboratory,origin FROM planning.executions LIMIT 1");
        Assert.Empty((await store.QueryAsync(new(Tab:"Laundry"),default)).Items);
        var wash=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);
        await store.ScanAsync(Scan("Cut",wash.Barcode),1,default);
        Assert.Equal(wash.RunId,Assert.Single((await store.QueryAsync(new(Tab:"Laundry"),default)).Items).RunId);
        Assert.DoesNotContain((await store.QueryAsync(new(Tab:"Prepare"),default)).Items,r=>r.RunId==wash.RunId);
        await Assert.ThrowsAsync<Lims.Application.Planning.PlanningValidationException>(()=>store.ScanAsync(Scan("Prepare",wash.Barcode),1,default));
        await store.ScanAsync(Scan("Laundry",wash.Barcode),1,default);
        Assert.Contains((await store.QueryAsync(new(Tab:"Prepare"),default)).Items,r=>r.RunId==wash.RunId);
        Assert.Single((await store.QueryAsync(new(Tab:"Laundry"),default)).Items);
    }
    [PlanningDatabaseFact]public async Task PhysicalWipCountsAndSearchUseTheWholeSourceBeyondFiveHundredVisibleRows()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        await db.Sql("INSERT INTO planning.episodes(id,job,buyer,vendor,service,in_date,due_date) SELECT gen_random_uuid(),'SYNTHETICPAGING'||i,'Synthetic buyer','Synthetic vendor','Regular',current_date,current_date FROM generate_series(1,500) AS i;INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT gen_random_uuid(),id,'CROCKING','CROCKING','CROCKING','PHYSICAL','Manual' FROM planning.episodes WHERE job LIKE 'SYNTHETICPAGING%';");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var first=await store.QueryAsync(new(Tab:"Cut"),default);Assert.Equal(500,first.Items.Count);Assert.Equal(501,first.Total);Assert.Equal(501,first.Counts!["General"]);Assert.Equal(501,first.Counts["Cut"]);Assert.DoesNotContain(first.Items,r=>r.Job=="SYNTHETICPHYSICAL");
        Assert.Single((await store.QueryAsync(new(Page:2,Tab:"Cut"),default)).Items);
        Assert.Equal("SYNTHETICPHYSICAL",Assert.Single((await store.QueryAsync(new(Search:"SYNTHETICPHYSICAL",Tab:"Cut"),default)).Items).Job);
        var absent=await store.QueryAsync(new(Customer:"Missing client",Tab:"Cut"),default);Assert.Empty(absent.Items);Assert.Equal(501,absent.Counts!["Cut"]);
    }
}
