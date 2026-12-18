using System.Text.Json.Serialization;

namespace Lims.Contracts.Planning;

public sealed record BibliotecaCas(string Cas,string Name,string Source,string Category="OBSERVADO");
public sealed record ReportTestRequest(string ReportNo,string LineId,string TestName,string? TestMethod=null,string? Buyer=null,
    string? Vendor=null,string? Matrix=null,string? PackageCode=null,DateOnly? ReportDate=null,IReadOnlyList<BibliotecaCas>? ExplicitCas=null,string? Preparation=null,string? MethodEdition=null);
public sealed record BibliotecaEntry(string Code,string TestName,string PlanningName,string Laboratory,long Version,
    string EvidenceStatus,string OperationalStatus,string SourceJson,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]BibliotecaCatalogueData? Catalogue=null);
public sealed record BibliotecaCatalogueData(IReadOnlyList<string> Methods,IReadOnlyList<BibliotecaCas> Analytes,
    IReadOnlyList<string> Sources,int ObservedPanels,int IndependentReports);
public sealed record BibliotecaObservation(ReportTestRequest Context,IReadOnlyList<BibliotecaCas> Cas,string SourceType,
    string Coverage="DESCONOCIDA",string? SourceRow=null,string? SourceMonth=null);
public sealed record BibliotecaReferencePanel(string Code,ReportTestRequest Context,IReadOnlyList<BibliotecaCas> Cas,string EvidenceJson);
public sealed record BibliotecaPanel(string Signature,IReadOnlyList<BibliotecaCas> Cas,int IndependentReports,int Observations,
    IReadOnlyList<string> Months,IReadOnlyList<string> Reports,string? Buyer,string? Method,string? Matrix,
    IReadOnlyList<string> Added,IReadOnlyList<string> Missing,decimal ObservedShare,int ContextMatches=0,IReadOnlyList<ReportTestRequest>? Contexts=null);
public sealed record BibliotecaDecision(string Signature,string TestName,string? Buyer,string? Method,string? Matrix,
    string? PackageCode,string Decision,string Reason,long Id=0,string? Vendor=null);
public sealed record BibliotecaResolution(ReportTestRequest Request,BibliotecaEntry? ResolvedPlanning,
    IReadOnlyList<BibliotecaCas> AnalitoCandidates,IReadOnlyList<BibliotecaPanel> PanelAlternatives,string DecisionStatus,
    string VersionSnapshot,IReadOnlyList<string> Warnings);
public sealed record BibliotecaPage(IReadOnlyList<BibliotecaEntry> Items,long Total,int Page,int PageSize,bool Enabled,long Version);
public sealed record BibliotecaDetail(BibliotecaEntry Entry,IReadOnlyList<string> Methods,IReadOnlyList<BibliotecaCas> Cas,
    IReadOnlyList<BibliotecaObservation> Observations,IReadOnlyList<BibliotecaDecision> Decisions,IReadOnlyList<string> History,IReadOnlyList<BibliotecaReferencePanel>? ReferencePanels=null);
public sealed record BibliotecaEdit(long ExpectedVersion,string PlanningName,string Laboratory,string Reason);
public sealed record BibliotecaActivation(bool Enabled,string Reason);
public sealed record BibliotecaAlias(string Cas,string Alias,string Source,bool ChemicallyVerified);
public sealed record BibliotecaRecalculation(Guid ExecutionId,long ExpectedVersion,string Reason,bool Apply=false,string? PreviewHash=null);
public sealed record BibliotecaDifference(Guid ExecutionId,long ExecutionVersion,BibliotecaResolution? Before,BibliotecaResolution After,string PreviewHash,bool Applied,string? BeforePlanningName=null,string? BeforeLaboratory=null,bool? BeforeNoProgram=null);
public sealed record BibliotecaImportResult(long Version,int Names,int Methods,int Analytes,int Panels,int Observations,int Rejected,bool AlreadyImported);
public sealed record BibliotecaPanelEdit(BibliotecaDecision Decision,IReadOnlyList<BibliotecaCas>? Cas=null);
public sealed record BibliotecaClassificationRule(string TestName,string PlanningName,string Laboratory,string Reason,string? Method=null,string? Buyer=null,string? Matrix=null,string? ReportNo=null,long Id=0,string? Vendor=null,string? PackageCode=null);
public sealed record BibliotecaMassRequest(string Reason,bool Apply=false,string? PreviewHash=null);
public sealed record BibliotecaLegacyDifference(long Id,string Job,string TestName,string BeforeJson,BibliotecaResolution After);
public sealed record BibliotecaMassPreview(string Hash,int Changed,int Unmatched,int ClosedSkipped,IReadOnlyList<BibliotecaDifference> Differences,bool Applied,IReadOnlyList<BibliotecaLegacyDifference>? LegacyChanges=null);
public sealed record BibliotecaEntryChange(string Code,string TestName,string? BeforeName,string? BeforeLaboratory,string? AfterName,string? AfterLaboratory);
public sealed record BibliotecaBundlePreview(string Token,long CurrentVersion,int Names,int Added,int Removed,int Changed,IReadOnlyList<BibliotecaEntryChange> Differences);
public sealed record BibliotecaIssue(string Source,string Reason,string DetailJson);
public sealed record BibliotecaIssuePage(IReadOnlyList<BibliotecaIssue> Items,long Total,int Page,int PageSize);
