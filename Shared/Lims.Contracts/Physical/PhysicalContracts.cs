using System.Globalization;
using System.Text.RegularExpressions;

namespace Lims.Contracts.Physical;

public static class PhysicalPermissions
{
    public const string View="physical.view", Stickers="physical.stickers", Cut="physical.cut", Laundry="physical.laundry",
        Forms="physical.forms", Prepare="physical.prepare", Verify="physical.verify", Correct="physical.correct", Configure="physical.configure";
    public static IReadOnlyList<string> All { get; }=[View,Stickers,Cut,Laundry,Forms,Prepare,Verify,Correct,Configure];
    public static string Label(string code)=>code switch {
        View=>"Consultar Programación Física",Stickers=>"Generar e imprimir stickers físicos",Cut=>"Registrar corte",Laundry=>"Registrar lavandería",
        Forms=>"Generar formatos físicos",Prepare=>"Registrar preparación",Verify=>"Capturar resultados y emitir reportes físicos",
        Correct=>"Corregir, anular y repetir ensayos físicos",Configure=>"Configurar rutas y plantillas físicas",_=>code};
    public static string ForMode(string mode)=>mode switch {
        "Stickers"=>Stickers,"Cut"=>Cut,"Laundry"=>Laundry,"Forms"=>Forms,"Prepare"=>Prepare,"Verify"=>Verify,
        _=>throw new ArgumentException("Modo de escaneo desconocido.",nameof(mode))};
}
public static class PhysicalStations
{
    public static IReadOnlyList<string> All { get; }=["Cut","Laundry","Prepare","Verify"];
    public static string Label(string value)=>value switch {"Cut"=>"Corte","Laundry"=>"Lavandería","Prepare"=>"Preparación","Verify"=>"Verificación",_=>value};
    public static string State(string value)=>value switch {"Done"=>"Realizado","Pending"=>"Pendiente","Partial"=>"Parcial","NA"=>"N/A","Unconfigured"=>"Configurar ruta","Unavailable"=>"Sin seguimiento",_=>value};
}
public sealed record PhysicalRoute(string Test,string? Method,int Revision,IReadOnlyList<string> Order);
public sealed record PhysicalQuery(string? Search=null,string? Test=null,string? PendingStation=null,int Page=1,int PageSize=500,bool IncludeInactive=false,Guid? ExecutionId=null,string? Tab=null,string? Customer=null,string? Priority=null);
public sealed record PhysicalStageStamp(int ActorId,string ActorName,DateTimeOffset At,string? Shift=null);
public sealed record PhysicalRow(Guid ExecutionId,Guid EpisodeId,string Job,string Test,string? Buyer,string? Vendor,string? Service,
    DateOnly? InDate,DateOnly? DueDate,string? AdministrativeState,bool Active,bool OnHold,string? Schedule,string? Priority,
    Guid? RunId,int RunNumber,long Version,IReadOnlyDictionary<string,string> States,string? Customer=null,IReadOnlyList<string>? Route=null,IReadOnlyDictionary<string,PhysicalStageStamp>? Stamps=null)
{
    public string? ExecutionType {get;init;}
    public string DisplayJob=>ExecutionType=="Reanalysis:v1"?"RE"+Job:Job;
}
public sealed record PhysicalAvailability(bool TrackingReady,bool DocumentStorageConfigured,IReadOnlyList<string> MissingRelations,string? Message=null,bool SpecimenTrackingReady=false);
public sealed record PhysicalPage(IReadOnlyList<PhysicalRow> Items,int Total,int Page,int PageSize,PhysicalAvailability? Availability=null,IReadOnlyDictionary<string,int>? Counts=null);
public sealed record PhysicalRunSummary(Guid Id,int Number,long Version,IReadOnlyDictionary<string,string> States,DateTimeOffset CreatedAt);
public sealed record PhysicalScan(Guid RequestId,string Mode,string Code,string Station,IReadOnlyList<Guid>? CompletedForms=null,string? Shift=null);
public sealed record PhysicalScanResult(string Outcome,string Message,PhysicalRow? Row,IReadOnlyList<PhysicalSticker> Stickers,IReadOnlyDictionary<string,int>? Counts=null,Guid? FormId=null);
public sealed record PhysicalSticker(long Id,Guid RunId,string Job,string Test,string Barcode,DateTimeOffset CreatedAt);
public sealed record PhysicalPrintRequest(Guid Id,long StickerId,string Job,string Test,string Barcode,DateTimeOffset CreatedAt,string State,string? Printer,string? Error);
public sealed record PhysicalPrintAction(Guid RequestId,string Action,IReadOnlyList<Guid> PrintIds,string? Printer=null,string? Reason=null);
public sealed record PhysicalStickerAction(Guid RequestId,Guid RunId,string Reason,bool Additional=false,long? StickerId=null);
public sealed record PhysicalTemplate(string Id,string Code,string Revision,string Family,string Method,string Sha256,
    string File,IReadOnlyDictionary<string,string> Cells,IReadOnlyList<string> RequiredFields,IReadOnlyList<string> GradeFields,bool Approved=false,
    string? PdfFile=null,string? PdfSha256=null,IReadOnlyList<PhysicalField>? Fields=null,IReadOnlyList<PhysicalPdfPlacement>? PdfPlacements=null);
public sealed record PhysicalField(string Key,string Label,string Group="Datos del ensayo",string Kind="Text",int MaxLength=100,IReadOnlyList<string>? Options=null,bool AllowNotApplicable=false);
/// <summary>Coordinates in PDF points, from the original Letter page's top left corner.</summary>
public sealed record PhysicalPdfPlacement(string Key,double X,double Y,double Width,double Height=10,string? Match=null,double FontSize=7);
public sealed record PhysicalForm(Guid Id,Guid RunId,string Family,string Method,string TemplateId,string TemplateRevision,string TemplateSha256,
    string Component,string State,long Version,bool Prepared,IReadOnlyDictionary<string,string> Results,string DocumentState,string? DocumentError,Guid? SpecimenId=null);
public sealed record PhysicalFormRequest(Guid RequestId,Guid RunId,string Family,string Method,string TemplateId,string Component,int Quantity,IReadOnlyList<Guid>? SpecimenIds=null);
public sealed record PhysicalSpecimen(Guid Id,string Identifier,string Surface,string Description,bool Locked=false)
{
    public string Label=>string.Join(" · ",new[]{Identifier,Surface=="Other"?"Otra parte":Surface,Description}.Where(s=>!string.IsNullOrWhiteSpace(s)));
}
public sealed record PhysicalSpecimenSet(Guid RunId,long Version,IReadOnlyList<PhysicalSpecimen> Items);
public sealed record PhysicalSpecimenSave(Guid RequestId,Guid RunId,long Version,IReadOnlyList<PhysicalSpecimen> Items);
public sealed record PhysicalResultSave(Guid RequestId,long Version,IReadOnlyDictionary<string,string> Results,string? Reason=null);
public sealed record PhysicalFormAction(Guid RequestId,long Version,string Reason);
public sealed record PhysicalTemplateBind(Guid RequestId,long Version,string TemplateId,string Reason);
public sealed record PhysicalRunAction(Guid RequestId,Guid RunId,long Version,string Reason,string? Station=null);
public sealed record PhysicalReport(Guid Id,Guid FormId,int Revision,long ResultVersion,string State,string? PdfSha256,string? XlsxSha256,
    DateTimeOffset CreatedAt,string? Error,string Method,string TemplateId,string TemplateRevision,string TemplateSha256);
public sealed record PhysicalEvent(Guid Id,Guid? RunId,string Action,int ActorId,string ActorName,string Station,DateTimeOffset At,string Reason,string Before,string After);
public sealed record PhysicalPrintLayout(double MarginMm=8,double WidthMm=94,double HeightMm=32,double GapMm=3,int Columns=2,int Rows=7,bool Landscape=false)
{
    public void Validate()
    {
        var pageWidth=Landscape?279.4:215.9;var pageHeight=Landscape?215.9:279.4;
        if(new[]{MarginMm,WidthMm,HeightMm,GapMm}.Any(v=>!double.IsFinite(v))||MarginMm<0||GapMm<0||WidthMm<40||HeightMm<28||Columns<1||Rows<1||Columns*Rows>200||
            2*MarginMm+Columns*WidthMm+(Columns-1)*GapMm>pageWidth||2*MarginMm+Rows*HeightMm+(Rows-1)*GapMm>pageHeight)
            throw new ArgumentException("La distribución no cabe en papel carta o reduce el código de barras por debajo del tamaño permitido.");
    }
}
/// <summary>Worksheet framing follows React parseGeneralJobCode. PH owns a separate identity namespace; JP/AR are never guessed.</summary>
public static class PhysicalBarcode
{
    public static string Form(Guid id)=>id!=Guid.Empty?"PF"+id.ToString("N").ToUpperInvariant():throw new ArgumentException("Formato sin identidad.",nameof(id));
    public static Guid? FormId(string raw)
    {
        var token=Regex.Replace(raw??"",@"[\x00-\x1F\x7F\uFEFF\s]","").ToUpperInvariant();
        token=Regex.Replace(token,@"^\][A-Z][0-9]","");
        return token.Length==34&&token.StartsWith("PF",StringComparison.Ordinal)&&Guid.TryParseExact(token[2..],"N",out var id)&&id!=Guid.Empty?id:null;
    }
    public static bool IsWorksheet(string raw)=>Regex.IsMatch(raw.Trim(),@"^(?:\][A-Za-z][0-9])?(?:(?:GUAT|GUBT)[0-9A-Z]{6,}|LIMS1[|\-]JOB[|\-].+)$",RegexOptions.IgnoreCase);
    public static string Worksheet(string raw)
    {
        var value=Regex.Replace(raw??"",@"[\x00-\x1F\x7F\uFEFF]","").Trim().ToUpperInvariant();
        value=Regex.Replace(value,@"^\][A-Z][0-9]","");
        if(value.Length is 0 or >200)throw new ArgumentException("Worksheet vacía o demasiado larga.",nameof(raw));
        if(Regex.IsMatch(value,@"^(?:LIMS1[|-])?(?:PH|JP|AR)[0-9|\-]"))throw new ArgumentException("Use el código de la worksheet.",nameof(raw));
        var direct=Regex.Match(value,@"(?:GUAT|GUBT)[0-9A-Z-]{6,}");if(direct.Success)return direct.Value;
        var parts=value.Split(['|','-'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        return parts.Length>=3&&parts[0]=="LIMS1"&&parts[1]=="JOB"?parts[2]:value;
    }
    public static string Sticker(long id)
    {
        if(id<=0||id>9007199254740991)throw new ArgumentOutOfRangeException(nameof(id));
        const string digits="0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";var acc=17;
        foreach(var ch in id.ToString(CultureInfo.InvariantCulture))acc=(acc*31+ch)%1296;
        return $"PH{id.ToString(CultureInfo.InvariantCulture)}{digits[acc/36]}{digits[acc%36]}";
    }
    public static long? StickerId(string raw)
    {
        var token=Regex.Replace(raw??"",@"[\x00-\x1F\x7F\uFEFF\s]","").ToUpperInvariant();token=Regex.Replace(token,@"^\][A-Z][0-9]","");
        var match=Regex.Match(token,@"^PH([0-9]+)[0-9A-Z]{2}$");
        return match.Success&&long.TryParse(match.Groups[1].Value,CultureInfo.InvariantCulture,out var id)&&id>0&&id<=9007199254740991&&Sticker(id)==token?id:null;
    }
}
