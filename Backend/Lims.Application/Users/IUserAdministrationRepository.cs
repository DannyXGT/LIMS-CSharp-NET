using Lims.Application.Common;
using Lims.Contracts.Users;

namespace Lims.Application.Users;

public interface IUserAdministrationRepository
{
    Task<OperationResult<UserAdministrationOptions>> OptionsAsync(int actor, CancellationToken ct);
    Task<OperationResult<ManagedUserPage>> ListAsync(int actor, string? search, string? status, int page, CancellationToken ct);
    Task<OperationResult<ManagedUser>> GetAsync(int actor, int id, CancellationToken ct);
    Task<OperationResult<ManagedUser>> SaveAsync(int actor, int? id, SaveUserRequest request, CancellationToken ct);
    Task<OperationResult<ManagedUser>> ArchiveAsync(int actor, int id, string version, CancellationToken ct);
    Task<OperationResult<UserAdministrationHistoryPage>> HistoryAsync(int actor, int id, int page, CancellationToken ct);
}
