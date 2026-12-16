using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Lims.Application.Common;
using Lims.Application.Users;
using Lims.Contracts.Users;
using Lims.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Lims.Api.Tests;

public sealed class UserAdministrationEndpointsTests : IDisposable
{
    private readonly AuthenticationApiFactory _factory = new();
    private readonly WebApplicationFactory<Program> _web;
    private readonly FakeUsers _users = new();
    private readonly HttpClient _client;
    public UserAdministrationEndpointsTests()
    {
        _web = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<IUserAdministrationRepository>(); s.AddSingleton<IUserAdministrationRepository>(_users); }));
        _client = _web.CreateClient();
    }
    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/options")]
    [InlineData("GET", "/84")]
    [InlineData("GET", "/84/history")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/84")]
    [InlineData("POST", "/84/archive")]
    public async Task ServerRoleRejectsEveryEndpointDespiteForgedAdministratorJwt(string method, string suffix)
    {
        _factory.SetIdentity("Analista"); _client.DefaultRequestHeaders.Authorization = Token("Administrador");
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/administration/users" + suffix);
        if (method != "GET") request.Content = JsonContent.Create(new { });
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
        Assert.Equal(0, _users.Calls);
    }
    [Fact]
    public async Task UnauthenticatedRequestDoesNotReachRepository()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/administration/users")).StatusCode);
        Assert.Equal(0, _users.Calls);
    }
    [Fact]
    public async Task AdministratorUsesAuthenticatedActorForSaveArchiveAndHistory()
    {
        _factory.SetIdentity("Administrador"); _client.DefaultRequestHeaders.Authorization = Token("Analista");
        var request = new SaveUserRequest("Usuario", "user@intertek.com", 2, 1, true, ["report_list"], "Password123!");
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/administration/users", request)).StatusCode);
        Assert.Null(_users.LastId); Assert.Equal(AuthenticationApiFactory.UserId, _users.Actor);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync("/api/administration/users/84", request with { Version = "v1" })).StatusCode);
        Assert.Equal(84, _users.LastId);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/administration/users/84/archive", new ArchiveUserRequest("v1"))).StatusCode);
        Assert.Equal("v1", _users.Version);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/administration/users/84/history?page=2")).StatusCode);
        Assert.Equal(2, _users.Page); Assert.Equal(AuthenticationApiFactory.UserId, _users.Actor);
    }
    private static AuthenticationHeaderValue Token(string role)
    {
        Claim[] claims = [new(JwtRegisteredClaimNames.Sub, AuthenticationApiFactory.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.Role, role), new(JwtAccessTokenService.SessionIdClaim, AuthenticationApiFactory.SessionId.ToString())];
        return new("Bearer", new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("Lims.Api.Tests", "Lims.Api.Tests.Client", claims,
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(AuthenticationApiFactory.SigningKey)), SecurityAlgorithms.HmacSha256))));
    }
    private sealed class FakeUsers : IUserAdministrationRepository
    {
        public int Calls { get; private set; }
        public int Actor { get; private set; }
        public int? LastId { get; private set; }
        public string? Version { get; private set; }
        public int Page { get; private set; }
        private Task<OperationResult<T>> Ok<T>(int actor, T value) { Calls++; Actor = actor; return Task.FromResult(OperationResult.Success(value)); }
        private static ManagedUser User => new(84, "Usuario", "user@intertek.com", 2, "Analista", 1, "Laboratorio", true, DateTime.MinValue, ["report_list"], "v1");
        public Task<OperationResult<UserAdministrationOptions>> OptionsAsync(int actor, CancellationToken ct) => Ok(actor, new UserAdministrationOptions([], [], UserModuleCatalog.All));
        public Task<OperationResult<ManagedUserPage>> ListAsync(int actor, string? search, string? status, int page, CancellationToken ct) => Ok(actor, new ManagedUserPage([User], page, 1));
        public Task<OperationResult<ManagedUser>> GetAsync(int actor, int id, CancellationToken ct) => Ok(actor, User);
        public Task<OperationResult<ManagedUser>> SaveAsync(int actor, int? id, SaveUserRequest request, CancellationToken ct) { LastId = id; return Ok(actor, User); }
        public Task<OperationResult<ManagedUser>> ArchiveAsync(int actor, int id, string version, CancellationToken ct) { Version = version; return Ok(actor, User with { IsActive = false }); }
        public Task<OperationResult<UserAdministrationHistoryPage>> HistoryAsync(int actor, int id, int page, CancellationToken ct) { Page = page; return Ok(actor, new UserAdministrationHistoryPage([], page, 0)); }
    }
    public void Dispose() { _client.Dispose(); _web.Dispose(); _factory.Dispose(); }
}
