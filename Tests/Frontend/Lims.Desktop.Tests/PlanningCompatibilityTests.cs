using System.Net;
using System.Net.Http.Json;
using Lims.Contracts.Permissions;
using Lims.Contracts.Planning;
using Lims.Desktop.Planning;

namespace Lims.Desktop.Tests;

public sealed class PlanningCompatibilityTests
{
    [Fact]
    public async Task WorkflowTimeoutDistinguishesReadOnlyPreviewFromAnUncertainSave()
    {
        using var factory=new ClientFactory(_=>throw new TaskCanceledException("Simulated server timeout"));var api=new PlanningApiClient(factory);
        var preview=await api.PreviewWorkflow(new([Guid.NewGuid()],[]),default);Assert.Contains("selección",preview.Error);Assert.DoesNotContain("importación",preview.Error);Assert.DoesNotContain("guardó",preview.Error);
        var save=await api.CreateWorkflow(new(Guid.NewGuid(),"Reanalysis",[],1,"Motivo"),default);Assert.Contains("misma solicitud",save.Error);Assert.Contains("ya se guardó",save.Error);
    }
    [Fact]
    public async Task ClosureFailurePreservesFriendlyMessageCodeAndSupportReference()
    {
        using var factory=new ClientFactory(_=>new(HttpStatusCode.ServiceUnavailable){Content=JsonContent.Create(new{
            code="database.schema_out_of_date",message="El servidor necesita una actualización.",detail="Technical detail",correlationId="closure-test-42"})});
        var result=await new PlanningApiClient(factory).Closures(new(),default);
        Assert.False(result.IsSuccess);Assert.Null(result.Value);Assert.Equal(503,result.StatusCode);
        Assert.Equal("El servidor necesita una actualización.",result.Error);
        Assert.Equal("database.schema_out_of_date",result.ErrorCode);Assert.Equal("closure-test-42",result.CorrelationId);
    }
    [Theory]
    [InlineData("{\"detail\":\"Servidor ocupado\",\"traceId\":\"trace-1\"}","Servidor ocupado","trace-1")]
    [InlineData("{\"error\":{\"code\":\"server.unavailable\",\"message\":\"No disponible\",\"correlationId\":\"trace-2\"}}","No disponible","trace-2")]
    [InlineData("[]","La API no pudo completar la operación.",null)]
    [InlineData("{\"code\":\"server.unavailable\",\"correlationId\":\"trace-3\"}","La API no pudo completar la operación.","trace-3")]
    [InlineData("<html>Service unavailable</html>","La API no pudo completar la operación.",null)]
    public async Task ClosureFailureSupportsLegacyAndNonJsonResponses(string body,string expected,string? reference)
    {
        using var factory=new ClientFactory(_=>new(HttpStatusCode.ServiceUnavailable){Content=new StringContent(body)});
        var result=await new PlanningApiClient(factory).Closures(new(),default);
        Assert.False(result.IsSuccess);Assert.Equal(expected,result.Error);Assert.Equal(reference,result.CorrelationId);
    }
    private static readonly string[] ImportClientSequence=["Lims.PlanningImport","Lims.PlanningImport","Lims.PlanningImport","Lims.PlanningImport","Lims.Authorized"];
    [Fact]
    public async Task WorkbookPreviewInspectionAndConfirmationUseTheImportClientWhileQueriesKeepTheirClient()
    {
        using var factory=new ClientFactory(_=>new(HttpStatusCode.NoContent));
        var api=new PlanningApiClient(factory);var id=Guid.NewGuid();
        await api.Preview("Summary.xlsx",[],"Report.xlsx",[],new("First",new(2026,12,2)),default);
        await api.PreviewSupplement("Side2.xlsx",[],new(2026,12,2),default);
        await api.InspectImport(id,default);await api.Confirm(id,default);await api.Batches(default);
        Assert.Equal(ImportClientSequence,factory.ClientNames);
    }
    [Fact]
    public async Task ImportTimeoutDistinguishesAnUnconfirmedPreviewFromAnUncertainConfirmation()
    {
        using var factory=new ClientFactory(_=>throw new TaskCanceledException("Simulated server timeout"));
        var api=new PlanningApiClient(factory);
        var preview=await api.Preview("Summary.xlsx",[],"Report.xlsx",[],new("First",new(2026,11,26)),default);
        Assert.False(preview.IsSuccess);Assert.Contains("No se confirmó",preview.Error);Assert.DoesNotContain("historial",preview.Error);
        var confirm=await api.Confirm(Guid.NewGuid(),default);
        Assert.False(confirm.IsSuccess);Assert.Contains("historial",confirm.Error);Assert.Contains("comprobar si se guardó",confirm.Error);
        var history=await api.Batches(default);
        Assert.False(history.IsSuccess);Assert.Contains("consulta",history.Error);Assert.DoesNotContain("guardó",history.Error);
    }
    [Fact]
    public async Task ScheduleRequestsOmitAbsentRevisionAndEncodeSearchBeforeFirstPage()
    {
        var queries=new List<string>();
        using var factory=new ClientFactory(request=>
        {
            queries.Add(request.RequestUri!.Query);
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new ReportSchedulePage([],0,1,100,42))};
        });
        var api=new PlanningApiClient(factory);
        Assert.True((await api.ReportSchedules(new(Search:"JOB & PH"),default)).IsSuccess);
        Assert.DoesNotContain("Revision",queries[0]);Assert.Contains("Search=JOB%20%26%20PH",queries[0]);
        await api.ReportSchedules(new(Page:2,Revision:42),default);Assert.Contains("Revision=42",queries[1]);
    }
    [Fact]
    public async Task OlderServerReportsMissingReportListWithoutPretendingItIsAnEmptyList()
    {
        using var factory=new ClientFactory(_=>new(HttpStatusCode.NotFound));
        var result=await new PlanningApiClient(factory).ReportList(new(),default);
        Assert.False(result.IsSuccess);Assert.Null(result.Value);Assert.Equal(404,result.StatusCode);
        Assert.Contains("servidor",result.Error);Assert.Contains("actualizar",result.Error);
    }
    [Fact]
    public async Task ExistingApiKeepsAuthorizedLaboratoryAvailableWithoutAnotherLogin()
    {
        var paths=new List<string>();
        using var factory=new ClientFactory(request=>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return request.RequestUri.AbsolutePath=="/api/workspaces"?new(HttpStatusCode.NotFound):new(HttpStatusCode.OK){Content=JsonContent.Create(new EffectivePermissions("Analista",[PermissionCatalog.StockView],true))};
        });
        var result=await new PlanningApiClient(factory).Workspaces(default);
        Assert.True(result.IsSuccess);Assert.True(result.Value!.Laboratory);Assert.False(result.Value.Planning);Assert.False(result.Value.Administration);Assert.NotNull(result.Value.Notice);
        Assert.Collection(paths,p=>Assert.Equal("/api/workspaces",p),p=>Assert.Equal("/api/auth/permissions",p));
    }
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AuthenticationAndServiceFailuresCannotEnableLegacyAccess(HttpStatusCode status)
    {
        var requests=0;using var factory=new ClientFactory(_=>{requests++;return new(status);});
        var result=await new PlanningApiClient(factory).Workspaces(default);
        Assert.False(result.IsSuccess);Assert.Null(result.Value);Assert.Equal(1,requests);
    }
    [Fact]
    public async Task LegacyApiDoesNotExposeSpacesWhenCurrentAccountHasNoPermissions()
    {
        using var factory=new ClientFactory(request=>request.RequestUri!.AbsolutePath=="/api/workspaces"?new(HttpStatusCode.NotFound):new(HttpStatusCode.OK){Content=JsonContent.Create(new EffectivePermissions("Usuario",[],true))});
        var result=await new PlanningApiClient(factory).Workspaces(default);
        Assert.True(result.IsSuccess);Assert.False(result.Value!.Laboratory);Assert.False(result.Value.Planning);Assert.False(result.Value.Administration);
    }
    private sealed class ClientFactory : IHttpClientFactory,IDisposable
    {
        private readonly HttpClient _client;
        public List<string> ClientNames{get;}=[];
        public ClientFactory(Func<HttpRequestMessage,HttpResponseMessage> response)=>_client=new(new Handler(response)){BaseAddress=new Uri("https://localhost")};
        public HttpClient CreateClient(string name){ClientNames.Add(name);return _client;}
        public void Dispose()=>_client.Dispose();
        private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> response):HttpMessageHandler
        {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)=>Task.FromResult(response(request));}
    }
}
