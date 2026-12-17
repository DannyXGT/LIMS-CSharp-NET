namespace Lims.Desktop.Planning;

public static class PlanningSheetGeometry
{
    public static SheetCell HitTest(IReadOnlyList<SheetColumn> columns,double x,double y,double horizontal,double vertical,double frozenWidth,double viewportHeight,double rowHeight=32)
    {
        var row=(int)Math.Floor((Math.Clamp(y,0,Math.Max(0,viewportHeight-.01))+vertical)/rowHeight);
        var position=Math.Max(0,x)+(x<frozenWidth?0:horizontal);var column=0;
        while(column<columns.Count-1&&position>=columns[column].Width){position-=columns[column].Width;column++;}
        return new(row,column);
    }
    public static double EdgeStep(double position,double viewport)
    {
        const double edge=24;
        if(position<edge)return -Math.Clamp((edge-position)*.3,1,18);
        if(position>viewport-edge)return Math.Clamp((position-viewport+edge)*.3,1,18);
        return 0;
    }
}
