using System.Net.Http.Json;
using Lims.Contracts.ReferencePreparations;

namespace Lims.Desktop.Http;

public sealed class PreparationManagementApiClient(IHttpClientFactory clients)
{
    private static string Path(string kind, Guid id) => $"api/reference-materials/preparations/{kind switch { "Stock" => "stock", "Intermedia" => "intermediate", "Curva" => "curve", "AQS" => "aqs", _ => throw new ArgumentException("Tipo inválido.", nameof(kind)) }}/{id:D}";
    public Task<ApiCallResult<PreparationManagementDetail>> GetAsync(string kind, Guid id, CancellationToken ct) =>
        SendAsync(HttpMethod.Get, Path(kind, id) + "/management", null, ct);
    public Task<ApiCallResult<PreparationManagementDetail>> UpdateAsync(string kind, Guid id, UpdatePreparationRequest request, CancellationToken ct) =>
        SendAsync(HttpMethod.Put, Path(kind, id) + "/metadata", JsonContent.Create(request), ct);
    public Task<ApiCallResult<PreparationManagementDetail>> ArchiveAsync(string kind, Guid id, ArchivePreparationRequest request, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, Path(kind, id) + "/archive", JsonContent.Create(request), ct);
    private async Task<ApiCallResult<PreparationManagementDetail>> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        using var response = await clients.CreateClient(ApiClientNames.Authorized).SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return new(false, null, await ApiErrorResponse.ReadAsync(response, ct).ConfigureAwait(false), (int)response.StatusCode);
        try
        {
            var result = await response.Content.ReadFromJsonAsync<PreparationManagementDetail>(ct).ConfigureAwait(false);
            return new(result is not null, result, result is null ? ApiErrorResponse.InvalidResponse(response) : null, (int)response.StatusCode);
        }
        catch (System.Text.Json.JsonException) { return new(false, null, ApiErrorResponse.InvalidResponse(response), (int)response.StatusCode); }
    }
}
