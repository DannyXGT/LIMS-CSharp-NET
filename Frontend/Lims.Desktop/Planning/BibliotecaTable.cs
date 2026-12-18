using System.Globalization;
using System.Text.Json;
using Lims.Contracts.Planning;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

public sealed partial class BibliotecaView
{
    private static void AddCatalogueCells(Grid row,BibliotecaEntry entry)
    {
        using var source=JsonDocument.Parse(entry.SourceJson);
        string Field(string key)=>source.RootElement.TryGetProperty(key,out var value)?value.ToString():"";
        static string Join(IEnumerable<string> values)=>string.Join("\n",values.Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal));
        var data=entry.Catalogue;
        var methods=data?.Methods.Count>0?Join(data.Methods):Field("metodo_resumen");
        var analytes=data?.Analytes.Count>0?Join(data.Analytes.Select(a=>$"{a.Name} · {(string.IsNullOrWhiteSpace(a.Cas)?"Sin CAS individual":a.Cas)} [{a.Category}]")):Field("analitos_evidencia");
        var sources=Join(new[]{Field("fuente_evidencia")}.Concat(data?.Sources??[]));
        var status=Join(new[]{Field("estado_evidencia"),entry.EvidenceStatus});
        var approval=Field("aprobado");if(approval=="NO")approval="Pendiente · NO";if(approval.Length==0)approval=entry.EvidenceStatus;
        var profiles=data is null?"Detalle no disponible":$"{data.ObservedPanels} conjuntos CAS\n{data.IndependentReports} reportes independientes";
        var values=new[]{methods,analytes,status,sources,Field("observaciones"),approval,profiles,entry.Version.ToString(CultureInfo.InvariantCulture)};
        for(var i=0;i<values.Length;i++)Put(row,Cell(string.IsNullOrWhiteSpace(values[i])?"Sin dato de origen":values[i],12),i+4);
    }
}
