using Lims.Contracts.Physical;
using Lims.Application.Planning;

namespace Lims.Application.Physical;

public static class PhysicalRules
{
    public static IReadOnlyList<string> Grades {get;}=["1","1-2","2","2-3","3","3-4","4","4-5","5"];
    public static Dictionary<string,string> Initial(PhysicalRoute route)
    {
        ValidateRoute(route);
        return PhysicalStations.All.ToDictionary(s=>s,s=>route.Order.Contains(s,StringComparer.Ordinal)?"Pending":"NA",StringComparer.Ordinal);
    }
    public static void ValidateRoute(PhysicalRoute route)
    {
        if(string.IsNullOrWhiteSpace(route.Test)||route.Revision<1||route.Order.Count==0||route.Order.Count!=route.Order.Distinct(StringComparer.Ordinal).Count()||
           route.Order.Any(s=>!PhysicalStations.All.Contains(s,StringComparer.Ordinal))||route.Order[^1]!="Verify")throw new PlanningValidationException("Ruta inválida; las estaciones deben ser únicas y terminar en Verificación.");
    }
    public static bool Mark(PhysicalRoute route,IDictionary<string,string> states,string station)
    {
        var index=route.Order.ToList().IndexOf(station);
        if(index<0)throw new PlanningValidationException("La estación no aplica a este ensayo (N/A).");
        if(station=="Verify")throw new PlanningValidationException("Verificación requiere resultados y documentos persistidos.");
        if(states[station]=="Done")return false;
        if(route.Order.Take(index).Any(s=>states[s]!="Done"))throw new PlanningValidationException("Complete las estaciones anteriores antes de continuar.");
        states[station]="Done";return true;
    }
    public static void ValidateResults(IReadOnlyDictionary<string,string> results,PhysicalTemplate? template,bool final)
    {
        if(results.Count>250||results.Any(p=>string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>100||p.Value is null||p.Value.Length>4000))throw new PlanningValidationException("Resultados fuera de límites.");
        if(template is not null)
        {
            if(template.GradeFields.Any(k=>results.TryGetValue(k,out var value)&&value.Length>0&&!Grades.Contains(value,StringComparer.Ordinal)&&!(value=="N/A"&&template.Fields?.Any(f=>f.Key==k&&f.AllowNotApplicable)==true)))throw new PlanningValidationException("Calificación inválida; conserve las escalas 1, 1-2 ... 4-5, 5. N/A requiere una selección explícita en un campo que lo permita.");
            foreach(var field in template.Fields??[])
            {
                if(!results.TryGetValue(field.Key,out var value)||value.Length==0)continue;
                if(value.Length>field.MaxLength||field.Options is {} choices&&!choices.Contains(value,StringComparer.Ordinal))throw new PlanningValidationException($"Valor inválido para {field.Label}.");
            }
            if(final&&template.RequiredFields.Any(k=>!results.TryGetValue(k,out var value)||string.IsNullOrWhiteSpace(value)))throw new PlanningValidationException("Complete los campos requeridos por la plantilla y el método.");
            if(final&&template.Fields?.Any(f=>f.AllowNotApplicable)==true&&!template.GradeFields.Any(k=>results.TryGetValue(k,out var value)&&Grades.Contains(value,StringComparer.Ordinal)))throw new PlanningValidationException("Registre al menos una calificación; no se puede emitir un ensayo con todos los resultados N/A.");
        }
        if(final&&(template is null||!template.Approved))throw new PlanningValidationException("No hay una plantilla oficial aprobada para este método. Se conservan los resultados parciales.");
    }
}
public sealed class PhysicalOptions
{
    public string? ReportRoot {get;set;}
    public string? TemplateRoot {get;set;}
    public string? LibreOfficePath {get;set;}
    public List<PhysicalTemplate> Templates {get;set;}=[];
}
public sealed record PhysicalRenderedDocument(byte[] Pdf,byte[] Xlsx);
public interface IPhysicalDocumentRenderer
{
    Task<PhysicalRenderedDocument> RenderAsync(PhysicalTemplate definition,IReadOnlyDictionary<string,string> values,CancellationToken ct);
}
