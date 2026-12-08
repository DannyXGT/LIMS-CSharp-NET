using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;
using PdfSharp.Pdf.IO;

namespace Lims.Infrastructure.Tests;

public sealed class PhysicalOriginalTemplateTests
{
    private static string Root=>Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates");
    private static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    internal static List<PhysicalTemplate> Templates()
    {
        using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(Root,"physical.crocking.json")));
        return JsonSerializer.Deserialize<List<PhysicalTemplate>>(json.RootElement.GetProperty("Physical").GetProperty("Templates").GetRawText(),JsonOptions)!;
    }
    [Theory]
    [InlineData("its-f100-r08-m1","AATCC TM08-2016e(2022)e")]
    [InlineData("its-f100-r08-m2","AATCC 116-2013")]
    [InlineData("its-f116-r07-m1","ISO 105:X12:2016")]
    [InlineData("its-f116-r07-m2","GB/T 3920-2024")]
    public async Task OriginalPdfAndDerivedWorkbookRenderSelectedMethodWithoutOffice(string id,string method)
    {
        var template=Templates().Single(t=>t.Id==id);Assert.Equal(method,template.Method);
        var original=File.ReadAllBytes(Path.Combine(Root,template.PdfFile!));Assert.Equal(template.PdfSha256,Convert.ToHexString(SHA256.HashData(original)));
        var values=template.GradeFields.ToDictionary(k=>k,_=>"N/A",StringComparer.Ordinal);values[template.GradeFields[0]]="4-5";
        foreach(var field in template.Fields!.Where(f=>f.Kind=="Text"))values[field.Key]=field.Key.Contains("Weight",StringComparison.Ordinal)?"0.000":field.Key.EndsWith("Date",StringComparison.Ordinal)?"2026-12-08":"SYN";
        values["job"]="SYNTHETIC00001";values["method"]=method;values["component"]="SYNTHETIC / validación local";values["formId"]="11111111-2222-3333-4444-555555555555";values["evaluatedBy"]="SINTETICO";
        PhysicalRules.ValidateResults(values,template,true);
        var rendered=await new PhysicalDocumentRenderer(new(){TemplateRoot=Root}).RenderAsync(template,values,CancellationToken.None);
        using(var stream=new MemoryStream(rendered.Pdf))using(var pdf=PdfReader.Open(stream,PdfDocumentOpenMode.Import))
        {Assert.Equal(1,pdf.PageCount);Assert.Equal(612,pdf.Pages[0].Width.Point);Assert.Equal(792,pdf.Pages[0].Height.Point);}
        using var buffer=new MemoryStream(rendered.Xlsx);using var zip=new ZipArchive(buffer);
        XNamespace m="http://schemas.openxmlformats.org/spreadsheetml/2006/main",a="http://schemas.openxmlformats.org/drawingml/2006/main";
        using(var input=zip.GetEntry("xl/worksheets/sheet2.xml")!.Open())
        {var xml=XDocument.Load(input);var cell=template.Cells[template.GradeFields[0]].Split('!')[1];Assert.Equal("4-5",xml.Descendants(m+"c").Single(c=>(string?)c.Attribute("r")==cell).Descendants(m+"t").Single().Value);}
        using(var input=zip.GetEntry("xl/drawings/drawing1.xml")!.Open())
        {var xml=XDocument.Load(input);Assert.Single(xml.Descendants(a+"t"),t=>t.Value=="X");Assert.Contains(xml.Descendants(a+"t"),t=>t.Value=="4-5");}
        Assert.Equal(original,File.ReadAllBytes(Path.Combine(Root,template.PdfFile!)));
        var evidence=Environment.GetEnvironmentVariable("LIMS_PHYSICAL_TEMPLATE_EVIDENCE");
        if(!string.IsNullOrWhiteSpace(evidence))
        {Directory.CreateDirectory(evidence);await File.WriteAllBytesAsync(Path.Combine(evidence,id+"-SYNTHETIC.pdf"),rendered.Pdf);await File.WriteAllBytesAsync(Path.Combine(evidence,id+"-SYNTHETIC.xlsx"),rendered.Xlsx);}
    }
    [Fact]public async Task BlankPrintPreservesEmptyRatingsAndRejectsChangedSourceOrWorkbook()
    {
        var template=Templates()[0];var renderer=new PhysicalDocumentRenderer(new(){TemplateRoot=Root});
        var blank=await renderer.RenderAsync(template,new Dictionary<string,string>{{"job","GUAT26012345"},{"method",template.Method}},CancellationToken.None);
        Assert.NotEmpty(blank.Pdf);
        await Assert.ThrowsAsync<PlanningValidationException>(()=>renderer.RenderAsync(template with{PdfSha256=new string('0',64)},new Dictionary<string,string>(),CancellationToken.None));
        await Assert.ThrowsAsync<PlanningValidationException>(()=>renderer.RenderAsync(template with{Sha256=new string('0',64)},new Dictionary<string,string>(),CancellationToken.None));
        using var memory=new MemoryStream(blank.Xlsx);using var zip=new ZipArchive(memory);XNamespace a="http://schemas.openxmlformats.org/drawingml/2006/main";
        using var input=zip.GetEntry("xl/drawings/drawing1.xml")!.Open();var xml=XDocument.Load(input);Assert.DoesNotContain(xml.Descendants(a+"t"),t=>PhysicalRules.Grades.Contains(t.Value));
    }
    [Fact]public async Task OversizedMappedTextFailsInsteadOfClippingAnOfficialResult()
    {
        var template=Templates()[0];var renderer=new PhysicalDocumentRenderer(new(){TemplateRoot=Root});
        await Assert.ThrowsAsync<PlanningValidationException>(()=>renderer.RenderAsync(template,new Dictionary<string,string>{{"conditioningIn",new string('W',100)}},CancellationToken.None));
    }
    [Fact]public void ExplicitApplicabilityDoesNotTurnBlanksOrAllNAIntoResults()
    {
        foreach(var template in Templates())
        {
            var values=template.GradeFields.ToDictionary(k=>k,_=>"N/A");
            PhysicalRules.ValidateResults(values,template,false);
            Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(values,template,true));
            values[template.GradeFields[0]]="4-5";PhysicalRules.ValidateResults(values,template,true);
            values[template.GradeFields[0]]="4.5";Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(values,template,false));
            values[template.GradeFields[0]]="";Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(values,template,true));
        }
    }
}
