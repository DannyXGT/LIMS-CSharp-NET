using Lims.Contracts.Physical;

namespace Lims.Desktop.Physical;

public static class PhysicalWipPresentation
{
    public static bool Contains(PhysicalRow row,string tab)
    {
        if(tab=="General")return true;if(tab=="Unconfigured")return row.Route is not {Count:>0}&&!row.States.Values.Contains("Unavailable",StringComparer.Ordinal);var order=row.Route;if(order is null)return false;var index=order.ToList().IndexOf(tab);
        return index>=0&&order.Take(index).All(s=>row.States.GetValueOrDefault(s)=="Done"||tab=="Verify"&&s=="Prepare"&&row.States.GetValueOrDefault(s)=="Partial");
    }
    public static double? Progress(PhysicalRow row)=>row.Route is {Count:>0} route?100d*route.Count(s=>row.States.GetValueOrDefault(s)=="Done")/route.Count:null;
    public static string ProgressLabel(PhysicalRow row)
    {
        if(row.Route is not {Count:>0} route)return row.States.Values.Contains("Unavailable",StringComparer.Ordinal)?"Sin seguimiento":"Sin ruta";
        var next=route.FirstOrDefault(s=>row.States.GetValueOrDefault(s)!="Done");return $"{(next is null?"Verificada":PhysicalStations.Label(next))} · {Progress(row):0}%";
    }
    public static (string Background,string Foreground) Tone(PhysicalRow row,string tab)
    {
        // Preserve the operational precedence with the native desktop palette.
        var condition=row.AdministrativeState?.Trim();
        var tone=condition switch{
            "Subcontrato"=>("#213e64","#edf4ff"),"Sin Muestra"=>("#582735","#fff1f2"),"Muestra En Laboratorio"=>("#514924","#fffbe8"),
            "No Ingresada"=>("#542b2b","#ffecec"),"NA"=>("#164c70","#f0fbff"),"DR"=>("#49345f","#f5eeff"),"Pendiente"=>("#5a3c22","#fff5e9"),_=>((string,string)?)null};
        if(tone is {} administrative)return administrative;
        if(row.OnHold)return("#5a3c22","#fff5e9");
        if(!row.Active)return("#334155","#e0e9f0");
        var done=tab=="General"?row.States.Values.Contains("Done",StringComparer.Ordinal):row.States.GetValueOrDefault(tab)=="Done";
        return done?("#1b4937","#e3f8ec"):("#121e28","#e0e9f0");
    }
}
