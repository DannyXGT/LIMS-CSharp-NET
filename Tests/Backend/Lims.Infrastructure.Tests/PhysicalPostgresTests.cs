using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

// All jobs, methods, templates and renderer bytes in this fixture are explicitly synthetic.
public sealed partial class PlanningPostgresTests
{
    private static readonly Guid PhysicalEpisode=Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"),PhysicalExecution=Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static async Task SeedPhysical(TestDatabase db)
    {
        await db.Sql(PhysicalSchema.Sql);
        await db.Sql($"INSERT INTO planning.episodes(id,job,buyer,vendor,service,in_date,due_date) VALUES('{PhysicalEpisode}','SYNTHETIC-PHYSICAL','Synthetic buyer','Synthetic vendor','Regular',current_date,current_date);INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) VALUES('{PhysicalExecution}','{PhysicalEpisode}','CROCKING','CROCKING','CROCKING','PHYSICAL','Manual');");
        // Existing visibility rules exclude hyphens in jobs. Keep the synthetic label without a hyphen.
        await db.Sql("UPDATE planning.episodes SET job='SYNTHETICPHYSICAL'");
    }
    private static PhysicalScan Scan(string mode,string code,Guid? request=null,IReadOnlyList<Guid>? forms=null)=>new(request??Guid.NewGuid(),mode,code,"SYNTHETIC-STATION",forms);
    private sealed class SyntheticPhysicalRenderer:IPhysicalDocumentRenderer
    {
        public bool Fail{get;set;}public int Calls{get;private set;}
        public Task<PhysicalRenderedDocument> RenderAsync(PhysicalTemplate definition,IReadOnlyDictionary<string,string> values,CancellationToken ct)
        {
            Calls++;if(Fail)throw new IOException("Synthetic storage/converter failure");using var bytes=new MemoryStream();
            using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true))
            {
                using(var writer=new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))writer.Write("<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'/>");
                using(var writer=new StreamWriter(zip.CreateEntry("xl/workbook.xml").Open()))writer.Write("<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'/>");
            }
            using var document=new PdfSharp.Pdf.PdfDocument();document.AddPage();using var pdf=new MemoryStream();document.Save(pdf,false);return Task.FromResult(new PhysicalRenderedDocument(pdf.ToArray(),bytes.ToArray()));
        }
    }
    private static PhysicalOptions PhysicalConfiguration(string root)=>new(){ReportRoot=root,Templates=[new("synthetic-template","SYNTHETIC-NOT-OFFICIAL","1","ISO","Synthetic Method","SYNTHETIC","not-an-official-template.xlsx",new Dictionary<string,string>(),["dry"],["dry"],true)]};
    [PlanningDatabaseFact]public async Task PhysicalWorksheetIncludesOnlyPhysicalAndIsIdempotentAcrossConcurrentUsersAndNewTests()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        await db.Sql("INSERT INTO planning.actors(id,nombre) VALUES(2,'Segundo actor sintético')");
        await db.Sql($"INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) VALUES(gen_random_uuid(),'{PhysicalEpisode}','AZO','AZO','AZO','ANALYTICAL','Manual');");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var requests=Enumerable.Range(0,8).Select(i=>store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL") with{Station="SYNTHETIC-"+(i%2)},i%2+1,default));
        var responses=await Task.WhenAll(requests);Assert.Equal(1,responses.Sum(r=>r.Stickers.Count));var sticker=responses.SelectMany(r=>r.Stickers).Single();
        Assert.Equal("CROCKING",sticker.Test);var row=Assert.Single((await store.QueryAsync(new(),default)).Items);Assert.Equal("Pending",row.States["Cut"]);Assert.Equal("NA",row.States["Laundry"]);
        var concurrent=await Task.WhenAll(Enumerable.Range(0,8).Select(i=>store.ScanAsync(Scan("Cut",sticker.Barcode) with{Station="SYNTHETIC-"+(i%2)},i%2+1,default)));Assert.Single(concurrent,r=>r.Outcome=="Success");Assert.Equal(7,concurrent.Count(r=>r.Outcome=="Duplicate"));
        var idempotent=Scan("Cut",sticker.Barcode);var first=await store.ScanAsync(idempotent,1,default);var retry=await store.ScanAsync(idempotent,1,default);Assert.Equal(first.Row!.Version,retry.Row!.Version);Assert.Equal(first.Row.States["Cut"],retry.Row.States["Cut"]);
        Assert.Equal("Done",first.Row!.States["Cut"]);Assert.Equal("Duplicate",(await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default)).Outcome);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_events WHERE action='StationCompleted'"));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Laundry",sticker.Barcode),1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Cut","PH999ZZ"),1,default));
        await db.Sql($"INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) VALUES(gen_random_uuid(),'{PhysicalEpisode}','SYNTHETICUNCONFIGURED','SYNTHETICUNCONFIGURED','SYNTHETICUNCONFIGURED','PHYSICAL','Manual');");
        var added=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Cut",added.Barcode),1,default));
        await store.ConfigureRouteAsync(Guid.NewGuid(),new("SYNTHETICUNCONFIGURED",null,1,["Cut","Verify"]),"Ruta explícita para la obligación sintética",1,default);
        Assert.Equal("Done",(await store.ScanAsync(Scan("Cut",added.Barcode),1,default)).Row!.States["Cut"]);
        Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.physical_stickers"));
    }
    [PlanningDatabaseFact]public async Task PhysicalMultipleFormatsPartialPreparationPersistenceAndOptimisticConcurrency()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var forms=await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Method read from synthetic worksheet","","Fabric",2),1,default);
        Assert.Equal(2,forms.Select(f=>f.Id).Distinct().Count());Assert.Equal("Pending",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Prepare"]);
        Assert.Equal("Open",(await store.ScanAsync(Scan("Prepare",sticker.Barcode),1,default)).Outcome);
        var first=await store.ScanAsync(Scan("Prepare",sticker.Barcode,forms:[forms[0].Id]),1,default);Assert.Equal("Partial",first.Row!.States["Prepare"]);
        var second=await store.ScanAsync(Scan("Prepare",sticker.Barcode,forms:[forms[1].Id]),1,default);Assert.Equal("Done",second.Row!.States["Prepare"]);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_prints"));
        var saved=await store.SaveResultsAsync(forms[0].Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","4-5"}}),1,false,default);Assert.Equal(1,saved.Version);
        var reopened=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());Assert.Equal("4-5",(await reopened.FormsAsync(sticker.RunId,default)).Single(f=>f.Id==saved.Id).Results["dry"]);
        await Assert.ThrowsAsync<PlanningConflictException>(()=>store.SaveResultsAsync(saved.Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","1"}}),1,false,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.IssueAsync(saved.Id,new(Guid.NewGuid(),1,"Synthetic issue"),1,default));
        var config=PhysicalConfiguration(Path.GetTempPath());config.Templates[0]=config.Templates[0] with{Method=forms[0].Method};
        var configuredStore=new PhysicalStore(db._database,config,new SyntheticPhysicalRenderer());var bound=await configuredStore.BindTemplateAsync(saved.Id,new(Guid.NewGuid(),saved.Version,"synthetic-template","Synthetic template now supplied"),1,default);
        Assert.Equal(saved.Id,bound.Id);Assert.Equal("4-5",bound.Results["dry"]);Assert.Equal(saved.Version+1,bound.Version);
    }
    [PlanningDatabaseFact]public async Task PhysicalDocumentsFailSafelyRetryOnceAndPreservePreviousRevisionAndAudit()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var renderer=new SyntheticPhysicalRenderer();var root=Path.Combine(Path.GetTempPath(),"lims-physical-test-"+Guid.NewGuid().ToString("N"));
        try
        {
            var store=new PhysicalStore(db._database,PhysicalConfiguration(root),renderer);var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
            var forms=await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic Method","synthetic-template","Synthetic component",2),1,default);
            Assert.NotEmpty(await store.BlankFormAsync(forms[0].Id,1,"",default));await Assert.ThrowsAsync<PlanningValidationException>(()=>store.BlankFormAsync(forms[0].Id,1,"",default));
            await store.ScanAsync(Scan("Prepare",sticker.Barcode,forms:forms.Select(f=>f.Id).ToArray()),1,default);
            var saved=await store.SaveResultsAsync(forms[0].Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","4-5"}}),1,false,default);
            renderer.Fail=true;var request=new PhysicalFormAction(Guid.NewGuid(),saved.Version,"Synthetic finalization");var failed=await store.IssueAsync(saved.Id,request,1,default);Assert.Equal("Failed",failed.State);
            Assert.NotEqual("Done",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Verify"]);Assert.Equal("4-5",(await store.FormsAsync(sticker.RunId,default)).Single(f=>f.Id==saved.Id).Results["dry"]);
            renderer.Fail=false;var report=await store.IssueAsync(saved.Id,request,1,default);Assert.Equal(failed.Id,report.Id);Assert.Equal("Stored",report.State);
            var download=await store.DownloadAsync(report.Id,false,default);var original=await File.ReadAllBytesAsync(download.Path);var calls=renderer.Calls;
            Assert.Equal(report.Id,(await store.IssueAsync(saved.Id,request,1,default)).Id);Assert.Equal(calls,renderer.Calls);Assert.Single(await store.ReportsAsync(saved.Id,default));
            Assert.Equal("Partial",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Verify"]);
            await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveResultsAsync(saved.Id,new(Guid.NewGuid(),saved.Version,new Dictionary<string,string>{{"dry","3"}}),1,false,default));
            var corrected=await store.SaveResultsAsync(saved.Id,new(Guid.NewGuid(),saved.Version,new Dictionary<string,string>{{"dry","3"}},"Synthetic authorized correction"),1,true,default);
            var revision=await store.IssueAsync(saved.Id,new(Guid.NewGuid(),corrected.Version,"Synthetic correction report"),1,default);Assert.NotEqual(report.Id,revision.Id);Assert.Equal(2,revision.Revision);Assert.Equal(original,await File.ReadAllBytesAsync(download.Path));
            var other=await store.SaveResultsAsync(forms[1].Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","5"}}),1,false,default);await store.IssueAsync(other.Id,new(Guid.NewGuid(),other.Version,"Synthetic second format"),1,default);
            Assert.Equal("Done",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Verify"]);Assert.Contains(await store.HistoryAsync(sticker.RunId,default),e=>e.Action=="ResultsCorrected");
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [PlanningDatabaseFact]public async Task PhysicalPrintReservationsPreventTwoComputersAndReprintsKeepIdentity()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);var print=Assert.Single(await store.PrintQueueAsync(default));
        await store.PrintActionAsync(new(Guid.NewGuid(),"Reserved",[print.Id],"SYNTHETIC-A"),1,default);
        await Assert.ThrowsAsync<PlanningConflictException>(()=>store.PrintActionAsync(new(Guid.NewGuid(),"Reserved",[print.Id],"SYNTHETIC-B"),1,default));
        await Assert.ThrowsAsync<PlanningConflictException>(()=>store.PrintActionAsync(new(Guid.NewGuid(),"Submitted",[print.Id],"SYNTHETIC-B"),1,default));
        await store.PrintActionAsync(new(Guid.NewGuid(),"Submitted",[print.Id],"SYNTHETIC-A"),1,default);Assert.Equal("Submitted",Assert.Single(await store.PrintQueueAsync(default)).State);
        await store.PrintActionAsync(new(Guid.NewGuid(),"Confirmed",[print.Id],"SYNTHETIC-A"),1,default);
        var reprinted=await store.StickerActionAsync(new(Guid.NewGuid(),sticker.RunId,"Synthetic explicit reprint",StickerId:sticker.Id),1,default);Assert.Equal(sticker.Id,reprinted.Id);Assert.Equal(sticker.Barcode,reprinted.Barcode);
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_stickers"));Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.physical_prints"));
        Assert.Equal("Pending",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Cut"]);
    }
    [PlanningDatabaseFact]public async Task PhysicalPlanningUpdatesAndRetirementPreserveOperationalHistoryAndRouteSnapshot()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);
        await store.ConfigureRouteAsync(Guid.NewGuid(),new("CROCKING",null,2,["Cut","Laundry","Prepare","Verify"]),"Synthetic future route",1,default);
        Assert.Equal("NA",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Laundry"]);
        await db.Sql($"UPDATE planning.executions SET no_program=true WHERE id='{PhysicalExecution}'");
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Cut",sticker.Barcode),1,default));Assert.Empty((await store.QueryAsync(new(),default)).Items);
        Assert.Single((await store.QueryAsync(new(IncludeInactive:true),default)).Items);Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_stickers"));Assert.NotEmpty(await store.HistoryAsync(sticker.RunId,default));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Sql($"DELETE FROM planning.executions WHERE id='{PhysicalExecution}'"));
        await db.Sql($"UPDATE planning.executions SET no_program=false WHERE id='{PhysicalExecution}'");var current=Assert.Single((await store.QueryAsync(new(),default)).Items);
        var repeated=await store.RepeatAsync(new(Guid.NewGuid(),sticker.RunId,current.Version,"Repetición sintética autorizada"),1,default);Assert.Equal(2,repeated.RunNumber);Assert.NotEqual(sticker.RunId,repeated.RunId);Assert.Equal(2,(await store.RunsAsync(PhysicalExecution,default)).Count);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Cut",sticker.Barcode),1,default));await Assert.ThrowsAsync<PlanningValidationException>(()=>store.StickerActionAsync(new(Guid.NewGuid(),sticker.RunId,"No reutilizar identidad histórica",Additional:true),1,default));
        Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);Assert.Equal(2L,await db.Scalar("SELECT count(*) FROM planning.physical_stickers"));
    }
    [PlanningDatabaseFact]public async Task PhysicalSearchAndLoadUseFullServerDatasetBeyondFirst500()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        await db.Sql("INSERT INTO planning.episodes(id,job,due_date) SELECT md5('physical-episode-'||n)::uuid,'SYNTHETIC'||lpad(n::text,5,'0'),current_date FROM generate_series(1,2500) n;INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT md5('physical-test-'||n)::uuid,md5('physical-episode-'||n)::uuid,'CROCKING','CROCKING','CROCKING','PHYSICAL','Manual' FROM generate_series(1,2500) n;");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var page=await store.QueryAsync(new(),default);Assert.Equal(2501,page.Total);Assert.Equal(500,page.Items.Count);Assert.Single((await store.QueryAsync(new(Search:"SYNTHETIC02500"),default)).Items);
        var timings=new List<double>();for(var i=0;i<12;i++){var timer=Stopwatch.StartNew();await store.QueryAsync(new(Page:i%5+1),default);timings.Add(timer.Elapsed.TotalMilliseconds);}
        var evidence=Environment.GetEnvironmentVariable("LIMS_PHYSICAL_EVIDENCE");if(evidence is not null){Directory.CreateDirectory(evidence);await File.WriteAllTextAsync(Path.Combine(evidence,"synthetic-query-performance.json"),System.Text.Json.JsonSerializer.Serialize(new{Synthetic=true,Rows=2501,PageSize=500,Samples=timings,MedianMs=timings.Order().ElementAt(timings.Count/2),MaxMs=timings.Max()}));}
    }
    [PlanningDatabaseFact]public async Task PhysicalLoadCreates2100DurableLabelsAndRepeatedWorksheetsDoNotDuplicate()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        await db.Sql("INSERT INTO planning.episodes(id,job,due_date) SELECT md5('load-episode-'||n)::uuid,'SYNTHETICLOAD'||n,current_date FROM generate_series(1,21) n;INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin) SELECT md5('load-test-'||j||'-'||n)::uuid,md5('load-episode-'||j)::uuid,'CROCKING','CROCKING','CROCKING','PHYSICAL','Manual' FROM generate_series(1,21) j CROSS JOIN generate_series(1,100) n;");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var timer=Stopwatch.StartNew();
        for(var i=1;i<=21;i++)Assert.Equal(100,(await store.ScanAsync(Scan("Stickers","SYNTHETICLOAD"+i),1,default)).Stickers.Count);
        var elapsed=timer.Elapsed.TotalSeconds;Assert.Equal(2100L,await db.Scalar("SELECT count(*) FROM planning.physical_stickers"));Assert.Equal(2100,(await store.PrintQueueAsync(default)).Count);
        Assert.Equal("Duplicate",(await store.ScanAsync(Scan("Stickers","SYNTHETICLOAD21"),1,default)).Outcome);Assert.Equal(2100L,await db.Scalar("SELECT count(*) FROM planning.physical_prints"));
        var evidence=Environment.GetEnvironmentVariable("LIMS_PHYSICAL_EVIDENCE");if(evidence is not null){Directory.CreateDirectory(evidence);await File.WriteAllTextAsync(Path.Combine(evidence,"synthetic-label-performance.json"),System.Text.Json.JsonSerializer.Serialize(new{Synthetic=true,Labels=2100,Jobs=21,ElapsedSeconds=elapsed,LabelsPerSecond=2100/elapsed,Boundary="Local PostgreSQL; identity, requests and events; no physical printer, network share or production users"}));}
    }
}
