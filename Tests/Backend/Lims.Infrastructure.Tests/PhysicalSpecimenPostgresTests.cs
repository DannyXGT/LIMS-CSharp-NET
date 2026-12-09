using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalPartsKeepFabricAndPrintResultsIndependentAndFreezeIdentityAfterForms()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);var cut=await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var fabric=new PhysicalSpecimen(Guid.NewGuid(),"A","Fabric","Blue");var print=new PhysicalSpecimen(Guid.NewGuid(),"A","Print","Logo");
        var secondFabric=new PhysicalSpecimen(Guid.NewGuid(),"B","Fabric","Red");var request=new PhysicalSpecimenSave(Guid.NewGuid(),sticker.RunId,cut.Row!.Version,[fabric,print,secondFabric]);
        var saved=await store.SaveSpecimensAsync(request,1,default);Assert.Equal(3,saved.Items.Count);var retry=await store.SaveSpecimensAsync(request,1,default);Assert.Equal(saved.Version,retry.Version);Assert.Equal(saved.Items.Select(p=>p.Id),retry.Items.Select(p=>p.Id));
        var recreated=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var persisted=await recreated.SpecimensAsync(sticker.RunId,default);Assert.Equal(fabric.Id,persisted.Items[0].Id);Assert.Equal(print.Id,persisted.Items[1].Id);
        var forms=await recreated.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"AATCC","AATCC 8-2013","","",1,[fabric.Id,print.Id,secondFabric.Id]),1,default);
        Assert.Equal(3,forms.Count);Assert.Contains(forms,f=>f.SpecimenId==fabric.Id&&f.Component=="A · Fabric · Blue");Assert.Contains(forms,f=>f.SpecimenId==print.Id&&f.Component=="A · Print · Logo");Assert.Contains(forms,f=>f.SpecimenId==secondFabric.Id&&f.Component=="B · Fabric · Red");
        await recreated.PrepareAsync(sticker.RunId,Guid.NewGuid(),"SYNTHETIC-STATION",forms.Select(f=>f.Id).ToArray(),1,default);
        var fabricForm=forms.Single(f=>f.SpecimenId==fabric.Id);var printForm=forms.Single(f=>f.SpecimenId==print.Id);
        await recreated.SaveResultsAsync(fabricForm.Id,new(Guid.NewGuid(),fabricForm.Version,new Dictionary<string,string>{{"receivedDry","4"}}),1,false,default);
        await recreated.SaveResultsAsync(printForm.Id,new(Guid.NewGuid(),printForm.Version,new Dictionary<string,string>{{"receivedDry","2"}}),1,false,default);
        var read=await store.FormsAsync(sticker.RunId,default);Assert.Equal("4",read.Single(f=>f.SpecimenId==fabric.Id).Results["receivedDry"]);Assert.Equal("2",read.Single(f=>f.SpecimenId==print.Id).Results["receivedDry"]);
        var locked=await store.SpecimensAsync(sticker.RunId,default);Assert.All(locked.Items,p=>Assert.True(p.Locked));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveSpecimensAsync(new(Guid.NewGuid(),sticker.RunId,locked.Version,[fabric with{Identifier="B"},print]),1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"AATCC","AATCC 8-2013","","",1,[Guid.NewGuid()]),1,default));
        Assert.Contains(await store.HistoryAsync(sticker.RunId,default),e=>e.Action=="CutSpecimensIdentified"&&e.ActorId==1);
    }
    [PlanningDatabaseFact]public async Task PhysicalIsoPartsKeepGradesOnTheirDeclaredSurface()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        var definition=PhysicalOriginalTemplateTests.Templates().First(t=>t.Family=="ISO");
        var store=new PhysicalStore(db._database,new(){Templates=[definition]},new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);var cut=await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var fabric=new PhysicalSpecimen(Guid.NewGuid(),"A","Fabric","Blue");var print=new PhysicalSpecimen(Guid.NewGuid(),"B","Print","Logo");
        await store.SaveSpecimensAsync(new(Guid.NewGuid(),sticker.RunId,cut.Row!.Version,[fabric,print]),1,default);
        var forms=await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,definition.Family,definition.Method,definition.Id,"",1,[fabric.Id,print.Id]),1,default);
        var fabricForm=forms.Single(f=>f.SpecimenId==fabric.Id);var printForm=forms.Single(f=>f.SpecimenId==print.Id);
        Assert.Equal("N/A",fabricForm.Results["printDry"]);Assert.Equal("N/A",fabricForm.Results["printWet"]);Assert.False(fabricForm.Results.ContainsKey("fabricDry"));
        Assert.Equal("N/A",printForm.Results["fabricDry"]);Assert.Equal("N/A",printForm.Results["fabricWet"]);
        await store.PrepareAsync(sticker.RunId,Guid.NewGuid(),"SYNTHETIC-STATION",forms.Select(f=>f.Id).ToArray(),1,default);
        var values=new Dictionary<string,string>(fabricForm.Results){["fabricDry"]="4",["fabricWet"]="3-4"};
        var saved=await store.SaveResultsAsync(fabricForm.Id,new(Guid.NewGuid(),fabricForm.Version,values),1,false,default);Assert.Equal("4",saved.Results["fabricDry"]);
        values["printDry"]="5";await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveResultsAsync(fabricForm.Id,new(Guid.NewGuid(),saved.Version,values),1,false,default));
        Assert.Equal("N/A",(await store.FormsAsync(sticker.RunId,default)).Single(f=>f.Id==fabricForm.Id).Results["printDry"]);
    }
    [PlanningDatabaseFact]public async Task PhysicalPartsAreOptionalOnOlderSchemaAndRejectStaleOrDuplicateIdentification()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);var cut=await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var part=new PhysicalSpecimen(Guid.NewGuid(),"B","Fabric","");
        await Assert.ThrowsAsync<PlanningConflictException>(()=>store.SaveSpecimensAsync(new(Guid.NewGuid(),sticker.RunId,cut.Row!.Version-1,[part]),1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveSpecimensAsync(new(Guid.NewGuid(),sticker.RunId,cut.Row!.Version,[part,part with{Id=Guid.NewGuid()}]),1,default));
        await db.Sql("DROP TABLE planning.physical_form_specimens;DROP TABLE planning.physical_specimens;");
        var status=await store.AvailabilityAsync(default);Assert.True(status.TrackingReady);Assert.False(status.SpecimenTrackingReady);
        var legacy=await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"AATCC","SYNTHETIC-METHOD","","Legacy component",1),1,default);Assert.Single(legacy);Assert.Null(legacy[0].SpecimenId);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveSpecimensAsync(new(Guid.NewGuid(),sticker.RunId,cut.Row!.Version,[part]),1,default));
    }
}
