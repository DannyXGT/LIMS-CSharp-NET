namespace Lims.Domain.Identity;

public sealed class UserAdministrationAudit
{
    public Guid Id { get; set; }
    public int UserId { get; set; }
    public int ActorUserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public string? Before { get; set; }
    public string After { get; set; } = string.Empty;
    public bool PasswordChanged { get; set; }
}
