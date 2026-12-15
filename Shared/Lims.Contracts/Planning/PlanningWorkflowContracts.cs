namespace Lims.Contracts.Planning;

public static class PlanningWorkflowKinds
{
    public static IReadOnlyList<string> All {get;}=["Reanalysis","Revalidation","Reprocess","Subcontract","AwaitingSample"];
    public static bool Repeats(string kind)=>kind is "Reanalysis" or "Revalidation" or "Reprocess";
    public static string Label(string? kind)=>kind switch
    {
        "Reanalysis"=>"Reanálisis","Revalidation"=>"Revalidación","Reprocess"=>"Reproceso",
        "Subcontract"=>"Subcontrato","AwaitingSample"=>"Pendiente de muestra",_=>kind??"Sin gestión"
    };
    public static string StateLabel(string state)=>state switch{"Open"=>"Abierta","Resolved"=>"Finalizada","Cancelled"=>"Cancelada",_=>state};
}
public sealed record PlanningWorkflowSelection(IReadOnlyList<Guid> ExecutionIds,IReadOnlyList<string> Jobs);
public sealed record PlanningWorkflowTarget(Guid ExecutionId,long Version,string Job,string Test,string OriginalTest,string? Laboratory,
    bool Complete,bool NoProgram,string? ActiveKind=null,bool Classified=true,bool RepeatInProgress=false,DateOnly? InDate=null,DateOnly? DueDate=null);
public sealed record PlanningWorkflowPreview(IReadOnlyList<PlanningWorkflowTarget> Items,long Revision);
public sealed record PlanningWorkflowCreate(Guid RequestId,string Kind,IReadOnlyList<PlanningWorkflowTarget> Targets,long Revision,string Reason,string? Destination=null);
public sealed record PlanningWorkflowSaved(IReadOnlyList<Guid> CaseIds,int Tests,int NewExecutions);
public sealed record PlanningWorkflowQuery(string? Kind=null,string State="Open",string? Search=null,int Page=1,int PageSize=100);
public sealed record PlanningWorkflowCase(Guid Id,string Kind,string State,Guid EpisodeId,Guid ExecutionId,Guid? GeneratedExecutionId,
    string Job,string Test,string OriginalTest,string? Laboratory,string Reason,string? Destination,string CreatedBy,DateTimeOffset CreatedAt,
    long Version,bool Complete,string? Resolution=null,string? ResolvedBy=null,DateTimeOffset? ResolvedAt=null)
{
    public string DisplayJob=>(Kind=="Reanalysis"?"RE":"")+Job;
}
public sealed record PlanningWorkflowCount(string Kind,int Open,int Resolved,int Cancelled);
public sealed record PlanningWorkflowPage(IReadOnlyList<PlanningWorkflowCase> Items,int Total,int Page,int PageSize,IReadOnlyList<PlanningWorkflowCount> Counts);
public sealed record PlanningWorkflowDecision(Guid RequestId,long Version,string State,string Reason);
