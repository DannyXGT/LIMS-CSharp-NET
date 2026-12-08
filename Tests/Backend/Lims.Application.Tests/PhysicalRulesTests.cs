using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;

namespace Lims.Application.Tests;

public sealed class PhysicalRulesTests
{
    private static PhysicalRoute Route=>new("CROCKING",null,1,["Cut","Prepare","Verify"]);
    [Fact] public void RoutePreservesNAAndDependenciesAndDuplicateSemantics()
    {
        var states=PhysicalRules.Initial(Route);Assert.Equal("NA",states["Laundry"]);
        Assert.Throws<PlanningValidationException>(()=>PhysicalRules.Mark(Route,states,"Laundry"));
        Assert.Throws<PlanningValidationException>(()=>PhysicalRules.Mark(Route,states,"Prepare"));
        Assert.True(PhysicalRules.Mark(Route,states,"Cut"));Assert.False(PhysicalRules.Mark(Route,states,"Cut"));
        Assert.True(PhysicalRules.Mark(Route,states,"Prepare"));Assert.Throws<PlanningValidationException>(()=>PhysicalRules.Mark(Route,states,"Verify"));
    }
    [Theory][InlineData("GUAT26012345","GUAT26012345")][InlineData("LIMS1|JOB|GUAT26012345","GUAT26012345")][InlineData("LIMS1-JOB-GUBT26012345","GUBT26012345")][InlineData("\u0002GUAT26012345\r\n","GUAT26012345")]
    public void WorksheetsFollowReactFraming(string code,string expected)=>Assert.Equal(expected,PhysicalBarcode.Worksheet(code));
    [Fact]public void PhysicalBarcodeHasChecksumAndCannotCollideWithReactJPOrAR()
    {
        foreach(var id in new long[]{1,2500,123456789,9007199254740991})Assert.Equal(id,PhysicalBarcode.StickerId(PhysicalBarcode.Sticker(id)));
        Assert.Null(PhysicalBarcode.StickerId("JP123AA"));Assert.Null(PhysicalBarcode.StickerId("AR123AA"));Assert.Null(PhysicalBarcode.StickerId("PH123ZZ"));Assert.Null(PhysicalBarcode.StickerId("PH999999999999999999999XX"));
    }
    [Fact]public void RatingsRemainStringsAndFinalRequiresApprovedMethodRequirements()
    {
        var template=new PhysicalTemplate("synthetic","SYNTHETIC","1","ISO","Synthetic Method","","",new Dictionary<string,string>(),["dry"],["dry"],true);
        PhysicalRules.ValidateResults(new Dictionary<string,string>{{"dry","4-5"}},template,true);
        Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(new Dictionary<string,string>{{"dry","4.5"}},template,false));
        Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(new Dictionary<string,string>{{"dry",""}},template,true));
        Assert.Throws<PlanningValidationException>(()=>PhysicalRules.ValidateResults(new Dictionary<string,string>(),null,true));
        PhysicalRules.ValidateResults(new Dictionary<string,string>(),null,false);
    }
    [Fact]public void PaperLayoutRejectsOverflowAndNonFiniteDimensions()
    {new PhysicalPrintLayout().Validate();Assert.Throws<ArgumentException>(()=>new PhysicalPrintLayout(WidthMm:200,Columns:2).Validate());Assert.Throws<ArgumentException>(()=>new PhysicalPrintLayout(MarginMm:double.NaN).Validate());}
    [Fact]public void ScannerHasExactlySixModesAndIndividualPermissions()
    {foreach(var mode in new[]{"Stickers","Cut","Laundry","Forms","Prepare","Verify"})Assert.Contains(PhysicalPermissions.ForMode(mode),PhysicalPermissions.All);Assert.Throws<ArgumentException>(()=>PhysicalPermissions.ForMode("Camera"));}
}
