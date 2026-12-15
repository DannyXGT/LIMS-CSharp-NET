namespace Lims.Contracts.DailyProgramming;

public static class DailyProgrammingPermissions
{
    public const string View = "planning.daily.view", Mark = "planning.daily.mark",
        Supervise = "planning.daily.supervise", Manage = "planning.daily.manage";
    public static IReadOnlyList<string> All { get; } = [View, Mark, Supervise, Manage];
    public static string Label(string code) => code switch
    {
        View => "Consultar programación diaria", Mark => "Marcar y comentar programación propia",
        Supervise => "Consultar programación de todo el equipo", Manage => "Administrar programación diaria y asignaciones",
        _ => code
    };
}

public sealed record DailyQuery(DateOnly Day, int? TechnicianId = null, string? Category = null,
    string? State = null, string? Search = null, int Page = 1, int PageSize = 100);
public sealed record DailyAssignment(int TechnicianId, string Name, string Category, bool Active = true);
public sealed record DailyRow(Guid Id, Guid ExecutionId, string Job, string Test, DateOnly? DueDate,
    string? Service, bool ClosingCandidate, bool Overdue, bool Prepared, bool Completed, bool Retired,
    long Version, string? PreparedBy, DateTimeOffset? PreparedAt, string? CompletedBy,
    DateTimeOffset? CompletedAt, IReadOnlyList<DailyAssignment> Assignments, bool CanMark, int Comments,
    DateOnly? InDate = null, string? ExecutionType = null);
public sealed record DailySummary(int Total, int Pending, int Prepared, int Completed, int Overdue, int Retired);
public sealed record DailyTeam(int TechnicianId, string Name, int Total, int Prepared, int Completed, int Overdue);
public sealed record DailyPage(IReadOnlyList<DailyRow> Items, int Total, int Page, int PageSize,
    DailySummary Summary, IReadOnlyList<DailyTeam> Team, DateTimeOffset? PublishedAt, string? PublishedBy,
    long Revision, DateTimeOffset ServerTime, bool CanManage, bool CanSupervise,
    int Unassigned = 0, IReadOnlyList<string>? UnassignedTests = null, int IncompleteDigitization = 0);
public sealed record DailySelection(Guid Id, long Version);
public sealed record DailyMark(Guid RequestId, IReadOnlyList<DailySelection> Items, string Action, string? Reason = null);
public sealed record DailyMarked(IReadOnlyList<Guid> Ids);
public sealed record DailyComment(Guid RequestId, long Version, string Text);
public sealed record DailyEvent(Guid Id, Guid? ItemId, string Action, string Actor, DateTimeOffset At,
    string Reason, string Before, string After);
public sealed record DailyRule(Guid Id, string Test, int TechnicianId, string Technician, string Category, bool Active, long Version);
public sealed record DailyRuleEdit(Guid RequestId, Guid? Id, long Version, string Test, int TechnicianId,
    string Category, bool Active, string Reason);
public sealed record DailyUserRule(Guid Id, string Test, int TechnicianId, string Technician, bool Active, long Version);
public sealed record DailyUserRuleEdit(Guid RequestId, Guid? Id, long Version, string Test, int TechnicianId, bool Active, string Reason);
public sealed record DailyLegacyAssignment(string Test, string Technician, string Category);
public sealed record DailyCandidate(Guid ExecutionId, string Job, string Test, DateOnly? DueDate,
    string? Service, bool ClosingCandidate, IReadOnlyList<DailyAssignment> Assignments);
public sealed record DailyPreview(DateOnly Day, string Fingerprint, IReadOnlyList<DailyCandidate> Items,
    int Unassigned, IReadOnlyList<string> UnassignedTests, int AlreadyCompleted, int IncompleteDigitization, bool HasPublishedPlan = false);
public sealed record DailyPublish(Guid RequestId, DateOnly Day, string Fingerprint, string Reason);
public sealed record DailyPublished(DateOnly Day, int Added, int Retained, int Retired, long Revision);
