using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Lims.Contracts.Errors;
using Lims.Contracts.Users;

namespace Lims.Desktop.Http;

internal sealed class UserAdministrationApiClient(IHttpClientFactory clients) : IUserAdministrationApiClient
{
    private const string Path = "api/administration/users";
    private static string UserPath(int id) => Path + "/" + id.ToString(CultureInfo.InvariantCulture);
    public Task<ApiCallResult<UserAdministrationOptions>> OptionsAsync(CancellationToken ct = default) => Send<UserAdministrationOptions>(HttpMethod.Get, Path + "/options", null, ct);
    public Task<ApiCallResult<ManagedUserPage>> ListAsync(string? search, string status, int page, CancellationToken ct = default) =>
        Send<ManagedUserPage>(HttpMethod.Get, Path + "?search=" + Uri.EscapeDataString(search ?? string.Empty) + "&status=" + Uri.EscapeDataString(status) + "&page=" + page.ToString(CultureInfo.InvariantCulture), null, ct);
    public Task<ApiCallResult<ManagedUser>> GetAsync(int id, CancellationToken ct = default) => Send<ManagedUser>(HttpMethod.Get, UserPath(id), null, ct);
    public Task<ApiCallResult<ManagedUser>> SaveAsync(int? id, SaveUserRequest request, CancellationToken ct = default) =>
        Send<ManagedUser>(id is null ? HttpMethod.Post : HttpMethod.Put, id is null ? Path : UserPath(id.Value), JsonContent.Create(request), ct);
    public Task<ApiCallResult<ManagedUser>> ArchiveAsync(int id, string version, CancellationToken ct = default) =>
        Send<ManagedUser>(HttpMethod.Post, UserPath(id) + "/archive", JsonContent.Create(new ArchiveUserRequest(version)), ct);
    public Task<ApiCallResult<UserAdministrationHistoryPage>> HistoryAsync(int id, int page, CancellationToken ct = default) =>
        Send<UserAdministrationHistoryPage>(HttpMethod.Get, UserPath(id) + "/history?page=" + page.ToString(CultureInfo.InvariantCulture), null, ct);
    private async Task<ApiCallResult<T>> Send<T>(HttpMethod method, string path, HttpContent? body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path) { Content = body };
            using var response = await clients.CreateClient(ApiClientNames.Authorized).SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return new(true, await response.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false), null, (int)response.StatusCode);
            ApiError? error = null;
            try { error = await response.Content.ReadFromJsonAsync<ApiError>(ct).ConfigureAwait(false); }
            catch (JsonException) { /* IIS may return HTML or an empty body. */ }
            error ??= new(ErrorCodes.UnexpectedError, response.StatusCode == System.Net.HttpStatusCode.NotFound
                ? "La gestión de usuarios no está disponible en el servidor. Actualice Lims.Api y su base de datos."
                : "No se pudo completar la operación. Actualice la lista y vuelva a intentar.", string.Empty);
            return new(false, default, error, (int)response.StatusCode);
        }
        catch (HttpRequestException) { return Failure<T>(ErrorCodes.NetworkUnavailable, "No se pudo conectar para gestionar usuarios. Compruebe la conexión y reintente."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failure<T>(ErrorCodes.Timeout, "El servidor no confirmó la operación. Recargue el usuario antes de volver a guardar."); }
        catch (JsonException) { return Failure<T>(ErrorCodes.UnexpectedError, "No se pudo interpretar la respuesta. Recargue para comprobar el estado del usuario."); }
    }
    private static ApiCallResult<T> Failure<T>(string code, string message) => new(false, default, new(code, message, string.Empty), 0);
}
