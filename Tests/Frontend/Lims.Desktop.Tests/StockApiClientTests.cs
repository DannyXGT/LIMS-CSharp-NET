using System.Net;
using System.Text;
using Lims.Contracts.ReferencePreparations;
using Lims.Contracts.Errors;
using Lims.Desktop.Http;

namespace Lims.Desktop.Tests;

public sealed class StockApiClientTests
{
    [Fact]
    public async Task OriginalFailureDetailSurvivesHttpParsingAndPresentation()
    {
        using var handler = new ErrorHandler(HttpStatusCode.InternalServerError,
            """{"code":"unexpected_error","message":"El servidor encontró un fallo interno.","correlationId":"hidden-reference","detail":"Paso: Guardar Stock\nIOException: Cannot load stock mapper"}""");
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
        var error = await OptionsError("stock", new Factory(client));
        Assert.Equal("Paso: Guardar Stock\nIOException: Cannot load stock mapper", error!.Detail);
        Assert.Contains(error.Detail!, Lims.Desktop.Presentation.ReferenceMaterialErrors.PreparationMessage(error), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadFiltersAreEncodedAndSentToThePaginatedEndpoint(bool intermediate)
    {
        using var handler = new FilterHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
        var filter = new PreparationListFilter("Expired", "Low", "EPA & método");
        if (intermediate)
            Assert.True((await new IntermediateApiClient(new Factory(client)).ListAsync("lote & 1", 3, CancellationToken.None, filter)).IsSuccess);
        else
            Assert.True((await new StockApiClient(new Factory(client)).ListAsync("lote & 1", 3, CancellationToken.None, filter)).IsSuccess);
        var query = handler.RequestUri!.Query;
        Assert.Contains("page=3&pageSize=25", query, StringComparison.Ordinal);
        Assert.Contains("status=Expired&availability=Low", query, StringComparison.Ordinal);
        Assert.Contains("method=" + Uri.EscapeDataString(filter.Method!), query, StringComparison.Ordinal);
        Assert.Contains("search=" + Uri.EscapeDataString("lote & 1"), query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedSuccessResponseDoesNotCrashAndPreservesRetryMessage()
    {
        using var handler = new ResponseHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
        var api = new StockApiClient(new Factory(client));
        var response = await api.CreateAsync(new CreateStockRequest(Guid.NewGuid(), "Stock",
            new(Guid.NewGuid(), Guid.NewGuid(), 100, "mg/L", 1000, "mL"), new DateOnly(2026, 10, 6), null), CancellationToken.None);
        Assert.False(response.IsSuccess);
        Assert.Contains("Reintente esta misma solicitud", response.Error?.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, ErrorCodes.ValidationError, "datos")]
    [InlineData(401, ErrorCodes.InvalidSession, "sesión")]
    [InlineData(403, ErrorCodes.Forbidden, "autorización")]
    [InlineData(404, ErrorCodes.NotFound, "servidor")]
    [InlineData(409, ErrorCodes.Conflict, "registro")]
    [InlineData(500, ErrorCodes.UnexpectedError, "explicación")]
    [InlineData(502, ErrorCodes.ServerUnavailable, "disponible")]
    [InlineData(503, ErrorCodes.ServerUnavailable, "disponible")]
    [InlineData(504, ErrorCodes.Timeout, "tiempo de espera")]
    public async Task EmptyOrHtmlErrorsHaveReadableExplanationAndPreserveHeaderReference(int status, string code, string explanation)
    {
        foreach (var kind in new[] { "stock", "intermediate", "commercial", "curve" })
        {
            using var handler = new ErrorHandler((HttpStatusCode)status, "<html>Error</html>");
            using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
            var error = await OptionsError(kind, new Factory(client));
            Assert.Equal(code, error!.Code);
            Assert.Contains(explanation, error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("header-reference-123", error.CorrelationId);
            Assert.DoesNotContain("<html>", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task StructuredServerExplanationAndReferenceAreNotReplacedByHttpFallback()
    {
        foreach (var kind in new[] { "stock", "intermediate", "commercial", "curve" })
        {
            using var handler = new ErrorHandler(HttpStatusCode.InternalServerError,
                "{\"code\":\"data.numeric_out_of_range\",\"message\":\"El servidor no pudo leer un decimal. Revise la configuracion numerica.\",\"correlationId\":\"body-reference-123\"}");
            using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
            var error = await OptionsError(kind, new Factory(client));
            Assert.Equal(ErrorCodes.NumericValueOutOfRange, error!.Code);
            Assert.Contains("leer un decimal", error.Message, StringComparison.Ordinal);
            Assert.Equal("body-reference-123", error.CorrelationId);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task MissingErrorPropertiesStillProduceExplanation(string body)
    {
        using var handler = new ErrorHandler(HttpStatusCode.InternalServerError, body);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://fixture.invalid/") };
        var error = await OptionsError("stock", new Factory(client));
        Assert.False(string.IsNullOrWhiteSpace(error!.Message));
        Assert.Equal("header-reference-123", error.CorrelationId);
    }

    private static async Task<ApiError?> OptionsError(string kind, Factory factory) => kind switch
    {
        "stock" => (await new StockApiClient(factory).OptionsAsync(CancellationToken.None)).Error,
        "intermediate" => (await new IntermediateApiClient(factory).OptionsAsync(CancellationToken.None)).Error,
        "commercial" => (await new CommercialPreparationApiClient(factory).OptionsAsync("Stock", null, CancellationToken.None)).Error,
        _ => (await new SolutionGroupApiClient(factory).OptionsAsync("Curva", CancellationToken.None)).Error,
    };

    private sealed class ErrorHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            response.Headers.Add("X-Correlation-ID", "header-reference-123");
            return Task.FromResult(response);
        }
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
    private sealed class ResponseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("unparseable success", Encoding.UTF8, "application/json") });
    }
    private sealed class FilterHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"items\":[],\"page\":3,\"pageSize\":25,\"totalCount\":0,\"filtersApplied\":true}", Encoding.UTF8, "application/json") });
        }
    }
}
