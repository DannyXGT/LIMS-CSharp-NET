using Lims.Contracts.Planning;
using Lims.Desktop.Planning;

namespace Lims.Desktop.Tests;

public sealed class PlanningSheetTests
{
    [Fact]
    public void MainTestCellCopiesApprovedNameAndNeverFallsBackToTechnicalName()
    {
        var model=Sheet(1);var column=model.Columns.FindIndex(c=>c.Key=="PlanningTest");model.Select(0,column);
        Assert.Equal("Prueba 0",model.Copy());model.Rows[0]=model.Rows[0] with{Equivalence=null};Assert.Equal("Sin equivalencia",model.Copy());
        model.Rows[0]=model.Rows[0] with{NoProgram=true};Assert.Equal("NO PROGRAMAR",model.Copy());
        Assert.Equal("Prueba 0",PlanningSheetModel.Value(model.Rows[0],"OriginalTest"));
    }
    [Fact]
    public void SelectAllCopiesOnlyTheLoadedPageIncludingTheLastCellAndNeverMakesSourceColumnsEditable()
    {
        var model=Sheet(100);model.Select(4,3);model.SelectAll();
        Assert.Equal((0,0,99,model.Columns.Count-1),model.Range);
        var matrix=PlanningSheetModel.ParseTsv(model.Copy());Assert.Equal(100,matrix.Count);
        Assert.All(matrix,row=>Assert.Equal(model.Columns.Count,row.Count));
        Assert.Equal("JOB99",matrix[^1][3]);model.Select(0,model.Columns.FindIndex(c=>c.Key=="InDate"));Assert.Equal(0,model.Preview("original protegido",true).Valid);
        model.Select(model.Active.Row,model.Active.Column);Assert.Equal(model.Anchor,model.End);
    }
    private static PlanningSheetModel Sheet(int count=12,bool editable=false)
    {
        var model=new PlanningSheetModel();
        if(editable)model.Columns.AddRange(PlanningSheetModel.AvailableColumns.Where(c=>c.Editable&&!model.Columns.Contains(c)));
        for(int i=0;i<count;i++)model.Rows.Add(new(Guid.NewGuid(),Guid.NewGuid(),"JOB"+i,new(2026,11,16),new(2026,11,20),"Prueba "+i,"Prueba "+i,"Físico","Regular",null,null,"Sin información",null,null,"ReportList","Buyer",null,false));
        return model;
    }
    [Fact]
    public void RectangularSelectionCopiesExactlyFiveRowsAndFourColumns()
    {var m=Sheet();m.Select(1,0);m.Select(5,3,true);var text=m.Copy();var lines=text.Split("\r\n");Assert.Equal(5,lines.Length);Assert.All(lines,line=>Assert.Equal(4,line.Split('\t').Length));Assert.Equal("2026-11-16\t2026-11-20\tNo informado\tJOB1",lines[0]);Assert.Equal(new SheetCell(5,3),m.Active);Assert.Equal(new SheetCell(1,0),m.Anchor);}
    [Fact]
    public void SingleCellAndWholeLoadedColumnPreserveBounds()
    {var m=Sheet();m.Select(2,4);Assert.Equal("Prueba 2",m.Copy());m.SelectColumn(4);Assert.Equal(12,m.Copy().Split("\r\n").Length);Assert.All(m.Copy().Split("\r\n"),line=>Assert.DoesNotContain('\t',line));m.Select(1000,1000,true);Assert.Equal(11,m.Active.Row);Assert.Equal(m.Columns.Count-1,m.Active.Column);}
    [Fact]
    public void TsvSupportsExcelQuotesEmptyCellsAndMultilineObservations()
    {var rows=PlanningSheetModel.ParseTsv("Ana\t\"Texto con\r\nsegunda línea y \"\"comillas\"\"\"\r\nLuis\t\r\n");Assert.Equal(2,rows.Count);Assert.Equal("Texto con\nsegunda línea y \"comillas\"",rows[0][1]);Assert.Equal("",rows[1][1]);}
    [Fact]
    public void PastePositionsDoNotShiftAroundProtectedColumnsAndAreExplicitlyCounted()
    {var m=Sheet(editable:true);m.Select(0,m.Columns.FindIndex(c=>c.Key=="Responsible")-1);var p=m.Preview("Protegido\tAna\tObservación",true);Assert.Equal(2,p.Valid);Assert.Equal(1,p.Skipped);Assert.Equal(0,p.Invalid);Assert.Equal("Responsible",p.Cells[1].Change!.Column);Assert.Equal("Observation",p.Cells[2].Change!.Column);Assert.All(m.Rows,r=>Assert.Null(r.Responsible));}
    [Fact]
    public void TenCellPasteValidatesBeforeApplyingAndKeepsSelection()
    {var m=Sheet(editable:true);var owner=m.Columns.FindIndex(c=>c.Key=="Responsible");m.Select(0,owner);var p=m.Preview(string.Join('\n',Enumerable.Range(0,10).Select(i=>"Persona "+i)),true);Assert.Equal(10,p.Valid);m.Apply(p.Cells.Select(c=>new PlanningNoteSaved(c.Change!.ExecutionId,c.After,null,1)).ToArray());Assert.Equal(new SheetCell(0,owner),m.Active);Assert.Equal(10,m.Rows.Count(r=>r.Responsible is not null));Assert.All(m.Rows.Take(10),r=>Assert.Equal(1,r.NoteVersion));}
    [Fact]
    public void InvalidNoPermissionAndWipOnlyRowsCannotBecomeWrites()
    {var m=Sheet(1,editable:true);m.Select(0,m.Columns.FindIndex(c=>c.Key=="Responsible"));Assert.Equal(1,m.Preview(new string('x',151),true).Invalid);Assert.Equal(0,m.Preview("Nombre",false).Valid);m.Rows[0]=m.Rows[0]with{ExecutionId=null};Assert.Equal(0,m.Preview("Nombre",true).Valid);}
    [Fact]
    public void OversizedAndMalformedClipboardFailBeforeAllocationOfEdits()
    {Assert.Throws<FormatException>(()=>PlanningSheetModel.ParseTsv(string.Join('\t',Enumerable.Repeat("x",2001))));Assert.Throws<FormatException>(()=>PlanningSheetModel.ParseTsv("\"sin cierre"));}
    [Fact]
    public void OfficialStateCopiesTheOriginalValueAndCannotBeChangedThroughExcelPaste()
    {
        var model=Sheet(1);model.Rows[0]=model.Rows[0] with{SampleStatus="Report Generated",OfficialJobStatus="Separate job field"};
        model.Select(0,model.Columns.FindIndex(c=>c.Key=="JobState"));Assert.Equal("Report Generated",model.Copy());
        var paste=model.Preview("Cancelled",true);Assert.Equal(0,paste.Valid);Assert.Equal("Report Generated",model.Rows[0].JobState);Assert.True(model.Rows[0].OperationalPending);
    }
    [Fact]
    public void StatusCopyDistinguishesUnknownFromPendingAndNeverAssertsOfficialClosure()
    {var m=Sheet(2);m.Rows[1]=m.Rows[1]with{DigitizedAt=new DateTimeOffset(2026,11,16,14,0,0,TimeSpan.Zero),TestedOn=new(2026,11,16),DigitizationState="Digitado"};var d=new JobDossier(m.Rows[0].EpisodeId,"JOB0",new("Cliente real conocido",null,null,new(2026,11,16),new(2026,11,20),null,null,null),0,m.Rows,[],[],[]);var text=PlanningStatusText.Teams(d);Assert.Contains("Digitadas: 1",text);Assert.Contains("Pendientes: 1",text);Assert.Contains("Sin información: 1",text);Assert.Contains("Estado oficial: No verificado",text);Assert.Contains("Prueba 0",text);}
    [Fact]
    public void InitialColumnsFollowHtmlAndHeldUnknownRowsStayReadOnlyAndOperationallyExcluded()
    {
        var m=Sheet(1,editable:true);Assert.Equal(["InDate","DueDate","JobState","Job","PlanningTest","Laboratory","DigitizedAt","TestedOn","DigitizationState","DigitizedBy"],m.Columns.Take(10).Select(c=>c.Key));
        Assert.True(m.Rows[0].OperationalPending);Assert.True(PlanningStatusText.Unknown(m.Rows[0]));
        m.Rows[0]=m.Rows[0]with{OnHold=true,JobLabel="OEKO"};Assert.False(m.Rows[0].OperationalPending);Assert.True(PlanningStatusText.Unknown(m.Rows[0]));
        m.Select(0,m.Columns.FindIndex(c=>c.Key=="Responsible"));Assert.Equal(0,m.Preview("No escribir",true).Valid);m.Select(0,3);Assert.Equal("JOB0",m.Copy());
    }
    [Fact]
    public void PointerBoundariesStayPreciseWithFractionalScrollingAndFrozenColumns()
    {
        SheetColumn[] columns=[new("A","A",100),new("Job","JOB",120),new("Test","Prueba",160),new("Lab","Laboratorio",100)];
        Assert.Equal(new SheetCell(10,0),PlanningSheetGeometry.HitTest(columns,99.99,0,130.5,320.25,220,400));
        Assert.Equal(new SheetCell(11,2),PlanningSheetGeometry.HitTest(columns,220,31.75,130.5,320.25,220,400));
        Assert.Equal(new SheetCell(10,1),PlanningSheetGeometry.HitTest(columns,100,0,130.5,320.25,220,400));
        Assert.Equal(0,PlanningSheetGeometry.EdgeStep(200,400));Assert.True(PlanningSheetGeometry.EdgeStep(-20,400)<PlanningSheetGeometry.EdgeStep(10,400));
    }
    [Fact]
    public void PhysicalRowsUseTheirActualHeightForSelectionAfterScrolling()
    {
        SheetColumn[] columns=[new("Job","JOB",120),new("Test","Prueba",160)];
        Assert.Equal(new SheetCell(100,0),PlanningSheetGeometry.HitTest(columns,20,14.5,0,2900,120,500,29));
        Assert.Equal(new SheetCell(101,1),PlanningSheetGeometry.HitTest(columns,150,29,0,2900,120,500,29));
    }
    [Fact]
    public void ReloadUsesOneCollectionNotificationAndGroupedSourcesCannotBecomeAnArbitraryWrite()
    {
        var model=Sheet(100);var rows=model.Rows.ToArray();var notifications=0;model.Rows.CollectionChanged+=(_,_)=>notifications++;
        model.Rows.ReplaceWith(rows);Assert.Equal(1,notifications);Assert.Equal(100,model.Rows.Count);
        model.Rows[0]=model.Rows[0] with{ExecutionId=null,ConsultationSources=[new("planning.executions","source1",ExecutionId:Guid.NewGuid()),new("planning.executions","source2",ExecutionId:Guid.NewGuid())],Progress="PREPARACION",ProgressPercent=50};
        model.Select(0,model.Columns.FindIndex(c=>c.Key=="Responsible"));Assert.Equal(0,model.Preview("No seleccionar una ejecución por mí",true).Valid);
        Assert.Equal("PREPARACION · 50%",PlanningSheetModel.Value(model.Rows[0],"Progress"));Assert.True(model.Rows[0].OperationalPending);
        Assert.True(PlanningStatusText.Unknown(model.Rows[0]));Assert.False(model.Rows[0].Complete);
    }
}
