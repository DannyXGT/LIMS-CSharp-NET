using Lims.Application.ReferencePreparations;
using Lims.Contracts.Permissions;
using Lims.Contracts.ReferencePreparations;

namespace Lims.Api.ReferenceMaterials;

internal static class IntermediateEndpoints
{
    public static IEndpointRouteBuilder MapIntermediateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/reference-materials/preparations/intermediate").WithTags("Intermediate");
        group.MapCommercial("Intermedia", PermissionCatalog.IntermediateView, PermissionCatalog.IntermediateCreate);
        group.MapGet("/options", async (IIntermediateService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.OptionsAsync(cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.IntermediateCreate);
        group.MapPost("/preview", async (IntermediateCalculationRequest request, IIntermediateService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.PreviewAsync(request, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.IntermediateCreate);
        group.MapGet("", async (string? status, string? availability, string? method, string? search, int? page, int? pageSize, IIntermediateService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.ListAsync(search, page ?? 1, pageSize ?? 25, cancellationToken, new(status, availability, method)).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.IntermediateView);
        group.MapGet("/{id:guid}", async (Guid id, IIntermediateService service, HttpContext context, CancellationToken cancellationToken) =>
            ReferenceMaterialEndpoints.ToResult(context, await service.GetAsync(id, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(PermissionCatalog.IntermediateView);
        group.MapPost("", CreateAsync).RequireAuthorization(PermissionCatalog.IntermediateCreate);
        return endpoints;
    }

    private static async Task<IResult> CreateAsync(CreateIntermediateRequest request, IIntermediateService service, HttpContext context, CancellationToken cancellationToken)
    {
        if (!ReferenceMaterialEndpoints.TryGetActorUserId(context, out var actorUserId) || actorUserId <= 0)
            return ReferenceMaterialEndpoints.InvalidSession(context);
        context.Items[Lims.Api.Http.StockFailureDetail.AuthorizedSave] = true;
        context.Items[Lims.Api.Http.StockFailureDetail.StageKey] = "Guardar la Intermedia y sus consumos";
        var result = await service.CreateAsync(request, actorUserId, cancellationToken).ConfigureAwait(false);
        context.Items[Lims.Api.Http.StockFailureDetail.StageKey] = "Enviar la respuesta del guardado de Intermedia al cliente";
        return result.IsSuccess
            ? Results.Created($"/api/reference-materials/preparations/intermediate/{result.Value!.Preparation.Id:D}", result.Value)
            : ReferenceMaterialEndpoints.ToError(context, result.Error!);
    }
}
