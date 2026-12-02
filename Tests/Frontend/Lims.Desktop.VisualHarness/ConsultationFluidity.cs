using System.Diagnostics;
using System.Text.Json;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private PlanningSheetGrid? _fluiditySheet;
    private long _fluidityInitialCells;
    private static readonly JsonSerializerOptions FluidityJson=new(JsonSerializerDefaults.Web){WriteIndented=true};
    private async Task ShowConsultationFluidity(JsonElement data)
    {
        var sheet=new PlanningSheetGrid(tableName:"Validación aislada de Consulta");_fluiditySheet=sheet;
        var rows=Enumerable.Range(0,10000).Select(i=>new PlanningRow(Guid.NewGuid(),Guid.NewGuid(),$"BENCH{i:D5}",new(2026,12,2),new(2026,12,7),"Nombre técnico conservado","DIMENSIONAL","Physical","Express",null,null,"Sin información",null,null,"ReportList","Buyer de validación","Vendor de validación",false,
            Progress:i%4==0?"REPORTADO":"PREPARACION",ProgressPercent:i%4==0?100:50,Priority:i%4==0?"":"VENCIDO",RealizedOn:i%4==0?new(2026,12,2):null,InCurrentPlanning:true)).ToArray();
        sheet.Model.Rows.ReplaceWith(rows);sheet.CopyRequested+=()=>Task.CompletedTask;
        var root=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));root.Margin=new(12);root.Background=PlanningUi.Brush("LimsBackgroundBrush");root.RequestedTheme=ElementTheme.Dark;
        PlanningUi.Place(root,PlanningUi.Text("VALIDACIÓN LOCAL · 10,000 filas generadas · selección y scroll nativos · sin servidor",12,true),0);PlanningUi.Place(root,sheet,1);
        _window!.Content=root;if(_window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)presenter.Restore();
        _window.AppWindow.MoveAndResize(new RectInt32(30,30,data.TryGetProperty("width",out var width)?width.GetInt32():1366,data.TryGetProperty("height",out var height)?height.GetInt32():768));
        PlanningUi.Track(_window);await Task.Delay(350);sheet.Select(0,0);await Task.Delay(100);
        var durations=new List<double>();var writes=sheet.SelectionCellWrites;
        for(var i=0;i<80;i++)
        {
            var start=Stopwatch.GetTimestamp();sheet.Select(i%12,3+i%4);durations.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);await Task.Delay(8);
        }
        durations.Sort();_fluidityInitialCells=sheet.CreatedCells;
        sheet.Select(0,0);sheet.RestoreScroll((0,0));await Task.Delay(150);
        if(sheet.RealizedRows>=300)throw new InvalidOperationException("La tabla está materializando demasiadas filas.");
        var timing=new{Boundary="Real WinUI component with 10000 synthetic rows; UI-thread selection work only, not production FPS",Passed=true,Rows=sheet.Model.Rows.Count,sheet.RealizedRows,sheet.CreatedCells,
            P95SelectionMs=durations[(int)(durations.Count*.95)],MaxSelectionMs=durations[^1],SelectionWrites=sheet.SelectionCellWrites-writes,FullRepaintEquivalent=80L*sheet.RealizedRows*sheet.Model.Columns.Count,root.XamlRoot.RasterizationScale};
        File.WriteAllText(Path.Combine(_directory,"consultation-fluidity.json"),JsonSerializer.Serialize(timing,FluidityJson));
        await CaptureImportWindow(_window,"consultation-fluidity.png");SaveConsultationSnapshot(data);
    }
    private void SaveConsultationSnapshot(JsonElement data)
    {
        var sheet=_fluiditySheet??throw new InvalidOperationException("Falta abrir la tabla de validación.");
        var name=data.TryGetProperty("name",out var value)?value.GetString()??"consultation-state":"consultation-state";
        name=Path.GetFileName(name);
        var range=sheet.Model.Range;var scroll=sheet.ScrollPosition;
        var snapshot=new{Boundary="Native component; generated benchmark data; no server/database writes",Range=new{range.Top,range.Left,range.Bottom,range.Right},Active=sheet.Model.Active,ScrollPosition=new{scroll.Horizontal,scroll.Vertical},sheet.RealizedRows,sheet.CreatedCells,sheet.SelectionCellWrites,sheet.SelectionFrames,
            CreatedCellsSinceInitial=sheet.CreatedCells-_fluidityInitialCells,Columns=sheet.Model.Columns.Select(c=>new{c.Key,c.Width}),Copy=sheet.Model.Copy()};
        File.WriteAllText(Path.Combine(_directory,name+".json"),JsonSerializer.Serialize(snapshot,FluidityJson));
    }
}
