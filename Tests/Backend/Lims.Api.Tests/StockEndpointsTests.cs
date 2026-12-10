using Lims.Contracts.ReferenceMaterials;
using System.Globalization;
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
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lims.Api.Tests;

public sealed class StockEndpointsTests : IDisposable
{
    [Fact]
    public async Task UnknownCheckConstraintReachesClientsThatReadOnlyMessage()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = new DbUpdateException("Stock save failed", new PostgresException(
            "new row violates check constraint ck_site_specific_stock_rule", "ERROR", "ERROR", "23514",
            tableName: "reference_preparations", constraintName: "ck_site_specific_stock_rule"));
        _service.CreateException.Data["Lims.Stock.Stage"] = "Guardar el Stock en la base de datos";
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // Emulate the installed clients that never deserialize ApiError.Detail.
        var message = body.RootElement.GetProperty("message").GetString();
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Regla: ck_site_specific_stock_rule", message, StringComparison.Ordinal);
        Assert.Contains("Tabla: reference_preparations", message, StringComparison.Ordinal);
        Assert.Contains("SQLSTATE: 23514", message, StringComparison.Ordinal);
        Assert.Contains("Paso: Guardar el Stock en la base de datos", message, StringComparison.Ordinal);
        Assert.Contains("PostgresException: new row violates", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password=some secret with spaces; missing mapper", "some secret with spaces")]
    [InlineData("{\"client_secret\":\"private-client-value\"}", "private-client-value")]
    [InlineData("postgresql://account:private-uri-value@localhost/db", "private-uri-value")]
    [InlineData("JWT eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.signature", "eyJhbGciOiJIUzI1NiJ9")]
    public async Task TechnicalDetailsRedactSecretsInCommonExceptionFormats(string message, string secret)
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = new IOException(message);
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Contains("IOException:", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnclassifiedStockFailureReturnsOriginalCauseAndStageWithCredentialsRedacted()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.create");
        var cause = new IOException("Cannot load stock mapper; Password=\"do not expose me\"; token=secret-token; Bearer secret-bearer");
        _service.CreateException = new InvalidOperationException("Building Stock response failed", cause);
        _service.CreateException.Data["Lims.Stock.Stage"] = "Leer el Stock guardado";
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Paso: Leer el Stock guardado", error.Detail, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: Building Stock response failed", error.Detail, StringComparison.Ordinal);
        Assert.Contains("IOException: Cannot load stock mapper", error.Detail, StringComparison.Ordinal);
        Assert.Contains("[oculto]", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("do not expose me", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-bearer", error.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseFailureIdentifiesActualMissingColumnAndTableWithoutDumpingRejectedRow()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = new DbUpdateException("Write failed", new PostgresException(
            "column source_volume_taken does not exist", "ERROR", "ERROR", "42703",
            detail: "Failing row contains confidential-row-values", tableName: "reference_preparations", columnName: "source_volume_taken"));
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Contains("column source_volume_taken does not exist", error.Detail, StringComparison.Ordinal);
        Assert.Contains("SQLSTATE: 42703", error.Detail, StringComparison.Ordinal);
        Assert.Contains("Tabla: reference_preparations", error.Detail, StringComparison.Ordinal);
        Assert.Contains("Columna: source_volume_taken", error.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("confidential-row-values", error.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDetailsAreUnavailableToAnonymousAndUnauthorizedCallers(bool authenticated)
    {
        if (authenticated) _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view");
        _service.CreateException = new IOException("Internal save implementation");
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        Assert.Equal(authenticated ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Null(error.Detail);
        Assert.DoesNotContain("Internal save implementation", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing-method", "componentes instalados")]
    [InlineData("missing-field", "componentes instalados")]
    [InlineData("type-load", "componentes instalados")]
    [InlineData("cast", "formato")]
    [InlineData("format", "formato")]
    [InlineData("null-reference", "dato que no estaba disponible")]
    [InlineData("empty", "no lo encontró")]
    [InlineData("multiple", "varios registros")]
    [InlineData("nullable", "valor obligatorio")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Injects runtime exceptions into the fake service to verify safe API error translation.")]
    public async Task RecognizedServerFailuresKeepReadableSummaryAndAttachOriginalCause(string kind, string explanation)
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = kind switch
        {
            "missing-method" => new MissingMethodException("private-assembly-name"),
            "missing-field" => new MissingFieldException("private-field-name"),
            "type-load" => new TypeLoadException("private-type-name"),
            "cast" => new InvalidCastException("private-value"),
            "format" => new FormatException("private-value"),
            "null-reference" => new NullReferenceException("private-value"),
            "empty" => new InvalidOperationException("Sequence contains no elements"),
            "multiple" => new InvalidOperationException("Sequence contains more than one element"),
            _ => new InvalidOperationException("Nullable object must have a value."),
        };
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.False(response.IsSuccessStatusCode);
        Assert.StartsWith("No se pudo guardar el Stock preparado.", error.Message, StringComparison.Ordinal);
        Assert.Contains(explanation, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-", error.Message.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("System.", error.Message.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain(error.CorrelationId, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Referencia de soporte", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingSourceVolumeColumnExplainsTheSpecificRequiredStockUpdate()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = new PostgresException("column p.source_volume_taken does not exist", "ERROR", "ERROR", "42703", columnName: "source_volume_taken");
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("actualización de Stock por volumen", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("source_volume_taken", error.Message.Split('\n')[0], StringComparison.Ordinal);
    }
    private const string Path = "/api/reference-materials/preparations/stock";
    private readonly AuthenticationApiFactory _baseFactory = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly FakeStockService _service = new();
    private readonly FakeCommercialService _commercial = new();
    private readonly HttpClient _client;
    public StockEndpointsTests()
    {
        _factory = _baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ICommercialPreparationService>();
            services.AddSingleton<ICommercialPreparationService>(_commercial);
            services.RemoveAll<IStockService>();
            services.AddSingleton<IStockService>(_service);
        }));
        _client = _factory.CreateClient();
    }
    [Theory]
    [InlineData("42P01", 503, ErrorCodes.DatabaseSchemaOutOfDate, "actualizaciones")]
    [InlineData("42703", 503, ErrorCodes.DatabaseSchemaOutOfDate, "actualizaciones")]
    [InlineData("42883", 503, ErrorCodes.DatabaseSchemaOutOfDate, "actualizaciones")]
    [InlineData("22003", 400, ErrorCodes.NumericValueOutOfRange, "precisión numérica")]
    [InlineData("22001", 400, ErrorCodes.ValidationError, "longitud")]
    [InlineData("23502", 400, ErrorCodes.ValidationError, "dato obligatorio")]
    [InlineData("23503", 409, ErrorCodes.DatabaseConstraintViolation, "registros relacionados")]
    [InlineData("23505", 409, ErrorCodes.DatabaseConstraintViolation, "Ya existe")]
    [InlineData("23514", 409, ErrorCodes.DatabaseConstraintViolation, "fechas")]
    [InlineData("42501", 503, ErrorCodes.DatabaseAccessDenied, "permiso")]
    [InlineData("40P01", 503, ErrorCodes.ServerUnavailable, "simultánea")]
    [InlineData("57014", 503, ErrorCodes.ServerUnavailable, "espera")]
    [InlineData("XX000", 500, ErrorCodes.DatabaseOperationFailed, "rechazó la operación")]
    public async Task StockSaveExplainsDatabaseFailuresWithSeparateSummaryAndOriginalDetail(string sqlState, int status, string code, string explanation)
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _client.DefaultRequestHeaders.Add("X-Correlation-ID", "stock-readable-error-123");
        _service.CreateException = new DbUpdateException("private-wrapper-detail",
            new PostgresException("private-database-detail", "ERROR", "ERROR", sqlState,
                constraintName: "ck_reference_preparations_dates"));
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        Assert.Equal(status, (int)response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Equal(code, error.Code);
        Assert.StartsWith("No se pudo guardar el Stock preparado.", error.Message, StringComparison.Ordinal);
        Assert.Contains(explanation, error.Message, StringComparison.Ordinal);
        Assert.Equal("stock-readable-error-123", error.CorrelationId);
        Assert.DoesNotContain("private-", error.Message.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("ck_reference", error.Message.Split('\n')[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("overflow", ErrorCodes.NumericValueOutOfRange, "precisión requerida")]
    [InlineData("timeout", ErrorCodes.Timeout, "tiempo de espera")]
    [InlineData("connection", ErrorCodes.ServerUnavailable, "comunicarse con la base de datos")]
    [InlineData("unknown", ErrorCodes.UnexpectedError, "fallo interno")]
    public async Task StockSaveDistinguishesNumericConnectionAndUnknownFailures(string kind, string code, string explanation)
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.CreateException = kind switch
        {
            "overflow" => new InvalidOperationException("private-detail", new OverflowException("private-decimal-detail")),
            "timeout" => new TimeoutException("private-timeout-detail"),
            "connection" => new NpgsqlException("private-connection-detail"),
            _ => new InvalidOperationException("private-detail"),
        };
        using var response = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(code, error.Code);
        Assert.Contains(explanation, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-", error.Message.Split('\n')[0], StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(error.CorrelationId));
    }
    [Fact]
    public async Task AnonymousRequestsAreRejected()
    {
        using var response = await _client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
    [Fact]
    public async Task ViewerCanListAndOpenButCannotPrepare()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view");
        using var list = await _client.GetAsync(Path + "?page=2&search=Stock");
        using var detail = await _client.GetAsync(Path + "/" + Guid.NewGuid());
        using var options = await _client.GetAsync(Path + "/options");
        using var preview = await _client.PostAsJsonAsync(Path + "/preview", Calculation);
        using var solvents = await _client.GetAsync(Path + "/solvents");
        Assert.Equal(HttpStatusCode.Forbidden, solvents.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(2, (await list.Content.ReadFromJsonAsync<StockPage>())!.Page);
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, options.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, preview.StatusCode);
    }
    [Fact]
    public async Task AdministratorCanReadOptionsAndSourcesWithoutExplicitPermissionRows()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        using var options = await _client.GetAsync(Path + "/options");
        using var sources = await _client.GetAsync(Path + "/sources?search=CAS");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        Assert.Equal("mg/L", Assert.Single((await options.Content.ReadFromJsonAsync<StockOptions>())!.ConcentrationUnits));
        Assert.Equal(HttpStatusCode.OK, sources.StatusCode);
        using var solvents = await _client.GetAsync(Path + "/solvents?search=MeOH");
        Assert.Equal(HttpStatusCode.OK, solvents.StatusCode);
    }
    [Fact]
    public async Task PreviewCarriesParametersAndCreateUsesAuthenticatedActorAndCreatedLocation()
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view", "reference_materials.create");
        using var preview = await _client.PostAsJsonAsync(Path + "/preview", Calculation);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(Calculation, _service.LastPreview);
        using var created = await _client.PostAsJsonAsync(Path, new CreateStockRequest(Guid.NewGuid(), "Stock", Calculation, new DateOnly(2026, 10, 6), null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = (await created.Content.ReadFromJsonAsync<StockDetail>())!;
        Assert.Equal(AuthenticationApiFactory.UserId, _service.ActorUserId);
        Assert.Equal(Path + "/" + body.Preparation.Id.ToString("D"), created.Headers.Location!.ToString());
    }
    [Theory]
    [InlineData(ErrorCodes.ValidationError, HttpStatusCode.BadRequest)]
    [InlineData(ErrorCodes.Conflict, HttpStatusCode.Conflict)]
    [InlineData(ErrorCodes.InvalidState, HttpStatusCode.Conflict)]
    public async Task MapsDomainFailuresToApiErrors(string code, HttpStatusCode status)
    {
        _client.DefaultRequestHeaders.Authorization = Bearer("Administrador");
        _service.FailureCode = code;
        using var response = await _client.PostAsJsonAsync(Path + "/preview", Calculation);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ApiError>())?.Code);
    }
    [Theory]
    [InlineData("stock", "stock.create")]
    [InlineData("intermediate", "intermedia.create")]
    public async Task CommercialRegistrationUsesModulePermissionAndAuthenticatedActor(string module, string permission)
    {
        var route = "/api/reference-materials/preparations/" + module + "/commercial";
        var request = new RegisterCommercialPreparationRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null);
        using (var anonymous = await _client.PostAsJsonAsync(route, request)) Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", "reference_materials.view");
        using (var viewer = await _client.PostAsJsonAsync(route, request)) Assert.Equal(HttpStatusCode.Forbidden, viewer.StatusCode);
        _client.DefaultRequestHeaders.Authorization = Bearer("Usuario", permission);
        using var options = await _client.GetAsync(route + "/options");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        using var registered = await _client.PostAsJsonAsync(route, request);
        Assert.Equal(HttpStatusCode.NotFound, registered.StatusCode); // fake result proves authorized dispatch
        Assert.Equal(AuthenticationApiFactory.UserId, _commercial.Actor);
        Assert.Equal(module == "stock" ? "Stock" : "Intermedia", _commercial.Kind);
    }
    private sealed class FakeCommercialService : ICommercialPreparationService
    {
        public int Actor { get; private set; }
        public string? Kind { get; private set; }
        public Task<CommercialPreparationOptions> OptionsAsync(string kind, string? search, CancellationToken ct) => Task.FromResult(new CommercialPreparationOptions([], [], [], []));
        public Task<OperationResult<CommercialPreparationDetail>> GetAsync(string kind, Guid id, CancellationToken ct) => Task.FromResult(OperationResult.Failure<CommercialPreparationDetail>(new(ErrorCodes.NotFound, "Prueba")));
        public Task<OperationResult<CommercialPreparationDetail>> RegisterAsync(string kind, RegisterCommercialPreparationRequest request, int actor, CancellationToken ct)
        { Actor = actor; Kind = kind; return GetAsync(kind, request.ExistingMaterialId!.Value, ct); }
    }
    public void Dispose() { _client.Dispose(); _factory.Dispose(); _baseFactory.Dispose(); }
    private static readonly StockCalculationRequest Calculation = new(Guid.NewGuid(), Guid.NewGuid(), 100, "mg/L", 1000, "mL");
    private AuthenticationHeaderValue Bearer(string role, params string[] permissions)
    {
        _baseFactory.SetIdentity(role, permissions);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, AuthenticationApiFactory.UserId.ToString(CultureInfo.InvariantCulture)),
            new(JwtAccessTokenService.SessionIdClaim, AuthenticationApiFactory.SessionId.ToString("D")),
            new(ClaimTypes.Role, role),
        };
        claims.AddRange(permissions.Select(permission => new Claim(JwtAccessTokenService.PermissionClaim, permission)));
        var token = new JwtSecurityToken("Lims.Api.Tests", "Lims.Api.Tests.Client", claims, expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(AuthenticationApiFactory.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }
    private sealed class FakeStockService : IStockService
    {
        public int ActorUserId { get; private set; }
        public StockCalculationRequest? LastPreview { get; private set; }
        public string? FailureCode { get; set; }
        public Exception? CreateException { get; set; }
        public Task<OperationResult<IReadOnlyList<SolventOption>>> SolventsAsync(string? search, CancellationToken cancellationToken) => Task.FromResult(OperationResult.Success<IReadOnlyList<SolventOption>>([]));
        public StockOptions GetOptions() => new(["mg/L"], ["mL"]);
        public Task<OperationResult<StockSourcePage>> SourcesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken) => Task.FromResult(OperationResult.Success(new StockSourcePage([], page, pageSize, 0)));
        public Task<OperationResult<StockCalculation>> PreviewAsync(StockCalculationRequest request, CancellationToken cancellationToken)
        {
            LastPreview = request;
            return Task.FromResult(FailureCode is { } code ? OperationResult.Failure<StockCalculation>(new(code, "Revise los datos.")) : OperationResult.Success(Result));
        }
        public Task<OperationResult<StockDetail>> CreateAsync(CreateStockRequest request, int actorUserId, CancellationToken cancellationToken)
        {
            if (CreateException is { } exception) throw exception;
            ActorUserId = actorUserId;
            return Task.FromResult(OperationResult.Success(new StockDetail(new StockSummary(request.RequestId, "STK-20261006-001", request.Name,
                "Estándar", "Lote", 100, 100, "mg/L", 1000, "mL", request.PreparationDate, "Test User", "Active"),
                new(Calculation.SourceMaterialId, "Estándar", null, null, "Lote", "Marca", "Ensayo", 100, 100, 100, "mg", new DateOnly(2027, 12, 31), "Laboratorio", Calculation.SourceVersion),
                Result, new(Guid.NewGuid(), 100, "mg", 100, 0, "Test User", DateTimeOffset.UtcNow), request.Notes, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Guid.NewGuid())));
        }
        public Task<OperationResult<StockPage>> ListAsync(string? search, int page, int pageSize, CancellationToken cancellationToken, PreparationListFilter? filter = null) => Task.FromResult(OperationResult.Success(new StockPage([], page, pageSize, 0)));
        public Task<OperationResult<StockDetail>> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(OperationResult.Failure<StockDetail>(new(ErrorCodes.NotFound, "No existe.")));
        private static readonly StockCalculation Result = new(100, 100, "mg", 100, 0, 0, true, 100, 100, 100, "mg/L", 1000, "mL", StockCalculator.MassFormula);
    }
}
