using System.Globalization;
using System.Text;
using System.Text.Json;
using Lims.Contracts.Planning;
using Microsoft.VisualBasic.FileIO;

namespace Lims.Application.Planning;

public static class BibliotecaFiles
{
    private static readonly string[] Months=["enero","febrero","marzo","abril","mayo","junio","julio","agosto","septiembre","octubre","noviembre","diciembre"];
    public static IReadOnlyList<Dictionary<string,string>> Csv(byte[] bytes)
    {
        try{return CsvCore(bytes);}catch(MalformedLineException e){throw new PlanningValidationException($"CSV inválido en fila {e.LineNumber}: revise comillas y separadores. No se publicó el lote.");}
    }
    private static List<Dictionary<string,string>> CsvCore(byte[] bytes)
    {
        using var input=new MemoryStream(bytes);using var parser=new TextFieldParser(input,Encoding.UTF8,true){HasFieldsEnclosedInQuotes=true};parser.SetDelimiters(",");
        var headers=parser.ReadFields()??throw new PlanningValidationException("CSV vacío.");
        if(headers.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=headers.Length)throw new PlanningValidationException("Cabeceras CSV repetidas.");
        var rows=new List<Dictionary<string,string>>();
        while(!parser.EndOfData)
        {
            var values=parser.ReadFields();if(values is null)continue;
            if(values.Length!=headers.Length)throw new PlanningValidationException($"CSV fila {parser.LineNumber}: columnas incompletas.");
            rows.Add(headers.Select((h,i)=>(h,values[i].Trim())).ToDictionary(p=>p.h,p=>p.Item2,StringComparer.OrdinalIgnoreCase));
        }
        return rows;
    }
    public static string Get(IReadOnlyDictionary<string,string> row,params string[] keys)=>keys.Select(k=>row.GetValueOrDefault(k)).FirstOrDefault(v=>!string.IsNullOrWhiteSpace(v))??"";
    public static ReportTestRequest Request(string job,string line,string test,string fields,string? buyer=null,string? vendor=null)
    {
        var row=JsonSerializer.Deserialize<Dictionary<string,string?>>(fields)??[];
        string? Field(params string[] keys)=>keys.Select(k=>row.FirstOrDefault(p=>string.Equals(p.Key,k,StringComparison.OrdinalIgnoreCase)).Value).FirstOrDefault(v=>!string.IsNullOrWhiteSpace(v));
        var explicitCas=Field("Explicit CAS","CAS#","CAS");
        return new(job,Field("Sample ID","Sample","Sample_No","Sample No","muestra")??line,test,Field("Test Method 1","Test Method Code","Test_Method","Test Method","metodo_literal"),
            Field("Buyer","Buyer Name")??buyer,Field("Vendor")??vendor,Field("Matrix","Material Type","Nature of Material","matriz"),Field("Package Code","PackageCode"),
            null,string.IsNullOrWhiteSpace(explicitCas)?null:explicitCas.Split([';',','],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(c=>new BibliotecaCas(c,c,"Parámetros explícitos TIPS","SOLICITADO")).ToArray(),Field("Test Method","detalle_literal","Preparation"),Field("Edition","MethodEdition","edicion"));
    }
    public static IReadOnlyList<BibliotecaObservation> Evidence(byte[] bytes,string kind)
    {
        return EvidenceRows(Csv(bytes),kind);
    }
    public static IReadOnlyList<Dictionary<string,string>> Xlsx(byte[] bytes,CancellationToken ct)
    {
        static string Header(string value)=>KeyHeader(value) is "REPORT NUMBER" or "REPORT NO" or "REPORTNO"?"REPORT":KeyHeader(value);
        var table=XlsxTableReader.ReadWithHeaderKey(bytes,["REPORT"],Header,true,ct);
        return table.Rows.Select(row=>table.Headers.Select((h,i)=>(h,c:row.Cells.GetValueOrDefault(i))).Where(p=>p.h.Length>0).ToDictionary(p=>p.h,p=>
        {
            if(p.c is{Formula:true}||p.c?.Type=="e")throw new PlanningValidationException($"Celda calculada o inválida en evidencia, fila {row.Number}.");
            return p.c?.Value.Trim()??"";
        },StringComparer.OrdinalIgnoreCase)).ToArray();
    }
    private static string KeyHeader(string text)=>BibliotecaEngine.Key(text).Replace('_',' ').Replace("#","",StringComparison.Ordinal).Trim();
    public static IReadOnlyList<BibliotecaObservation> EvidenceRows(IReadOnlyList<Dictionary<string,string>> rows,string kind)
    {
        if(kind is not ("RESULTADO_AFIRM" or "PARAMETROS_TIPS" or "CONFIRMACION_LAB" or "TEST_METHOD_DETAIL"))throw new PlanningValidationException("Origen de entrenamiento no permitido. Las predicciones no se ingieren.");
        var converted=rows.Select((r,i)=>
        {
            var report=Get(r,"reporte_original","ReportNo","Report Number","Report_no","Report No");
            var test=Get(r,"nombre_prueba","TestName","Test_Name","Test Name","Test Name / SUBSTANCE CLASS");
            var sample=Get(r,"SampleId","Sample ID");
            if(sample.Length==0){var style=Get(r,"Style No","estilo");var colour=Get(r,"color_muestra","Colour","Color Code");sample=string.Join(';',new[]{style.Length>0?"Style="+style:null,colour.Length>0?"Colour="+colour:null}.OfType<string>());}
            var method=Get(r,"metodo_literal","TestMethod","Test Method 1","Test Method Code","Test Method");
            var cas=Get(r,"cas","CAS#").Replace('–','-').Replace('−','-');
            if(string.IsNullOrWhiteSpace(report)||string.IsNullOrWhiteSpace(test))throw new PlanningValidationException($"Evidencia fila {i+2}: falta ReportNo o ensayo.");
            var dateText=Get(r,"ReportDate","Date (DD/MM/YYYY)");DateOnly? date=DateOnly.TryParse(dateText,CultureInfo.InvariantCulture,out var d)?d:null;
            if(DateOnly.TryParseExact(dateText,"dd/MM/yyyy",CultureInfo.InvariantCulture,DateTimeStyles.None,out d))date=d;
            var month=Get(r,"mes_fuente");
            var monthNumber=Array.IndexOf(Months,month)+1;
            // Month-only evidence is retained separately; no fabricated report date.
            var sourceRow=$"fila {i+2}; mes fuente={monthNumber}; fecha literal={dateText}; archivo={Get(r,"archivo_fuente")}; CAS literal={cas}; sustancia={Get(r,"nombre_analito","SubstanceName","Failed Substance(s) Name")}";
            // AFIRM also puts physical parameters and substance names in CAS#. Those
            // literals remain evidence; a chemical identity is never guessed from them.
            var components=cas.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            var numeric=components.Where(c=>c.Length>0&&char.IsAsciiDigit(c[0])).Select(c=>new BibliotecaCas(c,Get(r,"nombre_analito","SubstanceName","Failed Substance(s) Name"),sourceRow)).ToArray();
            return new BibliotecaObservation(new(report,sample,test,method,Get(r,"buyer","Buyer"),Get(r,"vendor","Vendor"),Get(r,"matriz_afirm","Matrix","Material Type"),
                Get(r,"PackageCode","Package Code"),date,Preparation:Get(r,"Test Method","detalle_literal","Preparation"),MethodEdition:Get(r,"Edition","MethodEdition","edicion")),numeric,kind,Get(r,"Coverage").Length>0?Get(r,"Coverage"):"DESCONOCIDA",sourceRow,month.Length>0?month:null);
        }).ToArray();
        return converted.GroupBy(o=>(o.Context.ReportNo,o.Context.LineId,o.Context.TestName,o.Context.TestMethod,o.Context.Buyer,o.Context.Vendor,o.Context.Matrix,o.Context.PackageCode,o.Context.Preparation,o.Context.MethodEdition))
            .Select(g=>g.First() with{Cas=g.SelectMany(o=>o.Cas).DistinctBy(c=>c.Cas).OrderBy(c=>c.Cas,StringComparer.Ordinal).ToArray(),SourceRow=string.Join(" | ",g.Select(o=>o.SourceRow))}).ToArray();
    }
}
