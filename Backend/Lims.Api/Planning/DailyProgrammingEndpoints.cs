using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;
using Lims.Infrastructure.DailyProgramming;
using Lims.Infrastructure.Planning;

namespace Lims.Api.Planning;

internal static class DailyProgrammingEndpoints
{
    private static int Actor(HttpContext context) => ReferenceMaterials.ReferenceMaterialEndpoints.TryGetActorUserId(context, out var id)
        ? id : throw new PlanningValidationException("La sesión del LIMS no es válida.");
    private static bool Has(HttpContext context, string permission) => context.User.IsInRole("Administrador") || context.User.HasClaim("permission", permission);
    private static bool All(HttpContext context) => Has(context, DailyProgrammingPermissions.Supervise) || Has(context, DailyProgrammingPermissions.Manage);
    public static void MapDailyProgramming(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/planning/daily").WithTags("Daily programming").RequireAuthorization(DailyProgrammingPermissions.View);
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                if (!HttpMethods.IsGet(http.Request.Method))
                    await http.RequestServices.GetRequiredService<PlanningIdentityDatabase>().RegisterActorAsync(
                        http.RequestServices.GetRequiredService<PlanningDatabase>(), Actor(http), http.RequestAborted).ConfigureAwait(false);
                return await next(context).ConfigureAwait(false);
            }
            catch (DailyProgrammingAccessException e) { return Results.Problem(statusCode: 403, title: "Asignación no autorizada", detail: e.Message); }
            catch (DailyProgrammingUnavailableException e) { return Results.Problem(statusCode: 503, title: "Programación diaria no instalada", detail: e.Message); }
            catch (PlanningConflictException e) { return Results.Problem(statusCode: 409, title: "La programación cambió", detail: e.Message); }
            catch (PlanningValidationException e) { return Results.Problem(statusCode: 400, title: "Revise la operación", detail: e.Message); }
        });
        group.MapGet("", async ([AsParameters] DailyQuery query, DailyProgrammingStore store, PlanningIdentityDatabase identities, PlanningDatabase database, HttpContext context, CancellationToken ct) =>
        {
            await identities.RegisterActorAsync(database, Actor(context), ct).ConfigureAwait(false);
            return Results.Ok(await store.QueryAsync(query, Actor(context), All(context), Has(context, DailyProgrammingPermissions.Mark), Has(context, DailyProgrammingPermissions.Manage), ct).ConfigureAwait(false));
        });
        group.MapGet("/events", async (DateOnly day, Guid? itemId, DailyProgrammingStore store, HttpContext context, CancellationToken ct) =>
            Results.Ok(await store.EventsAsync(day, itemId, Actor(context), All(context), ct).ConfigureAwait(false)));
        group.MapPost("/marks", async (DailyMark request, DailyProgrammingStore store, HttpContext context, CancellationToken ct) =>
            Results.Ok(await store.MarkAsync(request, Actor(context), Has(context, DailyProgrammingPermissions.Manage), ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Mark);
        group.MapPost("/items/{id:guid}/comments", async (Guid id, DailyComment request, DailyProgrammingStore store, HttpContext context, CancellationToken ct) =>
            Results.Ok(await store.CommentAsync(id, request, Actor(context), Has(context, DailyProgrammingPermissions.Manage), ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Mark);
        group.MapGet("/preview", async (DateOnly day, DailyProgrammingStore store, CancellationToken ct) => Results.Ok(await store.PreviewAsync(day, ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Manage);
        group.MapPost("/publish", async (DailyPublish request, DailyProgrammingStore store, HttpContext context, CancellationToken ct) =>
            Results.Ok(await store.PublishAsync(request, Actor(context), ct).ConfigureAwait(false))).RequireAuthorization(DailyProgrammingPermissions.Manage);
        group.MapGet("/rules", async (DailyProgrammingStore store, CancellationToken ct) => Results.Ok(await store.RulesAsync(ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapGet("/user-rules", async (DailyProgrammingStore store, CancellationToken ct) => Results.Ok(
            (await store.RulesAsync(ct).ConfigureAwait(false)).Select(r => new DailyUserRule(r.Id, r.Test, r.TechnicianId, r.Technician, r.Active, r.Version))))
            .RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapPut("/user-rules", async (DailyUserRuleEdit request, DailyProgrammingStore store, PlanningIdentityDatabase identities, PlanningDatabase database, HttpContext context, CancellationToken ct) =>
        {
            if (request.Active) await identities.RequirePhysicalTechnicianAsync(request.TechnicianId, ct).ConfigureAwait(false);
            await identities.RegisterActorAsync(database, request.TechnicianId, ct).ConfigureAwait(false);
            return Results.Ok(await store.SaveUserRuleAsync(request, Actor(context), ct).ConfigureAwait(false));
        }).RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapGet("/assignment-tests", async (DailyProgrammingStore store, CancellationToken ct) => Results.Ok(await store.AssignmentTestsAsync(ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapGet("/legacy-assignments", async (DailyProgrammingStore store, CancellationToken ct) => Results.Ok(await store.LegacyAssignmentsAsync(ct).ConfigureAwait(false)))
            .RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapGet("/users", async (IPlanningStore store, CancellationToken ct) =>
            Results.Ok((await store.AccessUsersAsync(ct).ConfigureAwait(false))
                .Where(u => Lims.Contracts.Physical.PhysicalDepartmentAccess.IsPhysicalDepartment(u.Department))
                .Select(u => new { u.Id, u.Name, u.Department, CanView = u.Permissions.Contains(DailyProgrammingPermissions.View, StringComparer.Ordinal), CanMark = u.Permissions.Contains(DailyProgrammingPermissions.Mark, StringComparer.Ordinal) })))
            .RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
        group.MapPut("/rules", async (DailyRuleEdit request, DailyProgrammingStore store, PlanningIdentityDatabase identities, PlanningDatabase database, HttpContext context, CancellationToken ct) =>
        {
            if (request.Active) await identities.RequirePhysicalTechnicianAsync(request.TechnicianId, ct).ConfigureAwait(false);
            await identities.RegisterActorAsync(database, request.TechnicianId, ct).ConfigureAwait(false);
            return Results.Ok(await store.SaveRuleAsync(request, Actor(context), ct).ConfigureAwait(false));
        }).RequireAuthorization(DailyProgrammingPermissions.Manage).RequireAuthorization(policy => policy.RequireRole("Administrador"));
    }
}
