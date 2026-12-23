using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Lims.Application.Common;
using Lims.Application.ReferencePreparations;
using Lims.Contracts.Errors;
using Lims.Contracts.ReferencePreparations;
using Lims.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Lims.Api.Tests;

public sealed class IntermediateEndpointsTests : IDisposable
{
    private const string Path = "/api/reference-materials/preparations/intermediate";
    private readonly AuthenticationApiFactory _base = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly Repository _repository = new();
    private readonly HttpClient _client;
    public IntermediateEndpointsTests()
    {
        _factory = _base.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<IIntermediateRepository>(); s.AddSingleton<IIntermediateRepository>(_repository); }));
        _client = _factory.CreateClient();
    }
    [Fact]
    public async Task SaveFailureReturnsOriginalCauseAndStageWithoutCredentials()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _repository.CreateException = new IOException("Cannot read intermediate snapshot; Password=private-value");
        using var response = await _client.PostAsJsonAsync(Path, Request());
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("No se pudo guardar la Intermedia.", error.Message, StringComparison.Ordinal);
        Assert.Contains("Paso: Guardar la Intermedia y sus consumos", error.Detail, StringComparison.Ordinal);
        Assert.Contains("IOException: Cannot read intermediate snapshot", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-value", error.Message, StringComparison.Ordinal);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnauthorizedSaveNeverExposesDiagnostics(bool authenticated)
    {
        if (authenticated) _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view");
        _repository.CreateException = new IOException("Internal preparation implementation");
        using var response = await _client.PostAsJsonAsync(Path, Request());
        Assert.Equal(authenticated ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Null(error.Detail);
        Assert.DoesNotContain("Internal preparation implementation", error.Message, StringComparison.Ordinal);
    }
    [Fact]
    public async Task AnonymousAndViewerCannotCreateButViewerCanReadListAndDetail()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(Path)).StatusCode);
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view");
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(Path + "?page=2")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(Path + "/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync(Path + "/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsJsonAsync(Path, Request())).StatusCode);
    }
    [Fact]
    public async Task AdministratorOptionsPreviewAndCreateUseRealCalculatorAndAuthenticatedActor()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        var options = (await _client.GetFromJsonAsync<IntermediateOptions>(Path + "/options"))!;
        Assert.Single(options.Methods); Assert.Single(options.Sources);
        var request = Request();
        using var preview = await _client.PostAsJsonAsync(Path + "/preview", request.Calculation);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(25, (await preview.Content.ReadFromJsonAsync<IntermediateCalculation>())!.Results[0].Concentration);
        using var created = await _client.PostAsJsonAsync(Path, request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(AuthenticationApiFactory.UserId, _repository.Actor);
        Assert.Equal(Path + "/" + request.RequestId.ToString("D"), created.Headers.Location!.ToString());
    }
    [Fact]
    public async Task DateComparisonsArePausedButMissingDatesAndInvalidUnitsAreRejected()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador"); var request = Request();
        using var historical = await _client.PostAsJsonAsync(Path, request with { PreparationDate = request.PreparationDate.AddDays(1), ExpirationDate = request.PreparationDate.AddYears(-2) });
        Assert.Equal(HttpStatusCode.Created, historical.StatusCode);
        using var missingDate = await _client.PostAsJsonAsync(Path, request with { ExpirationDate = default });
        Assert.Equal(HttpStatusCode.BadRequest, missingDate.StatusCode);
        using var invalidUnit = await _client.PostAsJsonAsync(Path + "/preview", request.Calculation with { FinalVolumeUnit = "g" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidUnit.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await invalidUnit.Content.ReadFromJsonAsync<ApiError>())!.Code);
    }
    private CreateIntermediateRequest Request()
    {
        var source = _repository.Source; var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        return new(Guid.NewGuid(), "Intermedia de prueba", new(1, 100, "mL", [new(source.Id, source.Version, 25, "mL")]), today, today.AddDays(30), null);
    }
    private AuthenticationHeaderValue Bearer(string role, params string[] permissions)
    {
        _base.SetIdentity(role, permissions);
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, AuthenticationApiFactory.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)), new(JwtAccessTokenService.SessionIdClaim, AuthenticationApiFactory.SessionId.ToString("D")), new(ClaimTypes.Role, role) };
        claims.AddRange(permissions.Select(p => new Claim(JwtAccessTokenService.PermissionClaim, p)));
        var token = new JwtSecurityToken("Lims.Api.Tests", "Lims.Api.Tests.Client", claims, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(AuthenticationApiFactory.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }
    private sealed class Repository : IIntermediateRepository
    {
        public Exception? CreateException { get; set; }
        public int Actor { get; private set; }
        public IntermediateSource Source { get; } = new(Guid.NewGuid(), "Stock", "STK-TEST", "Analito", 1, "Ensayo", 100, 100, "mL", new(2026, 1, 1), new(2099, 1, 1), Guid.NewGuid(), [new(Guid.NewGuid(), "Analito", null, "LOTE", 100, "mg/L")]);
        public Task<IntermediateOptions> OptionsAsync(DateOnly today, CancellationToken cancellationToken) => Task.FromResult(new IntermediateOptions([new(1, "Ensayo")], [Source]));
        public Task<OperationResult<IntermediateDetail>> CreateAsync(CreateIntermediateRequest request, int actor, string fingerprint, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (CreateException is not null) throw CreateException;
            Actor = actor; var calculation = IntermediateCalculator.Calculate(request.Calculation, [Source]);
            return Task.FromResult(OperationResult.Success(new IntermediateDetail(new(request.RequestId, "INT-TEST", request.Name, "Ensayo", 1, 100, "mL", 100, calculation.Results, request.PreparationDate, request.ExpirationDate, "Test User", "Active"), calculation, [], null, null, now, now, "Test User", Guid.NewGuid())));
        }
        public Task<IntermediatePage> ListAsync(string? search, int page, int pageSize, DateOnly today, CancellationToken cancellationToken, PreparationListFilter? filter = null) => Task.FromResult(new IntermediatePage([], page, pageSize, 0));
        public Task<IntermediateDetail?> GetAsync(Guid id, DateOnly today, CancellationToken cancellationToken) => Task.FromResult<IntermediateDetail?>(null);
    }
    public void Dispose() { _client.Dispose(); _factory.Dispose(); _base.Dispose(); }
}
