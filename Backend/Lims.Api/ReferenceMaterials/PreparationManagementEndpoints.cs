using Lims.Contracts.Permissions;
using Lims.Contracts.ReferencePreparations;
using Lims.Infrastructure.Persistence;

namespace Lims.Api.ReferenceMaterials;

internal static class PreparationManagementEndpoints
{
    public static IEndpointRouteBuilder MapPreparationManagementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        foreach (var (route, kind, view) in new[] { ("stock", "Stock", PermissionCatalog.StockView),
            ("intermediate", "Intermedia", PermissionCatalog.IntermediateView), ("curve", "Curva", PermissionCatalog.CurveView), ("aqs", "AQS", PermissionCatalog.AqsView) })
        {
            var group = endpoints.MapGroup($"/api/reference-materials/preparations/{route}/{{id:guid}}").WithTags(kind);
            group.MapGet("/management", async (Guid id, PreparationManagementService service, HttpContext context, CancellationToken ct) =>
                ReferenceMaterialEndpoints.ToResult(context, await service.GetAsync(kind, id, ct).ConfigureAwait(false))).RequireAuthorization(view);
            group.MapPut("/metadata", async (Guid id, UpdatePreparationRequest request, PreparationManagementService service, HttpContext context, CancellationToken ct) =>
            {
                if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor)) return ReferenceMaterialEndpoints.InvalidSession(context);
                return ReferenceMaterialEndpoints.ToResult(context, await service.UpdateAsync(kind, id, request, actor, ct).ConfigureAwait(false));
            }).RequireAuthorization(view, PermissionCatalog.PreparationEdit(kind));
            group.MapPost("/archive", async (Guid id, ArchivePreparationRequest request, PreparationManagementService service, HttpContext context, CancellationToken ct) =>
            {
                if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor)) return ReferenceMaterialEndpoints.InvalidSession(context);
                return ReferenceMaterialEndpoints.ToResult(context, await service.ArchiveAsync(kind, id, request, actor, ct).ConfigureAwait(false));
            }).RequireAuthorization(view, PermissionCatalog.PreparationArchive(kind));
        }
        return endpoints;
    }
}
