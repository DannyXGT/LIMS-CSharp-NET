namespace Lims.Contracts.ReferencePreparations;

public sealed record PreparationMetadata(string Name, DateOnly PreparationDate, DateOnly ExpirationDate,
    string? Notes, string? StorageTemperature);
public sealed record UpdatePreparationRequest(PreparationMetadata Metadata, string Reason, Guid Version);
public sealed record ArchivePreparationRequest(string Reason, Guid Version);
public sealed record PreparationChange(Guid Id, string Action, string Reason, string Actor, DateTimeOffset At,
    PreparationMetadata Before, PreparationMetadata After);
public sealed record PreparationManagementDetail(Guid Id, string Kind, string Code, string Status,
    PreparationMetadata Metadata, Guid Version, IReadOnlyList<PreparationChange> History);
