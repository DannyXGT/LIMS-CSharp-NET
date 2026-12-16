using Lims.Api.Authentication;
using Lims.Api.ReferenceMaterials;
using Lims.Application.Users;
using Lims.Contracts.Users;

namespace Lims.Api.Users;

internal static class UserAdministrationEndpoints
{
    public static void MapUserAdministrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/administration/users").WithTags("Users").RequireAuthorization(LimsPolicies.RequireAdministrator);
        group.MapGet("/options", async (IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.OptionsAsync(Actor(context), ct).ConfigureAwait(false)));
        group.MapGet("/", async (string? search, string? status, int? page, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.ListAsync(Actor(context), search, status, page ?? 1, ct).ConfigureAwait(false)));
        group.MapGet("/{id:int}", async (int id, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.GetAsync(Actor(context), id, ct).ConfigureAwait(false)));
        group.MapPost("/", async (SaveUserRequest request, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.SaveAsync(Actor(context), null, request, ct).ConfigureAwait(false)));
        group.MapPut("/{id:int}", async (int id, SaveUserRequest request, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.SaveAsync(Actor(context), id, request, ct).ConfigureAwait(false)));
        group.MapPost("/{id:int}/archive", async (int id, ArchiveUserRequest request, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.ArchiveAsync(Actor(context), id, request.Version, ct).ConfigureAwait(false)));
        group.MapGet("/{id:int}/history", async (int id, int? page, IUserAdministrationRepository repository, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await repository.HistoryAsync(Actor(context), id, page ?? 1, ct).ConfigureAwait(false)));
    }
    private static int Actor(HttpContext context) => ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor) ? actor : 0;
}
