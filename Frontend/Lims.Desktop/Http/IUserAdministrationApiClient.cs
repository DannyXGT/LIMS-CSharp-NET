using Lims.Contracts.Users;

namespace Lims.Desktop.Http;

public interface IUserAdministrationApiClient
{
    Task<ApiCallResult<UserAdministrationOptions>> OptionsAsync(CancellationToken ct = default);
    Task<ApiCallResult<ManagedUserPage>> ListAsync(string? search, string status, int page, CancellationToken ct = default);
    Task<ApiCallResult<ManagedUser>> GetAsync(int id, CancellationToken ct = default);
    Task<ApiCallResult<ManagedUser>> SaveAsync(int? id, SaveUserRequest request, CancellationToken ct = default);
    Task<ApiCallResult<ManagedUser>> ArchiveAsync(int id, string version, CancellationToken ct = default);
    Task<ApiCallResult<UserAdministrationHistoryPage>> HistoryAsync(int id, int page, CancellationToken ct = default);
}
