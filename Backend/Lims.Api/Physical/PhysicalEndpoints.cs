using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Lims.Infrastructure.Physical;
using Lims.Infrastructure.Planning;

namespace Lims.Api.Physical;

internal static class PhysicalEndpoints
{
    public static void AddPhysical(this IServiceCollection services,IConfiguration configuration)
    {
        var options=configuration.GetSection("Physical").Get<PhysicalOptions>()??new();
        var bundled=Path.Combine(AppContext.BaseDirectory,"Templates","Physical");
        if(options.Templates.Count==0&&File.Exists(Path.Combine(bundled,"physical.crocking.json")))
        {
            var definitions=new ConfigurationBuilder().AddJsonFile(Path.Combine(bundled,"physical.crocking.json")).Build();
            options.Templates=definitions.GetSection("Physical:Templates").Get<List<PhysicalTemplate>>()??[];
            options.TemplateRoot??=bundled;
        }
        services.AddSingleton(options);
        services.AddSingleton<IPhysicalDocumentRenderer,PhysicalDocumentRenderer>();services.AddScoped<PhysicalStore>();
        foreach(var code in PhysicalPermissions.All)services.AddAuthorizationBuilder().AddPolicy(code,p=>p.RequireAuthenticatedUser().RequireAssertion(c=>Allowed(c.User,code)));
    }
    private static bool Allowed(System.Security.Claims.ClaimsPrincipal user,string code)=>user.IsInRole("Administrador")
        || PhysicalDepartmentAccess.IsPhysicalDepartment(user.FindFirst("department")?.Value)&&user.HasClaim("permission",code);
    private static int Actor(HttpContext context)=>ReferenceMaterials.ReferenceMaterialEndpoints.TryGetActorUserId(context,out var id)?id:throw new PlanningValidationException("Sesión inválida.");
    public static void MapPhysical(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/physical").WithTags("Physical").RequireAuthorization(PhysicalPermissions.View);
        group.AddEndpointFilter(async(context,next)=>
        {
            try
            {
                var scan=context.Arguments.OfType<PhysicalScan>().FirstOrDefault();
                if(scan is not null)
                {
                    string code;try{code=PhysicalPermissions.ForMode(scan.Mode);}catch(ArgumentException){return Results.Problem(statusCode:400,detail:"Modo de escaneo desconocido.");}
                    if(!Allowed(context.HttpContext.User,code))return Results.Forbid();
                }
                if(!HttpMethods.IsGet(context.HttpContext.Request.Method))
                {
                    var services=context.HttpContext.RequestServices;
                    await services.GetRequiredService<PlanningIdentityDatabase>().RegisterActorAsync(services.GetRequiredService<PlanningDatabase>(),Actor(context.HttpContext),context.HttpContext.RequestAborted).ConfigureAwait(false);
                }
                return await next(context).ConfigureAwait(false);
            }
            catch(PlanningValidationException ex){return Results.Problem(statusCode:400,detail:ex.Message);}
            catch(PlanningConflictException ex){return Results.Problem(statusCode:409,detail:ex.Message);}
            catch(Npgsql.PostgresException ex)when(ex.SqlState=="23505"){return Results.Problem(statusCode:409,detail:"La operación ya existe o cambió de revisión. Vuelva a consultar.");}
        });
        group.MapGet("/programming",async([AsParameters]PhysicalQuery query,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.QueryAsync(query,ct).ConfigureAwait(false)));
        group.MapGet("/worksheet",async(string code,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.WorksheetAsync(code,ct).ConfigureAwait(false)));
        group.MapGet("/status",async(PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.AvailabilityAsync(ct).ConfigureAwait(false)));
        group.MapGet("/templates",(PhysicalStore store)=>Results.Ok(store.Templates()));
        group.MapGet("/executions/{id:guid}/runs",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.RunsAsync(id,ct).ConfigureAwait(false)));
        group.MapPost("/scan",async(PhysicalScan request,PhysicalStore store,HttpContext context,CancellationToken ct)=>
        {
            string permission;try{permission=PhysicalPermissions.ForMode(request.Mode);}catch(ArgumentException){return Results.Problem(statusCode:400,detail:"Modo de escaneo desconocido.");}
            if(!Allowed(context.User,permission))return Results.Forbid();
            return Results.Ok(await store.ScanAsync(request,Actor(context),ct).ConfigureAwait(false));
        });
        group.MapPost("/stickers",async(PhysicalStickerAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.StickerActionAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Stickers);
        group.MapGet("/prints",async([Microsoft.AspNetCore.Mvc.FromQuery] Guid[]? runIds,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.PrintQueueAsync(ct,runIds).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Stickers);
        group.MapPost("/prints",async(PhysicalPrintAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.PrintActionAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Stickers);
        group.MapGet("/runs/{id:guid}/forms",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.FormsAsync(id,ct).ConfigureAwait(false)));
        group.MapGet("/runs/{id:guid}/stickers",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.StickersAsync(id,ct).ConfigureAwait(false)));
        group.MapGet("/runs/{id:guid}/specimens",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.SpecimensAsync(id,ct).ConfigureAwait(false)));
        group.MapPut("/specimens",async(PhysicalSpecimenSave request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.SaveSpecimensAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Cut);
        group.MapPost("/runs/{id:guid}/prepare",async(Guid id,PhysicalPrepareRequest request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.PrepareAsync(id,request.RequestId,request.Station,request.CompletedForms,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Prepare);
        group.MapGet("/runs/{id:guid}/history",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.HistoryAsync(id,ct).ConfigureAwait(false)));
        group.MapPost("/forms",async(PhysicalFormRequest request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.CreateFormsAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Forms);
        group.MapPut("/forms/{id:guid}/results",async(Guid id,PhysicalResultSave request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.SaveResultsAsync(id,request,Actor(context),Allowed(context.User,PhysicalPermissions.Correct),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Verify);
        group.MapPost("/forms/{id:guid}/void",async(Guid id,PhysicalFormAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.VoidFormAsync(id,request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Correct);
        group.MapPost("/forms/{id:guid}/template",async(Guid id,PhysicalTemplateBind request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.BindTemplateAsync(id,request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Correct);
        group.MapPost("/runs/repeat",async(PhysicalRunAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.RepeatAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Correct);
        group.MapPost("/runs/reopen",async(PhysicalRunAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.ReopenAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Correct);
        group.MapPost("/forms/{id:guid}/issue",async(Guid id,PhysicalFormAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.IssueAsync(id,request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Verify);
        group.MapGet("/forms/{id:guid}/reports",async(Guid id,PhysicalStore store,CancellationToken ct)=>Results.Ok(await store.ReportsAsync(id,ct).ConfigureAwait(false)));
        group.MapPost("/forms/{id:guid}/print",async(Guid id,PhysicalFormAction request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.File(await store.BlankFormAsync(id,Actor(context),request.Reason,ct).ConfigureAwait(false),"application/pdf",$"Formato-{id:N}.pdf")).RequireAuthorization(PhysicalPermissions.Forms);
        group.MapGet("/reports/{id:guid}/file",async(Guid id,bool? xlsx,PhysicalStore store,CancellationToken ct)=>
        {var file=await store.DownloadAsync(id,xlsx==true,ct).ConfigureAwait(false);return Results.File(file.Path,file.ContentType,file.Name,enableRangeProcessing:true);});
        group.MapPost("/routes",async(PhysicalRouteChange request,PhysicalStore store,HttpContext context,CancellationToken ct)=>Results.Ok(await store.ConfigureRouteAsync(request.RequestId,request.Route,request.Reason,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PhysicalPermissions.Configure);
    }
    private sealed record PhysicalRouteChange(Guid RequestId,PhysicalRoute Route,string Reason);
    private sealed record PhysicalPrepareRequest(Guid RequestId,string Station,IReadOnlyList<Guid> CompletedForms);
}
