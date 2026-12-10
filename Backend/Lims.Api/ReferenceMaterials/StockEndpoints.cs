using Lims.Application.ReferencePreparations;
using Lims.Contracts.Permissions;
using Lims.Contracts.ReferencePreparations;

namespace Lims.Api.ReferenceMaterials;

internal static class StockEndpoints
{
    public static IEndpointRouteBuilder MapStockEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/reference-materials/preparations/stock").WithTags("Stock");
        group.MapCommercial("Stock", PermissionCatalog.StockView, PermissionCatalog.StockCreate);
        group.MapGet("/solvents", async (string? search, IStockService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.SolventsAsync(search, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.StockCreate);
        group.MapGet("/options", (IStockService service) => Results.Ok(service.GetOptions()))
            .RequireAuthorization(PermissionCatalog.StockCreate);
        group.MapGet("/sources", async (string? search, int? page, int? pageSize, IStockService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.SourcesAsync(search, page ?? 1, pageSize ?? 25, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.StockCreate);
        group.MapPost("/preview", async (StockCalculationRequest request, IStockService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.PreviewAsync(request, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.StockCreate);
        group.MapGet("", async (string? status, string? availability, string? method, string? search, int? page, int? pageSize, IStockService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.ListAsync(search, page ?? 1, pageSize ?? 25, cancellationToken, new(status, availability, method)).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.StockView);
        group.MapGet("/{id:guid}", async (Guid id, IStockService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.GetAsync(id, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.StockView);
        group.MapPost("", CreateAsync).RequireAuthorization(PermissionCatalog.StockCreate);
        return endpoints;
    }

    private static async Task<IResult> CreateAsync(CreateStockRequest request, IStockService service, HttpContext context, CancellationToken cancellationToken)
    {
        if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actorUserId) || actorUserId <= 0)
            return ReferenceMaterialEndpoints.InvalidSession(context);
        // Only an authenticated caller authorized to create Stock receives technical failure details.
        context.Items[Lims.Api.Http.StockFailureDetail.AuthorizedSave] = true;
        var result = await service.CreateAsync(request, actorUserId, cancellationToken).ConfigureAwait(false);
        context.Items[Lims.Api.Http.StockFailureDetail.StageKey] = "Enviar la respuesta del guardado de Stock al cliente";
        return result.IsSuccess
            ? Results.Created($"/api/reference-materials/preparations/stock/{result.Value!.Preparation.Id:D}", result.Value)
            : ReferenceMaterialEndpoints.ToError(context, result.Error!);
    }
}
