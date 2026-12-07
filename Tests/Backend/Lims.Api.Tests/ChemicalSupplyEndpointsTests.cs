using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Lims.Application.ChemicalSupplies;
using Lims.Application.Common;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Errors;
using Lims.Contracts.Permissions;
using Lims.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Lims.Api.Tests;

public sealed class ChemicalSupplyEndpointsTests : IDisposable
{
    private const string Path = "/api/chemical-supplies";
    private readonly AuthenticationApiFactory _base = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly FakeService _service = new();
    private readonly HttpClient _client;
    private static readonly ChemicalSupplyData Data = new("Método", "Reactivo", "67-56-1", "Marca", "P01", "L01", "HPLC", "99%", new(2026, 12, 1), null, null, null, 100, 100, "mL", null, null, "Disponible", "Responsable", null, ChemicalSupplyLaboratories.Chemical);
    public ChemicalSupplyEndpointsTests()
    {
        _factory = _base.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        { services.RemoveAll<IChemicalSupplyService>(); services.AddSingleton<IChemicalSupplyService>(_service); }));
        _client = _factory.CreateClient();
    }
    [Fact]
    public async Task AnonymousCannotListOrCreate()
    {
        using var list = await _client.GetAsync(Path); using var create = await _client.PostAsJsonAsync(Path, new SaveChemicalSupplyRequest(Guid.NewGuid(), Guid.Empty, Data));
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode); Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
        Assert.Equal(0, _service.Calls);
    }
    [Fact]
    public async Task StandardsPermissionsDoNotGrantChemicalSuppliesAccess()
    {
        Authenticate("Usuario", "reference_materials.view", "reference_materials.create", "reference_materials.edit");
        using var list = await _client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode); Assert.Equal(0, _service.Calls);
    }
    [Fact]
    public async Task ViewerCanReadDetailHistoryAndFiltersButCannotMutate()
    {
        Authenticate("Usuario", PermissionCatalog.ChemicalSuppliesView);
        using var list = await _client.GetAsync(Path + "?search=metanol&status=Cuarentena&includeDeleted=true&page=3&pageSize=10&method=ICP&location=Bodega&expiry=soon&sort=expiry&laboratory=Inorganic%20Analytical");
        using var detail = await _client.GetAsync(Path + "/" + _service.Id);
        using var history = await _client.GetAsync(Path + "/" + _service.Id + "/history");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode); Assert.Equal(HttpStatusCode.OK, detail.StatusCode); Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.Equal(("metanol", "Cuarentena", true, 3, 10), _service.Filter);
        Assert.Equal(new ChemicalSupplyFilter("ICP", "Bodega", "soon", "expiry", ChemicalSupplyLaboratories.InorganicAnalytical), _service.DetailFilter);
        using var create = await _client.PostAsJsonAsync(Path, new SaveChemicalSupplyRequest(Guid.NewGuid(), Guid.Empty, Data));
        using var update = await _client.PutAsJsonAsync(Path + "/" + _service.Id, new SaveChemicalSupplyRequest(_service.Id, Guid.NewGuid(), Data, "Cambio"));
        using var delete = await _client.PostAsJsonAsync(Path + "/" + _service.Id + "/delete", new DeleteChemicalSupplyRequest(Guid.NewGuid(), "Duplicado"));
        using var replace = await _client.PostAsJsonAsync(Path + "/" + _service.Id + "/replace", new ReplaceChemicalSupplyRequest(Guid.NewGuid(), Guid.NewGuid(), Data, "Nuevo lote"));
        Assert.All(new[] { create, update, delete, replace }, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        Assert.Equal(3, _service.Calls);
    }
    [Theory]
    [InlineData("create", PermissionCatalog.ChemicalSuppliesCreate)]
    [InlineData("edit", PermissionCatalog.ChemicalSuppliesEdit)]
    [InlineData("delete", PermissionCatalog.ChemicalSuppliesDelete)]
    [InlineData("replace", PermissionCatalog.ChemicalSuppliesReplace)]
    public async Task EachMutationUsesItsOwnPermissionAndAuthenticatedActor(string action, string permission)
    {
        Authenticate("Usuario", permission);
        using var response = await Mutate(action);
        Assert.Equal(action is "create" or "replace" ? HttpStatusCode.Created : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AuthenticationApiFactory.UserId, _service.Actor); Assert.Equal(1, _service.Calls);
    }
    [Fact]
    public async Task AdministratorHasAccessAndConcurrencyConflictsKeepTheirStatus()
    {
        Authenticate("Administrador"); using var response = await Mutate("create"); Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        _service.Fail = true; using var failed = await Mutate("edit"); Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        Assert.Equal(ErrorCodes.Conflict, (await failed.Content.ReadFromJsonAsync<ApiError>())!.Code);
    }
    private Task<HttpResponseMessage> Mutate(string action) => action switch
    {
        "create" => _client.PostAsJsonAsync(Path, new SaveChemicalSupplyRequest(_service.Id, Guid.Empty, Data)),
        "edit" => _client.PutAsJsonAsync(Path + "/" + _service.Id, new SaveChemicalSupplyRequest(_service.Id, Guid.NewGuid(), Data, "Corrección")),
        "delete" => _client.PostAsJsonAsync(Path + "/" + _service.Id + "/delete", new DeleteChemicalSupplyRequest(Guid.NewGuid(), "Duplicado")),
        _ => _client.PostAsJsonAsync(Path + "/" + _service.Id + "/replace", new ReplaceChemicalSupplyRequest(Guid.NewGuid(), Guid.NewGuid(), Data, "Nuevo lote")),
    };
    private void Authenticate(string role, params string[] permissions)
    {
        _base.SetIdentity(role, permissions);
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, AuthenticationApiFactory.UserId.ToString(CultureInfo.InvariantCulture)), new(JwtAccessTokenService.SessionIdClaim, AuthenticationApiFactory.SessionId.ToString("D")), new(ClaimTypes.Role, role) };
        claims.AddRange(permissions.Select(p => new Claim(JwtAccessTokenService.PermissionClaim, p)));
        var token = new JwtSecurityToken("Lims.Api.Tests", "Lims.Api.Tests.Client", claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(AuthenticationApiFactory.SigningKey)), SecurityAlgorithms.HmacSha256));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }
    public void Dispose() { _client.Dispose(); _factory.Dispose(); _base.Dispose(); }
    private sealed class FakeService : IChemicalSupplyService
    {
        public Guid Id { get; } = Guid.NewGuid();
        public int Actor { get; private set; }
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public (string?, string?, bool, int, int) Filter { get; private set; }
        public ChemicalSupplyFilter? DetailFilter { get; private set; }
        public Task<ChemicalSupplyPage> ListAsync(string? search, string? status, bool includeDeleted, int page, int pageSize, CancellationToken ct, ChemicalSupplyFilter? filter = null)
        { Calls++; Filter = (search, status, includeDeleted, page, pageSize); DetailFilter = filter; return Task.FromResult(new ChemicalSupplyPage([], page, pageSize, 0)); }
        public Task<OperationResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct) => Result(0);
        public Task<OperationResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct)
        { Calls++; return Task.FromResult(OperationResult.Success<IReadOnlyList<ChemicalSupplyHistory>>([])); }
        public Task<OperationResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, int actor, CancellationToken ct) => Result(actor);
        public Task<OperationResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, int actor, CancellationToken ct) => Result(actor);
        public Task<OperationResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, int actor, CancellationToken ct) => Result(actor);
        public Task<OperationResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, int actor, CancellationToken ct) => Result(actor);
        private Task<OperationResult<ChemicalSupply>> Result(int actor)
        { Calls++; Actor = actor; return Task.FromResult(Fail ? OperationResult.Failure<ChemicalSupply>(new(ErrorCodes.Conflict, "Actualice la tabla.")) : OperationResult.Success(new ChemicalSupply(Id, Guid.NewGuid(), Data, Data.Status, null, false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow))); }
    }
}
