using Lims.Api.ReferenceMaterials;
using Lims.Application.ChemicalSupplies;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Permissions;

namespace Lims.Api.ChemicalSupplies;

internal static class ChemicalSupplyEndpoints
{
    public static void MapChemicalSupplyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/chemical-supplies").WithTags("Suministros químicos");
        group.MapGet("", async (string? search, string? status, string? method, string? location, string? expiry, string? sort, string? laboratory, bool? includeDeleted, int? page, int? pageSize, IChemicalSupplyService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(search, status, includeDeleted ?? false, page ?? 1, pageSize ?? 25, ct, new(method, location, expiry, sort, laboratory)).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.ChemicalSuppliesView);
        group.MapGet("/{id:guid}", async (Guid id, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.GetAsync(id, ct).ConfigureAwait(false))).RequireAuthorization(PermissionCatalog.ChemicalSuppliesView);
        group.MapGet("/{id:guid}/history", async (Guid id, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.HistoryAsync(id, ct).ConfigureAwait(false))).RequireAuthorization(PermissionCatalog.ChemicalSuppliesView);
        group.MapPost("", async (SaveChemicalSupplyRequest request, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
        {
            if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor) || actor <= 0) return ReferenceMaterialEndpoints.InvalidSession(context);
            var result = await service.CreateAsync(request, actor, ct).ConfigureAwait(false);
            return result.IsSuccess ? Results.Created($"/api/chemical-supplies/{result.Value!.Id:D}", result.Value) : ReferenceMaterialEndpoints.ToError(context, result.Error!);
        }).RequireAuthorization(PermissionCatalog.ChemicalSuppliesCreate);
        group.MapPut("/{id:guid}", async (Guid id, SaveChemicalSupplyRequest request, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
        {
            if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor) || actor <= 0) return ReferenceMaterialEndpoints.InvalidSession(context);
            return ReferenceMaterialEndpoints.ToResult(context, await service.UpdateAsync(id, request, actor, ct).ConfigureAwait(false));
        }).RequireAuthorization(PermissionCatalog.ChemicalSuppliesEdit);
        group.MapPost("/{id:guid}/delete", async (Guid id, DeleteChemicalSupplyRequest request, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
        {
            if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor) || actor <= 0) return ReferenceMaterialEndpoints.InvalidSession(context);
            return ReferenceMaterialEndpoints.ToResult(context, await service.DeleteAsync(id, request, actor, ct).ConfigureAwait(false));
        }).RequireAuthorization(PermissionCatalog.ChemicalSuppliesDelete);
        group.MapPost("/{id:guid}/replace", async (Guid id, ReplaceChemicalSupplyRequest request, IChemicalSupplyService service, HttpContext context, CancellationToken ct) =>
        {
            if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actor) || actor <= 0) return ReferenceMaterialEndpoints.InvalidSession(context);
            var result = await service.ReplaceAsync(id, request, actor, ct).ConfigureAwait(false);
            return result.IsSuccess ? Results.Created($"/api/chemical-supplies/{result.Value!.Id:D}", result.Value) : ReferenceMaterialEndpoints.ToError(context, result.Error!);
        }).RequireAuthorization(PermissionCatalog.ChemicalSuppliesReplace);
    }
}
