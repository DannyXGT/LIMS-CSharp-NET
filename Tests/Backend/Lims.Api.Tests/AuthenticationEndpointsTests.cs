using System.IdentityModel.Tokens.Jwt;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Lims.Api.Authentication;
using Lims.Contracts.Authentication;
using Lims.Contracts.Errors;
using Lims.Contracts.ReferenceMaterials;
using Lims.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Lims.Application.Authentication;
using Lims.Application.Common;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;

namespace Lims.Api.Tests;

public sealed class AuthenticationEndpointsTests : IClassFixture<AuthenticationApiFactory>
{
    private readonly AuthenticationApiFactory _factory;
    private readonly HttpClient _client;

    public AuthenticationEndpointsTests(AuthenticationApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new() { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task LiveHealthReturnsHealthyWithoutDatabaseDependency()
    {
        using var response = await _client.GetAsync(new Uri("/health/live", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Correlation-ID"));
    }

    [Fact]
    public async Task MeWithoutBearerTokenReturnsStableUnauthorizedError()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Add("X-Correlation-ID", "test-correlation-401");

        using var response = await _client.SendAsync(request);
        var error = await response.Content.ReadFromJsonAsync<ApiError>();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.InvalidSession, error.Code);
        Assert.Equal("test-correlation-401", error.CorrelationId);
    }

    [Fact]
    public async Task LoginSuccessReturnsProfileAndTokens()
    {
        using var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("valid.user", "correct-password", "tests"));
        var authentication = await response.Content.ReadFromJsonAsync<AuthenticationResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(authentication);
        Assert.Equal(AuthenticationApiFactory.UserId, authentication.Profile.Id);
        Assert.Equal("Administrador", authentication.Profile.Role);
        Assert.False(string.IsNullOrWhiteSpace(authentication.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(authentication.RefreshToken));
    }

    [Fact]
    public async Task InvalidLoginReturnsGenericCredentialError()
    {
        using var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("missing.user", "wrong-password", "tests"));
        var error = await response.Content.ReadFromJsonAsync<ApiError>();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.InvalidCredentials, error.Code);
        Assert.DoesNotContain("missing.user", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IdentifierCooldownReturnsTooManyRequestsAfterRepeatedFailures()
    {
        const string identifier = "rate-limited.user";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await _client.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest(identifier, "wrong-password", "tests"));
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var limited = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(identifier, "wrong-password", "tests"));
        var error = await limited.Content.ReadFromJsonAsync<ApiError>();

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.RateLimitExceeded, error.Code);
    }

    [Fact]
    public async Task MeWithActiveServerSessionReturnsAuthoritativeProfile()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateAccessToken());

        using var response = await _client.SendAsync(request);
        var profile = await response.Content.ReadFromJsonAsync<UserProfile>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(profile);
        Assert.Equal(AuthenticationApiFactory.UserId, profile.Id);
        Assert.Contains("users.manage", profile.Permissions);
    }

    [Fact]
    public async Task AuthorizationPoliciesKeepRoleDepartmentAndPermissionSeparate()
    {
        using var scope = _factory.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "Administrador"),
            new Claim("department", "Laboratorio Químico"),
            new Claim(JwtAccessTokenService.PermissionClaim, "users.manage"),
        ], "tests"));

        Assert.True((await authorization.AuthorizeAsync(principal, null, LimsPolicies.RequireAdministrator)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(principal, null, LimsPolicies.ChemicalDepartment)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(principal, null, LimsPolicies.UsersManage)).Succeeded);

        var ordinaryUser = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Usuario")],
            "tests"));
        Assert.False((await authorization.AuthorizeAsync(
            ordinaryUser,
            null,
            LimsPolicies.RequireAdministrator)).Succeeded);
    }

    [Fact]
    public async Task ReferenceMaterialsListAllowsAdministratorOrExplicitModulePermission()
    {
        using var forbiddenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/reference-materials");
        forbiddenRequest.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Usuario"));
        using var forbidden = await _client.SendAsync(forbiddenRequest);

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/reference-materials");
        allowedRequest.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.View));
        using var allowed = await _client.SendAsync(allowedRequest);
        var page = await allowed.Content.ReadFromJsonAsync<ReferenceMaterialPage>();

        using var administratorRequest = new HttpRequestMessage(HttpMethod.Get, "/api/reference-materials");
        administratorRequest.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Administrador"));
        using var administrator = await _client.SendAsync(administratorRequest);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, administrator.StatusCode);
        Assert.NotNull(page);
        Assert.Empty(page.Items);
    }

    [Theory]
    [InlineData("methods", "APEOs")]
    [InlineData("units", "Gramo")]
    [InlineData("locations", "Laboratorio")]
    public async Task ReferenceMaterialCatalogEndpointsReturnActiveOptions(string catalog, string expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/reference-materials/{catalog}");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.View));

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReferenceMaterialCreateAcceptsNaphtholExampleWithExpectedContract()
    {
        var payload = new CreateReferenceMaterialRequest(
            "Naphthol AS",
            "92-77-3",
            "DRE-C15431000",
            13,
            98.09m,
            "H1622997",
            "Dr. Ehrenstorfer",
            new DateOnly(2026, 10, 1),
            new DateOnly(2029, 5, 6),
            100m,
            3,
            1,
            "T ambiente",
            1, Manufacturer: "Fabricante Álvarez", CertifyingBody: "Ente de certificación", AccreditationNumber: "LAB/17034-123");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/reference-materials")
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.Create));

        using var response = await _client.SendAsync(request);
        var responseBody = await response.Content.ReadFromJsonAsync<ReferenceMaterialDetail>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/reference-materials/bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", response.Headers.Location?.ToString());
        Assert.Equal(payload, _factory.LastCreateRequest);
        Assert.Equal(payload.Manufacturer, responseBody?.Manufacturer);
        Assert.Equal(payload.CertifyingBody, responseBody?.CertifyingBody);
        Assert.Equal(payload.AccreditationNumber, responseBody?.AccreditationNumber);
        Assert.Equal("Naphthol AS", responseBody?.Name);
        Assert.Equal(98.09m, responseBody?.PurityPercent);
        Assert.Equal("mg", responseBody?.Unit);
        Assert.Equal("Danny Jimenez", responseBody?.CreatedByName);
        Assert.Equal("Danny Jimenez", responseBody?.UpdatedByName);
        Assert.Equal(AuthenticationApiFactory.UserId, responseBody?.CreatedByUserId);
    }

    [Fact]
    public async Task ReferenceMaterialReplacementRequiresCreateAndArchivePermissions()
    {
        var id = Guid.NewGuid();
        var payload = new ReplaceReferenceMaterialRequest(
            new CreateReferenceMaterialRequest(
                "Etanol CRM",
                "64-17-5",
                "CAT-001",
                1,
                99.5m,
                "LOT-2",
                "Proveedor",
                new DateOnly(2026, 9, 30),
                new DateOnly(2027, 9, 30),
                5m,
                2,
                1,
                "2–8 °C",
                1),
            "Nuevo lote",
            Guid.NewGuid());

        using var partialRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/reference-materials/{id:D}/replacement")
        {
            Content = JsonContent.Create(payload),
        };
        partialRequest.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.Create));
        using var partial = await _client.SendAsync(partialRequest);

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/reference-materials/{id:D}/replacement")
        {
            Content = JsonContent.Create(payload),
        };
        allowedRequest.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateAccessTokenForRole(
                "Usuario",
                ReferenceMaterialPermissions.Create,
                ReferenceMaterialPermissions.Archive));
        using var allowed = await _client.SendAsync(allowedRequest);

        Assert.Equal(HttpStatusCode.Forbidden, partial.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, allowed.StatusCode);
    }

    [Theory]
    [InlineData(MaterialPresentations.Solution)]
    [InlineData(MaterialPresentations.Mix)]
    public async Task CommercialRegistrationUsesExistingCreatePermissionAndPreservesCertificateContract(string presentation)
    {
        var payload = new CreateReferenceMaterialRequest("Frasco comercial de prueba", null, "TEST", 1, null,
            "LOT-TEST", "Marca de prueba", new(2026, 1, 1), new(2027, 1, 1), 10, 1, 1, "Ambiente", 1,
            presentation, new("CERT-TEST", "Acetonitrilo", null, 50, "µg/mL", null, null, null,
                [new(Guid.NewGuid(), "Analito A", null, 49.9m, "µg/mL", 0.2m)]));
        using var denied = new HttpRequestMessage(HttpMethod.Post, "/api/reference-materials") { Content = JsonContent.Create(payload) };
        denied.Headers.Authorization = new("Bearer", CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.View));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(denied)).StatusCode);
        using var allowed = new HttpRequestMessage(HttpMethod.Post, "/api/reference-materials") { Content = JsonContent.Create(payload) };
        allowed.Headers.Authorization = new("Bearer", CreateAccessTokenForRole("Usuario", ReferenceMaterialPermissions.Create));
        Assert.Equal(HttpStatusCode.Created, (await _client.SendAsync(allowed)).StatusCode);
        Assert.Equal(presentation, _factory.LastCreateRequest!.Presentation);
        Assert.Null(_factory.LastCreateRequest.PurityPercent);
        Assert.Equal(payload.Commercial!.Components, _factory.LastCreateRequest.Commercial!.Components);
    }

    [Theory]
    [InlineData("https://localhost", true)]
    [InlineData("http://10.226.248.191:8080", false)]
    public async Task BrowserLoginKeepsTheExistingAccountButOnlyReturnsRefreshSecretInHttpOnlyCookie(string origin, bool secure)
    {
        using var client = _factory.CreateClient(new() { BaseAddress = new Uri(origin), HandleCookies = false });
        using var request = BrowserRequest("/api/auth/login", origin, Guid.NewGuid(), new LoginRequest("valid.user", "correct-password", "browser-test"));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.TryGetProperty("refreshToken", out _));
        Assert.Equal(AuthenticationApiFactory.UserId, body.RootElement.GetProperty("profile").GetProperty("id").GetInt32());
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(secure, cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData("https://foreign.invalid", "12345678-1234-4234-8234-123456789012", "same-origin")]
    [InlineData("null", "12345678-1234-4234-8234-123456789012", "same-origin")]
    [InlineData("https://localhost", "invalid-tab", "same-origin")]
    [InlineData("https://localhost", "12345678-1234-4234-8234-123456789012", "cross-site")]
    public async Task BrowserSessionRejectsCrossOriginAndInvalidTabRequests(string requestOrigin, string tab, string site)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://localhost/api/auth/login") { Content = JsonContent.Create(new LoginRequest("valid.user", "correct-password")) };
        request.Headers.Add("X-Lims-Web-Session", tab); request.Headers.Add("Origin", requestOrigin); request.Headers.Add("Sec-Fetch-Site", site);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode); Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task BrowserRefreshUsesOnlyItsOwnTabCookieAndRotatesThroughTheExistingAuthenticationService()
    {
        var authentication = new CookieRefreshService();
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAuthenticationService>(); services.AddSingleton<IAuthenticationService>(authentication);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        var tab = Guid.NewGuid();
        using var request = BrowserRequest("/api/auth/refresh", "https://localhost", tab, new RefreshRequest("body-must-not-be-used"));
        request.Headers.Add("Cookie", "lims.programming." + tab.ToString("N") + "=test-cookie-secret");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.Equal("test-cookie-secret", authentication.LastRefresh);
        Assert.Contains("=rotated-test-secret", Assert.Single(response.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
        Assert.DoesNotContain("rotated-test-secret", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var otherTab = BrowserRequest("/api/auth/refresh", "https://localhost", Guid.NewGuid(), new RefreshRequest("test-cookie-secret"));
        otherTab.Headers.Add("Cookie", "lims.programming." + tab.ToString("N") + "=test-cookie-secret");
        using var rejected = await client.SendAsync(otherTab);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode); Assert.Equal(string.Empty, authentication.LastRefresh);
        Assert.Contains("1970", Assert.Single(rejected.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowserLogoutUsesTheExistingServerSessionAndClearsItsCookie()
    {
        using var request = BrowserRequest("/api/auth/logout", "https://localhost", Guid.NewGuid(), new { });
        request.Headers.Authorization = new("Bearer", CreateAccessToken());
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("1970", Assert.Single(response.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);
    }

    private static HttpRequestMessage BrowserRequest(string path, string origin, Guid tab, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, origin + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Origin", origin); request.Headers.Add("X-Lims-Web-Session", tab.ToString("D"));
        return request;
    }
    private sealed class CookieRefreshService : IAuthenticationService
    {
        public string? LastRefresh { get; private set; }
        public Task<OperationResult<AuthenticationResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken)
        {
            LastRefresh = request.RefreshToken;
            return Task.FromResult(request.RefreshToken == "test-cookie-secret"
                ? OperationResult.Success(new AuthenticationResponse("test-access", DateTimeOffset.UtcNow.AddMinutes(10), "rotated-test-secret", DateTimeOffset.UtcNow.AddHours(12), new(42, "Cookie test", "test@example.invalid", "Administrador", null, [])))
                : OperationResult.Failure<AuthenticationResponse>(new OperationError(ErrorCodes.InvalidSession, "Sesión finalizada.")));
        }
        public Task<OperationResult<AuthenticationResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<OperationResult<LogoutResponse>> LogoutAsync(Guid sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<OperationResult<UserProfile>> GetCurrentUserAsync(Guid sessionId, int userId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private string CreateAccessToken(params string[] permissions)
        => CreateAccessTokenForRole("Administrador", permissions);

    private string CreateAccessTokenForRole(string role, params string[] permissions)
    {
        _factory.SetIdentity(role, permissions);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(AuthenticationApiFactory.SigningKey));
        var claims = new List<Claim>
        {
            new(
                JwtRegisteredClaimNames.Sub,
                AuthenticationApiFactory.UserId.ToString(CultureInfo.InvariantCulture)),
            new(JwtAccessTokenService.SessionIdClaim, AuthenticationApiFactory.SessionId.ToString("D")),
            new(ClaimTypes.Name, "Test User"),
            new(ClaimTypes.Role, role),
        };
        claims.AddRange(permissions.Select(permission =>
            new Claim(JwtAccessTokenService.PermissionClaim, permission)));
        var token = new JwtSecurityToken(
            "Lims.Api.Tests",
            "Lims.Api.Tests.Client",
            claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
