using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalPaperConcurrentRepeatAndDeliveryKeepOneCurrentExecutionWithoutDeadlock()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var form=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic method","","A",1),1,default));
        var row=Assert.Single((await store.QueryAsync(new(),default)).Items);
        async Task<bool> Deliver(){try{return(await store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(form.Id)),1,default)).Outcome=="Success";}catch(PlanningValidationException){return false;}}
        async Task<bool> Repeat(){try{await store.RepeatAsync(new(Guid.NewGuid(),sticker.RunId,row.Version,"Repetición concurrente sintética"),1,default);return true;}catch(PlanningConflictException){return false;}}
        var outcomes=await Task.WhenAll(Deliver(),Repeat());Assert.NotEqual(outcomes[0],outcomes[1]);
        Assert.Single(await store.FormsAsync(sticker.RunId,default));Assert.Single((await store.QueryAsync(new(),default)).Items);
    }
    [PlanningDatabaseFact]public async Task PhysicalPaperStickerOpensWithoutCompletingAndConcurrentClaimsDoNotDuplicate()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);await db.Sql("INSERT INTO planning.actors(id,nombre) VALUES(2,'Segundo técnico sintético')");
        var store=new PhysicalStore(db._database,new(),new SyntheticPhysicalRenderer());
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Prepare",sticker.Barcode),1,default));
        await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var opened=await store.ScanAsync(Scan("Prepare",sticker.Barcode),1,default);Assert.Equal("Open",opened.Outcome);Assert.Equal("Pending",opened.Row!.States["Prepare"]);
        Assert.Empty(await store.FormsAsync(sticker.RunId,default));
        async Task<bool> Claim(int actor)
        {
            try{await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic method","","A",1),actor,default);return true;}
            catch(PlanningConflictException){return false;}
        }
        var claims=await Task.WhenAll(Claim(1),Claim(2));Assert.Single(claims,v=>v);Assert.Single(await store.FormsAsync(sticker.RunId,default));
        Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_events WHERE action='FormsCreated'"));
        Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic method","","B",1),1,default));
    }
    [PlanningDatabaseFact]public async Task PhysicalPaperFinishesOnlyScannedFormAndAllowsItsVerificationWhileOtherPartsArePending()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        var root=Path.Combine(Path.GetTempPath(),"physical-paper-test-"+Guid.NewGuid().ToString("N"));
        try
        {
            var store=new PhysicalStore(db._database,PhysicalConfiguration(root),new SyntheticPhysicalRenderer());
            var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
            var forms=await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic Method","synthetic-template","A",2),1,default);var first=forms[0];var second=forms[1];
            await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Verify",PhysicalBarcode.Form(first.Id)),1,default));
            var sent=await store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(first.Id)),1,default);Assert.Equal("Success",sent.Outcome);Assert.Equal(first.Id,sent.FormId);Assert.Equal("Partial",sent.Row!.States["Prepare"]);
            Assert.Equal(1,sent.Row.Stamps!["Prepare"].ActorId);Assert.Single((await store.QueryAsync(new(Tab:"Verify"),default)).Items);
            var read=await store.FormsAsync(sticker.RunId,default);Assert.True(read.Single(f=>f.Id==first.Id).Prepared);Assert.False(read.Single(f=>f.Id==second.Id).Prepared);
            Assert.Equal("Duplicate",(await store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(first.Id)),1,default)).Outcome);
            Assert.Equal(1L,await db.Scalar("SELECT count(*) FROM planning.physical_events WHERE reason='Ensayo terminado; hoja enviada a verificación'"));
            var verify=await store.ScanAsync(Scan("Verify",PhysicalBarcode.Form(first.Id)),1,default);Assert.Equal("Open",verify.Outcome);Assert.Equal(first.Id,verify.FormId);
            await Assert.ThrowsAsync<PlanningValidationException>(()=>store.SaveResultsAsync(second.Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","5"}}),1,false,default));
            var saved=await store.SaveResultsAsync(first.Id,new(Guid.NewGuid(),0,new Dictionary<string,string>{{"dry","4-5"}}),1,false,default);
            var report=await store.IssueAsync(first.Id,new(Guid.NewGuid(),saved.Version,"Verificado contra papel sintético"),1,default);Assert.Equal("Stored",report.State);
            var duplicate=await store.ScanAsync(Scan("Verify",PhysicalBarcode.Form(first.Id)),1,default);Assert.Equal("Duplicate",duplicate.Outcome);Assert.Contains("por ",duplicate.Message);
            Assert.Single(await store.ReportsAsync(first.Id,default));
            await Assert.ThrowsAsync<PlanningValidationException>(()=>store.BlankFormAsync(first.Id,1,"No duplicar trabajo enviado",default));
            await store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(second.Id)),1,default);
            Assert.Equal("Duplicate",(await store.ScanAsync(Scan("Prepare",sticker.Barcode),1,default)).Outcome);
            await Assert.ThrowsAsync<PlanningValidationException>(()=>store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,"ISO","Synthetic Method","synthetic-template","C",1),1,default));
            Assert.Equal("Partial",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Verify"]);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [PlanningDatabaseFact]public async Task PhysicalPaperRejectsOldVoidedAndUnknownFormsAndPreservesReprintIdentity()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        var templates=PhysicalOriginalTemplateTests.Templates();var template=templates[0];
        var store=new PhysicalStore(db._database,new(){TemplateRoot=Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates"),Templates=templates},new Lims.Infrastructure.Physical.PhysicalDocumentRenderer(new(){TemplateRoot=Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates")}));
        var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
        var form=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,template.Family,template.Method,template.Id,"A",1),1,default));
        var first=await store.BlankFormAsync(form.Id,1,"",default);Assert.NotEmpty(first);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.BlankFormAsync(form.Id,1,"",default));
        Assert.NotEmpty(await store.BlankFormAsync(form.Id,1,"Papel dañado; misma hoja",default));Assert.Single(await store.FormsAsync(sticker.RunId,default));
        var evidence=Environment.GetEnvironmentVariable("LIMS_PHYSICAL_TEMPLATE_EVIDENCE");if(!string.IsNullOrWhiteSpace(evidence)){Directory.CreateDirectory(evidence);await File.WriteAllBytesAsync(Path.Combine(evidence,"paper-"+template.Id+".pdf"),first);}
        foreach(var other in templates.Skip(1))
        {
            var another=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,other.Family,other.Method,other.Id,"A",1),1,default));
            var paper=await store.BlankFormAsync(another.Id,1,"",default);
            if(!string.IsNullOrWhiteSpace(evidence))await File.WriteAllBytesAsync(Path.Combine(evidence,"paper-"+other.Id+".pdf"),paper);
        }
        var unused=Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,template.Family,template.Method,template.Id,"B",1),1,default));
        await store.VoidFormAsync(unused.Id,new(Guid.NewGuid(),unused.Version,"Hoja sintética anulada"),1,default);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(unused.Id)),1,default));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Verify",PhysicalBarcode.Form(Guid.NewGuid())),1,default));
        var row=Assert.Single((await store.QueryAsync(new(),default)).Items);await store.RepeatAsync(new(Guid.NewGuid(),sticker.RunId,row.Version,"Repetición sintética autorizada"),1,default);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>store.ScanAsync(Scan("Prepare",PhysicalBarcode.Form(form.Id)),1,default));
    }
}
