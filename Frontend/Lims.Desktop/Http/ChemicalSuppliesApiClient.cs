using System.Globalization;
using System.Net.Http.Json;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Errors;

namespace Lims.Desktop.Http;

internal sealed class ChemicalSuppliesApiClient(IHttpClientFactory clients) : IChemicalSuppliesApiClient
{
    private const string Path = "api/chemical-supplies";
    public Task<ApiCallResult<ChemicalSupplyPage>> ListAsync(string? search, string? status, bool includeDeleted, int page, CancellationToken ct, ChemicalSupplyFilter? filter = null) =>
        SendAsync<ChemicalSupplyPage>(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture,
            $"{Path}?search={Uri.EscapeDataString(search?.Trim() ?? string.Empty)}&status={Uri.EscapeDataString(status ?? string.Empty)}&includeDeleted={includeDeleted}&page={page}&pageSize=25&method={Uri.EscapeDataString(filter?.Method ?? string.Empty)}&location={Uri.EscapeDataString(filter?.Location ?? string.Empty)}&expiry={Uri.EscapeDataString(filter?.Expiry ?? string.Empty)}&sort={Uri.EscapeDataString(filter?.Sort ?? string.Empty)}&laboratory={Uri.EscapeDataString(filter?.Laboratory ?? string.Empty)}"), null, ct);
    public Task<ApiCallResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct) => SendAsync<ChemicalSupply>(HttpMethod.Get, $"{Path}/{id:D}", null, ct);
    public Task<ApiCallResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct) =>
        SendAsync<IReadOnlyList<ChemicalSupplyHistory>>(HttpMethod.Get, $"{Path}/{id:D}/history", null, ct);
    public Task<ApiCallResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, CancellationToken ct) => SendAsync<ChemicalSupply>(HttpMethod.Post, Path, request, ct);
    public Task<ApiCallResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, CancellationToken ct) => SendAsync<ChemicalSupply>(HttpMethod.Put, $"{Path}/{id:D}", request, ct);
    public Task<ApiCallResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, CancellationToken ct) => SendAsync<ChemicalSupply>(HttpMethod.Post, $"{Path}/{id:D}/replace", request, ct);
    public Task<ApiCallResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, CancellationToken ct) => SendAsync<ChemicalSupply>(HttpMethod.Post, $"{Path}/{id:D}/delete", request, ct);

    private async Task<ApiCallResult<T>> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, body.GetType()) };
            using var response = await clients.CreateClient(ApiClientNames.Authorized).SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var value = await response.Content.ReadFromJsonAsync<T>(ct).ConfigureAwait(false);
                return new(value is not null, value, null, (int)response.StatusCode);
            }
            ApiError? error = null;
            try { error = await response.Content.ReadFromJsonAsync<ApiError>(ct).ConfigureAwait(false); }
            catch (System.Text.Json.JsonException) { }
            return new(false, default, error ?? new ApiError(ErrorCodes.UnexpectedError, "No se pudo completar la operación.", string.Empty), (int)response.StatusCode);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new(false, default, new ApiError(ErrorCodes.UnexpectedError,
                "No se pudo confirmar la operación con el servidor. Reintente o actualice la tabla para comprobar el resultado.", string.Empty), 0);
        }
    }
}
