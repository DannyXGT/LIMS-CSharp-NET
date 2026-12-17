using Lims.Api.Authentication;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Lims.Infrastructure.Planning;

namespace Lims.Api.Planning;

internal static class BibliotecaEndpoints
{
    private static int Actor(HttpContext context)=>ReferenceMaterials.ReferenceMaterialEndpoints.TryGetActorUserId(context,out var id)?id:throw new PlanningValidationException("Sesión sin identidad válida.");
    internal static void Map(RouteGroupBuilder parent)
    {
        var group=parent.MapGroup("/biblioteca");
        group.MapGet("/",async(PostgresBiblioteca library,CancellationToken ct,string? search=null,int page=1,int pageSize=100)=>Results.Ok(await library.QueryAsync(search,page,pageSize,ct).ConfigureAwait(false)));
        group.MapGet("/entries/{code}",async(string code,PostgresBiblioteca library,CancellationToken ct)=>Results.Ok(await library.DetailAsync(code,ct).ConfigureAwait(false)));
        group.MapGet("/issues",async(PostgresBiblioteca library,CancellationToken ct,string? search=null,int page=1,int pageSize=100)=>Results.Ok(await library.IssuesAsync(search,page,pageSize,ct).ConfigureAwait(false)));
        group.MapPost("/resolve",async(ReportTestRequest request,PostgresBiblioteca library,CancellationToken ct)=>Results.Ok(await library.ResolveAsync(request,ct).ConfigureAwait(false)));
        group.MapGet("/jobs/{job}",async(string job,PostgresBiblioteca library,CancellationToken ct)=>Results.Ok(await library.JobSnapshotsAsync(job,ct).ConfigureAwait(false)));
        group.MapPut("/entries/{code}",async(string code,BibliotecaEdit edit,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>{await library.PublishAsync(code,edit,Actor(context),ct).ConfigureAwait(false);return Results.NoContent();}).RequireAuthorization(PlanningPermissions.Equivalences);
        group.MapPost("/aliases",async(BibliotecaAlias alias,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>{await library.AddAliasAsync(alias,Actor(context),ct).ConfigureAwait(false);return Results.NoContent();}).RequireAuthorization(PlanningPermissions.Equivalences);
        group.MapPost("/panels",async(BibliotecaPanelEdit edit,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>{await library.DecidePanelAsync(edit.Decision,edit.Cas,Actor(context),ct).ConfigureAwait(false);return Results.NoContent();}).RequireAuthorization(PlanningPermissions.Equivalences);
        group.MapPost("/rules",async(BibliotecaClassificationRule rule,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>{await library.PublishClassificationRuleAsync(rule,Actor(context),ct).ConfigureAwait(false);return Results.NoContent();}).RequireAuthorization(PlanningPermissions.Equivalences);
        group.MapPost("/recalculate-open",async(BibliotecaMassRequest request,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>Results.Ok(await library.RecalculateOpenAsync(request,Actor(context),ct).ConfigureAwait(false))).RequireAuthorization(PlanningPermissions.Equivalences);
        group.MapPut("/activation",async(BibliotecaActivation activation,PostgresBiblioteca library,HttpContext context,CancellationToken ct)=>{await library.ActivateAsync(activation,Actor(context),ct).ConfigureAwait(false);return Results.NoContent();}).RequireAuthorization(LimsPolicies.RequireAdministrator);
        group.MapPost("/import",Import).RequireAuthorization(PlanningPermissions.Import).DisableAntiforgery();
        group.MapPost("/import-preview",PreviewImport).RequireAuthorization(PlanningPermissions.Import).DisableAntiforgery();
    }
    private static async Task<IResult> Import(HttpContext context,PostgresBiblioteca library,IHostEnvironment environment,IConfiguration configuration,CancellationToken ct)
    {
        if(!context.Request.HasFormContentType)return Results.BadRequest(new{message="Seleccione un paquete ZIP o evidencia CSV/XLSX."});
        var form=await context.Request.ReadFormAsync(ct).ConfigureAwait(false);var file=form.Files.GetFile("file");
        if(file is null||file.Length is <=0 or >32*1024*1024)return Results.BadRequest(new{message="Seleccione un archivo de hasta 32 MiB."});
        using var buffer=new MemoryStream();await file.CopyToAsync(buffer,ct).ConfigureAwait(false);
        if(file.FileName.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
        {
            if(!environment.IsDevelopment()&&!configuration.GetValue<bool>("Biblioteca:AllowReviewedCatalogueImport"))return Results.BadRequest(new{message="La publicación de paquetes está deshabilitada en este entorno. Requiere habilitación operativa expresa."});
            if(!context.User.IsInRole("Administrador")&&!context.User.HasClaim("permission",PlanningPermissions.Equivalences))return Results.Forbid();
            if(string.IsNullOrWhiteSpace(form["previewToken"]))return Results.BadRequest(new{message="Revise las diferencias del paquete antes de publicar."});
            return Results.Ok(await library.ImportReviewedBundleAsync(buffer.ToArray(),file.FileName,Actor(context),form["previewToken"].ToString(),ct).ConfigureAwait(false));
        }
        return Results.Ok(await library.ImportEvidenceAsync(buffer.ToArray(),file.FileName,form["kind"].ToString(),Actor(context),ct).ConfigureAwait(false));
    }
    private static async Task<IResult> PreviewImport(HttpContext context,PostgresBiblioteca library,CancellationToken ct)
    {
        if(!context.Request.HasFormContentType)return Results.BadRequest();var form=await context.Request.ReadFormAsync(ct).ConfigureAwait(false);var file=form.Files.GetFile("file");
        if(file is null||file.Length is <=0 or >32*1024*1024)return Results.BadRequest();using var buffer=new MemoryStream();await file.CopyToAsync(buffer,ct).ConfigureAwait(false);
        return Results.Ok(await library.PreviewBundleAsync(buffer.ToArray(),ct).ConfigureAwait(false));
    }
}
