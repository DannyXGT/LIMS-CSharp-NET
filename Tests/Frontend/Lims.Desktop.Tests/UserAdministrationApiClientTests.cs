using System.Net;
using System.Net.Http.Json;
using Lims.Contracts.Errors;
using Lims.Contracts.Users;
using Lims.Desktop.Http;

namespace Lims.Desktop.Tests;

public sealed class UserAdministrationApiClientTests
{
    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task SavePreservesServerErrorAndDoesNotRetryOrReportSuccess(HttpStatusCode status)
    {
        using var handler = new Handler(_ => new(status) { Content = JsonContent.Create(new ApiError(ErrorCodes.Conflict, "Recargue la cuenta.", "test-correlation")) });
        using var http = new HttpClient(handler) { BaseAddress = new("https://example.invalid/") };
        var api = new UserAdministrationApiClient(new Factory(http));
        var result = await api.SaveAsync(84, new("User", "user@intertek.com", 2, 1, true, [], Version: "v1"));
        Assert.False(result.IsSuccess); Assert.Null(result.Value); Assert.Equal("test-correlation", result.Error!.CorrelationId);
        Assert.Equal((int)status, result.StatusCode); Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpMethod.Put, handler.Method); Assert.Equal("/api/administration/users/84", handler.Path);
    }
    [Fact]
    public async Task ArchiveSendsConcurrencyVersionToDedicatedAction()
    {
        using var handler = new Handler(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new ManagedUser(84, "User", "user@intertek.com", 2, "Analista", 1, "Lab", false, DateTime.MinValue, [], "v2")) };
        });
        using var http = new HttpClient(handler) { BaseAddress = new("https://example.invalid/") };
        var result = await new UserAdministrationApiClient(new Factory(http)).ArchiveAsync(84, "v1");
        Assert.True(result.IsSuccess); Assert.False(result.Value!.IsActive);
        Assert.Equal("/api/administration/users/84/archive", handler.Path);
        Assert.Contains("v1", handler.Body, StringComparison.Ordinal);
    }
    [Fact]
    public async Task MissingServerModuleProducesActionableDeploymentMessage()
    {
        using var handler = new Handler(_ => new(HttpStatusCode.NotFound) { Content = new StringContent("<html>Not found</html>") });
        using var http = new HttpClient(handler) { BaseAddress = new("https://example.invalid/") };
        var result = await new UserAdministrationApiClient(new Factory(http)).OptionsAsync();
        Assert.False(result.IsSuccess); Assert.Contains("Actualice Lims.Api", result.Error!.Message, StringComparison.Ordinal);
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Path { get; private set; }
        public string? Body { get; private set; }
        public HttpMethod? Method { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; Path = request.RequestUri!.AbsolutePath; Method = request.Method; Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken); return respond(request); }
    }
    private sealed class Factory(HttpClient client) : IHttpClientFactory { public HttpClient CreateClient(string name) => client; }
}
