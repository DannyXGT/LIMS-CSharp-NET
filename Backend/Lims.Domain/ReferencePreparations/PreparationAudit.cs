namespace Lims.Domain.ReferencePreparations;

public sealed class PreparationAudit
{
    private PreparationAudit() { }
    public PreparationAudit(Guid preparationId, string action, string reason, int actor, DateTimeOffset at, string beforeJson, string afterJson)
    {
        Id = Guid.NewGuid(); PreparationId = preparationId; Action = action; Reason = reason.Trim();
        ActorUserId = actor; OccurredAt = at; BeforeJson = beforeJson; AfterJson = afterJson;
    }
    public Guid Id { get; private set; }
    public Guid PreparationId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public int ActorUserId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string BeforeJson { get; private set; } = string.Empty;
    public string AfterJson { get; private set; } = string.Empty;
}
