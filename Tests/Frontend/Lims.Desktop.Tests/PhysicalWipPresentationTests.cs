using Lims.Contracts.Physical;
using Lims.Desktop.Physical;

namespace Lims.Desktop.Tests;

public sealed class PhysicalWipPresentationTests
{
    [Theory]
    [InlineData("NA","#164c70")]
    [InlineData("DR","#49345f")]
    [InlineData("Sin Muestra","#582735")]
    [InlineData("Subcontrato","#213e64")]
    [InlineData("Pendiente","#5a3c22")]
    public void AdministrativeConditionColorWinsOverACompletedStation(string condition,string expected)
    {var row=Row() with{AdministrativeState=condition};Assert.Equal(expected,PhysicalWipPresentation.Tone(row,"Cut").Background);}

    [Fact]public void GreenRepresentsTheSelectedStationAndGeneralPreservesAnyCompletion()
    {var row=Row();Assert.Equal("#1b4937",PhysicalWipPresentation.Tone(row,"Cut").Background);Assert.Equal("#121e28",PhysicalWipPresentation.Tone(row,"Prepare").Background);Assert.Equal("#1b4937",PhysicalWipPresentation.Tone(row,"General").Background);}

    [Fact]public void CrockingProgressCountsRequiredStationsAndKeepsCompletedCutInItsTab()
    {var row=Row();Assert.Equal(100d/3,PhysicalWipPresentation.Progress(row)!.Value,8);Assert.True(PhysicalWipPresentation.Contains(row,"Cut"));Assert.True(PhysicalWipPresentation.Contains(row,"Prepare"));Assert.False(PhysicalWipPresentation.Contains(row,"Laundry"));Assert.False(PhysicalWipPresentation.Contains(row,"Verify"));}

    [Fact]public void UnknownRouteHasNoInventedProgressOrOperationalTab()
    {var row=Row() with{Route=null};Assert.Null(PhysicalWipPresentation.Progress(row));Assert.False(PhysicalWipPresentation.Contains(row,"Cut"));Assert.True(PhysicalWipPresentation.Contains(row,"General"));}

    private static PhysicalRow Row()=>new(Guid.Empty,Guid.Empty,"SYNTHETIC","CROCKING",null,null,null,null,null,null,true,false,null,null,Guid.Empty,1,0,new Dictionary<string,string>{{"Cut","Done"},{"Laundry","NA"},{"Prepare","Pending"},{"Verify","Pending"}},Route:["Cut","Prepare","Verify"]);
}
