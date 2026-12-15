using Lims.Desktop.Http;

namespace Lims.Desktop.Planning;

public sealed partial class PlanningApiClient
{
    public Task<PlanningCall<T>> Daily<T>(HttpMethod method, string path, object? body, CancellationToken ct) =>
        Send<T>(method, "/api/planning/daily" + path, body, ct);
    public Uri? ProgrammingPortalUri => clients.CreateClient(ApiClientNames.Authorized).BaseAddress is { } address
        ? new Uri(address, "/programacion/index.html") : null;
}
