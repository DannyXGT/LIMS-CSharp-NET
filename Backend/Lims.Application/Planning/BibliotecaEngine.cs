using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Lims.Contracts.Planning;

namespace Lims.Application.Planning;

public interface IBibliotecaResolver
{
    Task<BibliotecaResolution> ResolveAsync(ReportTestRequest request,CancellationToken ct=default);
}

/// <summary>Deterministic evidence comparison. Candidates are never laboratory results.</summary>
public static partial class BibliotecaEngine
{
    public static string Key(string? text)=>PlanningReconciler.TestKey(text??"");
    public static bool Operative(BibliotecaEntry? entry)=>entry is not null&&!string.IsNullOrWhiteSpace(entry.PlanningName)&&!Key(entry.PlanningName).StartsWith("POR ",StringComparison.Ordinal)&&!Key(entry.PlanningName).StartsWith("PENDIENTE",StringComparison.Ordinal);
    public static string Method(string? text)=>Key(text).Replace(",","",StringComparison.Ordinal).TrimStart('-',' ').TrimEnd('.',' ');
    [GeneratedRegex(@"^[0-9]{2,7}-[0-9]{2}-[0-9]$",RegexOptions.CultureInvariant)] private static partial Regex CasPattern();
    [GeneratedRegex(@"-REV[0-9]+",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)] private static partial Regex RevisionPattern();
    public static string BaseReport(string report)=>RevisionPattern().Replace(Key(report),"");
    public static bool ValidCas(string? cas)
    {
        if(cas is null||!CasPattern().IsMatch(cas))return false;
        var digits=cas.Replace("-","",StringComparison.Ordinal);var sum=0;
        for(var i=digits.Length-2;i>=0;i--)sum+=(digits[i]-'0')*(digits.Length-1-i);
        return sum%10==digits[^1]-'0';
    }
    public static string Hash(string text)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static string Signature(IEnumerable<string> cas)=>Hash(string.Join(';',cas.Select(c=>c.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));
    private static bool Context(string? requested,string? observed)=>string.IsNullOrWhiteSpace(requested)||string.IsNullOrWhiteSpace(observed)||Key(requested)==Key(observed);
    private static int ContextScore(ReportTestRequest r,ReportTestRequest o)=>(!string.IsNullOrWhiteSpace(r.Buyer)&&Key(r.Buyer)==Key(o.Buyer)?1:0)+
        (!string.IsNullOrWhiteSpace(r.TestMethod)&&Method(r.TestMethod)==Method(o.TestMethod)?1:0)+(!string.IsNullOrWhiteSpace(r.Matrix)&&Key(r.Matrix)==Key(o.Matrix)?1:0)+
        (!string.IsNullOrWhiteSpace(r.PackageCode)&&Key(r.PackageCode)==Key(o.PackageCode)?1:0)+(!string.IsNullOrWhiteSpace(r.Vendor)&&Key(r.Vendor)==Key(o.Vendor)?1:0);
    public static bool Matches(ReportTestRequest r,BibliotecaDecision d)=>Key(r.TestName)==Key(d.TestName)&&
        (string.IsNullOrWhiteSpace(d.Buyer)||Key(r.Buyer)==Key(d.Buyer))&&
        (string.IsNullOrWhiteSpace(d.Method)||Method(r.TestMethod)==Method(d.Method))&&
        (string.IsNullOrWhiteSpace(d.Matrix)||Key(r.Matrix)==Key(d.Matrix))&&
        (string.IsNullOrWhiteSpace(d.PackageCode)||Key(r.PackageCode)==Key(d.PackageCode))&&
        (string.IsNullOrWhiteSpace(d.Vendor)||Key(r.Vendor)==Key(d.Vendor));
    public static BibliotecaResolution Resolve(ReportTestRequest r,BibliotecaEntry? entry,IReadOnlyList<BibliotecaObservation> observations,
        IReadOnlyList<BibliotecaDecision> decisions,IReadOnlyDictionary<string,IReadOnlyList<BibliotecaCas>> profiles)
    {
        ArgumentNullException.ThrowIfNull(r);var warnings=new List<string>();
        if(entry is null)warnings.Add("Sin clasificación en Biblioteca; requiere revisión. No se consulta el mapa React.");
        if(!Operative(entry)||entry?.Laboratory=="POR VALIDAR")warnings.Add("Clasificación pendiente de revisión.");
        if(Method(r.TestMethod) is "REACH" or "REACH ANNEX XVII" or "CPSIA")warnings.Add("Referencia regulatoria: falta método analítico concreto.");
        var valid=observations.Where(o=>o.SourceType is "RESULTADO_AFIRM" or "PARAMETROS_TIPS" or "CONFIRMACION_LAB")
            .Where(o=>Key(o.Context.TestName)==Key(r.TestName)&&Context(r.Buyer,o.Context.Buyer)&&
                (string.IsNullOrWhiteSpace(r.TestMethod)||string.IsNullOrWhiteSpace(o.Context.TestMethod)||Method(r.TestMethod)==Method(o.Context.TestMethod))&&
                Context(r.Matrix,o.Context.Matrix)&&Context(r.PackageCode,o.Context.PackageCode)&&Context(r.Vendor,o.Context.Vendor)&&Context(r.Preparation,o.Context.Preparation)&&Context(r.MethodEdition,o.Context.MethodEdition))
            .Where(o=>o.Cas.Count>0&&o.Cas.All(c=>ValidCas(c.Cas))).ToArray();
        var distinctReports=valid.Select(o=>BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).Count();
        var grouped=valid.GroupBy(o=>Signature(o.Cas.Select(c=>c.Cas))).ToArray();
        var baseline=grouped.OrderBy(g=>g.First().Cas.Count).FirstOrDefault()?.First().Cas.Select(c=>c.Cas).ToHashSet(StringComparer.Ordinal)??[];
        var panels=grouped.Select(g=>new BibliotecaPanel(g.Key,g.First().Cas,g.Select(o=>BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).Count(),g.Count(),
            g.Select(o=>o.Context.ReportDate?.ToString("yyyy-MM",CultureInfo.InvariantCulture)??o.SourceMonth).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            g.Select(o=>o.Context.ReportNo).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),g.First().Context.Buyer,g.First().Context.TestMethod,g.First().Context.Matrix,
            g.First().Cas.Select(c=>c.Cas).Except(baseline,StringComparer.Ordinal).ToArray(),baseline.Except(g.First().Cas.Select(c=>c.Cas),StringComparer.Ordinal).ToArray(),
            distinctReports==0?0:Math.Round((decimal)g.Select(o=>BaseReport(o.Context.ReportNo)).Distinct(StringComparer.Ordinal).Count()/distinctReports,4),g.Max(o=>ContextScore(r,o.Context)),g.Select(o=>o.Context).Distinct().ToArray()))
            .OrderByDescending(p=>p.ContextMatches).ThenByDescending(p=>p.IndependentReports).ThenBy(p=>p.Signature,StringComparer.Ordinal).ToArray();
        var viable=panels.Where(p=>p.ContextMatches==panels[0].ContextMatches).ToArray();
        var status="SIN_EVIDENCIA";IReadOnlyList<BibliotecaCas> candidates=[];
        var explicitCas=r.ExplicitCas??[];
        if(explicitCas.Count>0)
        {
            if(explicitCas.Any(c=>!ValidCas(c.Cas))){status="CONFLICTO";warnings.Add("CAS explícito inválido; corregir identidad antes de confirmar.");}
            else{status="CONFIRMADO_TIPS";candidates=explicitCas.Select(c=>c with{Category="SOLICITADO"}).ToArray();}
        }
        else
        {
            var applicable=decisions.Where(d=>Matches(r,d)).GroupBy(d=>(d.Signature,Key(d.TestName),Key(d.Buyer),Method(d.Method),Key(d.Matrix),Key(d.PackageCode),Key(d.Vendor)))
                .Select(g=>g.MaxBy(d=>d.Id)!).Where(d=>d.Decision is "APROBADO" or "REFERENCIA").ToArray();
            var approved=applicable.Where(d=>d.Decision=="APROBADO").Select(d=>d.Signature).Distinct(StringComparer.Ordinal).ToArray();
            var references=applicable.Where(d=>d.Decision=="REFERENCIA").Select(d=>d.Signature).Distinct(StringComparer.Ordinal).ToArray();
            if(approved.Length>1){status="CONFLICTO";warnings.Add("Varias reglas aprobadas aplicables; requiere decisión explícita.");}
            else if(approved.Length==1&&profiles.TryGetValue(approved[0],out var approvedCas)){status="REGLA_APROBADA";candidates=approvedCas.Select(c=>c with{Source=applicable.First(d=>d.Signature==approved[0]&&d.Decision=="APROBADO").Reason}).ToArray();}
            else if(viable.Length==1){status="PROPUESTA_HISTORICA";candidates=viable[0].Cas;}
            else if(references.Length==1&&profiles.TryGetValue(references[0],out var reference)){status="SOLO_REFERENCIA";candidates=reference.Select(c=>c with{Source=applicable.First(d=>d.Signature==references[0]&&d.Decision=="REFERENCIA").Reason}).ToArray();}
            else if(panels.Length>1)status="CONFLICTO";
            if(panels.Length>1)warnings.Add("Hay variantes viables; se conservan todos los conjuntos y sus fuentes.");
        }
        if(valid.Any(o=>o.Coverage!="COMPLETA_CONFIRMADA"))warnings.Add("Cobertura histórica no confirmada: los CAS observados no establecen un panel obligatorio.");
        if(valid.Any(o=>!string.IsNullOrWhiteSpace(r.Buyer)&&string.IsNullOrWhiteSpace(o.Context.Buyer)||!string.IsNullOrWhiteSpace(r.TestMethod)&&string.IsNullOrWhiteSpace(o.Context.TestMethod)))warnings.Add("Hay evidencia sin Buyer o método enlazado; no se presume una coincidencia contextual confirmada.");
        if(!string.IsNullOrWhiteSpace(r.PackageCode)&&valid.Any(o=>string.IsNullOrWhiteSpace(o.Context.PackageCode)))warnings.Add("No hay enlace acreditado del paquete a todos los reportes; las variantes se conservan sin atribuirles el paquete.");
        if(panels.Length>0)warnings.Add("La proporción describe perfiles observados; no es una probabilidad calibrada.");
        if(valid.Any(o=>o.SourceRow?.Contains("CONFLICTO_TMD_AFIRM",StringComparison.Ordinal)==true)&&status is not ("CONFIRMADO_TIPS" or "REGLA_APROBADA")){status="CONFLICTO";candidates=[];warnings.Add("AFIRM y TMD discrepan en el contexto; no se sobrescribió ninguna fuente.");}
        return new(r,entry,candidates.Select(c=>c with{Category=status=="CONFIRMADO_TIPS"?"SOLICITADO":status=="REGLA_APROBADA"?"CONFIRMADO":"PROPUESTO"}).ToArray(),panels,status,
            Hash((entry?.Version.ToString(CultureInfo.InvariantCulture)??"sin-clasificacion")+"|"+entry?.SourceJson+"|"+status+"|"+Signature(candidates.Select(c=>c.Cas))+"|"+string.Join(';',decisions.Select(d=>d.Id))+"|"+string.Join('|',panels.Select(p=>p.Signature+":"+p.IndependentReports+":"+string.Join(';',p.Reports)))),warnings);
    }
}
