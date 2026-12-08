using Lims.Application.Physical;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;

namespace Lims.Infrastructure.Tests;

// Real supplied template assets and renderer; disposable local PostgreSQL and synthetic JOB/results only.
public sealed partial class PlanningPostgresTests
{
    [PlanningDatabaseFact]public async Task PhysicalSuppliedOriginalsIssuePersistAndCompleteOnlyAfterBothFamiliesAreStored()
    {
        await using var db=await TestDatabase.Create();await SeedPhysical(db);
        var root=Path.Combine(Path.GetTempPath(),"lims-physical-original-test-"+Guid.NewGuid().ToString("N"));
        try
        {
            var templates=PhysicalOriginalTemplateTests.Templates();var options=new PhysicalOptions{ReportRoot=root,TemplateRoot=Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates"),Templates=templates.ToList()};
            var store=new PhysicalStore(db._database,options,new PhysicalDocumentRenderer(options));
            var sticker=Assert.Single((await store.ScanAsync(Scan("Stickers","SYNTHETICPHYSICAL"),1,default)).Stickers);await store.ScanAsync(Scan("Cut",sticker.Barcode),1,default);
            var definitions=new[]{templates[0],templates[2]};var forms=new List<PhysicalForm>();
            foreach(var template in definitions)forms.Add(Assert.Single(await store.CreateFormsAsync(new(Guid.NewGuid(),sticker.RunId,template.Family,template.Method,template.Id,"SYNTHETIC component",1),1,default)));
            await store.ScanAsync(Scan("Prepare",sticker.Barcode,forms:forms.Select(f=>f.Id).ToArray()),1,default);
            for(var i=0;i<forms.Count;i++)
            {
                var form=forms[i];var template=definitions[i];var values=template.GradeFields.ToDictionary(k=>k,_=>"N/A");values[template.GradeFields[0]]="4-5";
                var saved=await store.SaveResultsAsync(form.Id,new(Guid.NewGuid(),0,values),1,false,default);
                var request=new PhysicalFormAction(Guid.NewGuid(),saved.Version,"Synthetic validation with supplied original");var report=await store.IssueAsync(form.Id,request,1,default);
                Assert.Equal("Stored",report.State);Assert.Equal(template.Sha256,report.TemplateSha256);
                var pdf=await store.DownloadAsync(report.Id,false,default);var xlsx=await store.DownloadAsync(report.Id,true,default);Assert.True(File.Exists(pdf.Path));Assert.True(File.Exists(xlsx.Path));
                Assert.Equal(report.Id,(await store.IssueAsync(form.Id,request,1,default)).Id);
                Assert.Equal(i==0?"Partial":"Done",Assert.Single((await store.QueryAsync(new(),default)).Items).States["Verify"]);
            }
            var reopened=new PhysicalStore(db._database,options,new PhysicalDocumentRenderer(options));
            Assert.All(await reopened.FormsAsync(sticker.RunId,default),f=>{Assert.Equal("4-5",f.Results[definitions.Single(t=>t.Id==f.TemplateId).GradeFields[0]]);Assert.Equal("Stored",f.DocumentState);});
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
