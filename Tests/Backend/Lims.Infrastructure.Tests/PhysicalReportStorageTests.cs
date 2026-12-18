using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

// Disposable local PostgreSQL and local temporary files; these tests never connect to the production SMB share.
public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalReportStorageGroupsByJobAndMethodAndKeepsUnsafeMethodsDistinct()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        var root=Path.Combine(Path.GetTempPath(),"physical-storage-"+Guid.NewGuid().ToString("N"));
        try
        {
            string[] methods=["AATCC TM08-2016e(2022)e","ISO 105:X12:2016","A:B","A?B","../escape","..\\escape","CON",new string('M',140)];
            var options=PhysicalConfiguration(root);var definition=options.Templates[0];options.Templates=methods.Select((method,i)=>definition with{Id="synthetic-storage-"+i,Method=method}).ToList();
            var renderer=new SyntheticPhysicalRenderer();var store=new PhysicalStore(db._database,options,renderer);
            var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
            var forms=new List<PhysicalForm>();
            foreach(var template in options.Templates)forms.Add(Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,template.Family,template.Method,template.Id,"A",1),1,default)));
            await store.PrepareAsync(sticker.RunId,Guid.NewGuid(),"SYNTHETIC-STATION",forms.Select(f=>f.Id).ToArray(),1,default);
            var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var form in forms)
            {
                var saved=await store.SaveResultsAsync(form.Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","4-5"}}),1,false,default);
                var report=await store.IssueAsync(form.Id,new(Guid.NewGuid(),saved.Version,"Synthetic storage layout"),1,default);Assert.Equal("Stored",report.State);
                var pdf=await store.DownloadAsync(report.Id,false,default);var xlsx=await store.DownloadAsync(report.Id,true,default);
                var parts=Path.GetRelativePath(root,pdf.Path).Split(Path.DirectorySeparatorChar);Assert.Equal(3,parts.Length);Assert.Equal("SYNTHETICPHYSICAL",parts[0]);
                Assert.InRange(parts[1].Length,1,64);Assert.DoesNotContain(parts[1],ch=>char.IsControl(ch)||"<>:\"/\\|?*".Contains(ch));Assert.True(folders.Add(parts[1]));
                Assert.Equal(Path.GetDirectoryName(pdf.Path),Path.GetDirectoryName(xlsx.Path));Assert.Contains(form.Id.ToString("N"),parts[2],StringComparison.Ordinal);Assert.Contains(report.Id.ToString("N"),parts[2],StringComparison.Ordinal);Assert.Contains("Rev-01",parts[2],StringComparison.Ordinal);
                Assert.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,pdf.Path,StringComparison.OrdinalIgnoreCase);
                var calls=renderer.Calls;Assert.Equal(report.Id,(await store.IssueAsync(form.Id,new(Guid.NewGuid(),saved.Version,"Repeated issue"),1,default)).Id);Assert.Equal(calls,renderer.Calls);
            }
            Assert.Contains(methods[0],folders);Assert.Equal(methods.Length,Directory.GetDirectories(Path.Combine(root,"SYNTHETICPHYSICAL")).Length);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [PlanningDatabaseFact]public async Task PhysicalReportStoragePinsRetryPathsKeepsOldDownloadsAndNeverOverwritesRevisions()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var root=Path.Combine(Path.GetTempPath(),"physical-storage-retry-"+Guid.NewGuid().ToString("N"));
        try
        {
            var renderer=new SyntheticPhysicalRenderer();var store=new PhysicalStore(db._database,PhysicalConfiguration(root),renderer);
            var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
            var form=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic Method","synthetic-template","A",1),1,default));
            await store.PrepareAsync(sticker.RunId,Guid.NewGuid(),"SYNTHETIC-STATION",[form.Id],1,default);
            var saved=await store.SaveResultsAsync(form.Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","4-5"}}),1,false,default);
            renderer.Fail=true;var request=new PhysicalFormAction(Guid.NewGuid(),saved.Version,"Synthetic failed report");var failed=await store.IssueAsync(form.Id,request,1,default);Assert.Equal("Failed",failed.State);
            var planned=(string)(await db.Scalar($"SELECT pdf_path FROM planning.physical_reports WHERE id='{failed.Id}'"))!;Assert.StartsWith("SYNTHETICPHYSICAL"+Path.DirectorySeparatorChar+"Synthetic Method"+Path.DirectorySeparatorChar,planned,StringComparison.Ordinal);
            await db.Sql($"UPDATE planning.episodes SET job='SYNTHETICRENAMED' WHERE id='{PhysicalEpisode}'");renderer.Fail=false;
            var stored=await store.IssueAsync(form.Id,request,1,default);Assert.Equal(failed.Id,stored.Id);Assert.Equal("Stored",stored.State);
            var first=await store.DownloadAsync(stored.Id,false,default);Assert.Equal(Path.Combine(root,planned),first.Path);var original=await File.ReadAllBytesAsync(first.Path);
            // Represent an existing archive recorded under the previous layout; downloads continue to use its persisted path.
            var legacy=Path.Combine("FISICO","legacy",stored.Id.ToString("N")+".pdf");var legacyAbsolute=Path.Combine(root,legacy);Directory.CreateDirectory(Path.GetDirectoryName(legacyAbsolute)!);File.Move(first.Path,legacyAbsolute);
            await db.Sql($"UPDATE planning.physical_reports SET pdf_path='{legacy.Replace("'","''",StringComparison.Ordinal)}' WHERE id='{stored.Id}'");
            Assert.Equal(legacyAbsolute,(await store.DownloadAsync(stored.Id,false,default)).Path);
            var corrected=await store.SaveResultsAsync(form.Id,new(Guid.NewGuid(),saved.Version,new Dictionary<string,string>{{"dry","3"}},"Synthetic authorized correction"),1,true,default);
            var second=await store.IssueAsync(form.Id,new(Guid.NewGuid(),corrected.Version,"Synthetic revision two"),1,default);Assert.Equal(2,second.Revision);Assert.NotEqual(stored.Id,second.Id);
            var secondFile=await store.DownloadAsync(second.Id,false,default);Assert.StartsWith(Path.Combine(root,"SYNTHETICRENAMED","Synthetic Method")+Path.DirectorySeparatorChar,secondFile.Path,StringComparison.Ordinal);Assert.Contains("Rev-02",Path.GetFileName(secondFile.Path),StringComparison.Ordinal);
            Assert.Equal(original,await File.ReadAllBytesAsync(legacyAbsolute));Assert.Equal(2,(await store.ReportsAsync(form.Id,default)).Count);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
