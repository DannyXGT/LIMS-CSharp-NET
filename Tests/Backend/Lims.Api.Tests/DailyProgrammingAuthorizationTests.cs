using System.Net;
using System.Net.Http.Json;
using Lims.Contracts.DailyProgramming;

namespace Lims.Api.Tests;

public sealed partial class PlanningAuthorizationTests
{
    [Theory]
    [InlineData("")][InlineData("/events?day=2026-12-15")][InlineData("/rules")]
    [InlineData("/preview?day=2026-12-15")][InlineData("/users")][InlineData("/legacy-assignments")][InlineData("/assignment-tests")][InlineData("/user-rules")]
    public async Task DailyProgrammingReadsRequireExistingLimsSession(string suffix) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/planning/daily" + suffix)).StatusCode);
    [Theory]
    [InlineData("/marks", "POST")][InlineData("/publish", "POST")][InlineData("/rules", "PUT")]
    [InlineData("/items/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/comments", "POST")]
    public async Task DailyProgrammingViewCannotWriteEvenWithForgedAdministratorToken(string suffix, string method)
    {
        _factory.SetIdentity("Analista", DailyProgrammingPermissions.View);
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        _client.DefaultRequestHeaders.Authorization = Token();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/planning/daily" + suffix) { Content = JsonContent.Create(new { }) };
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }
    [Theory]
    [InlineData("/rules")][InlineData("/preview?day=2026-12-15")][InlineData("/users")][InlineData("/legacy-assignments")]
    public async Task DailyProgrammingSupervisionCannotManageAssignments(string suffix)
    {
        _factory.SetIdentity("Analista", DailyProgrammingPermissions.View, DailyProgrammingPermissions.Supervise);
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        _client.DefaultRequestHeaders.Authorization = Token();
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/planning/daily" + suffix)).StatusCode);
    }
    [Theory]
    [InlineData("/rules", "GET")][InlineData("/users", "GET")][InlineData("/assignment-tests", "GET")]
    [InlineData("/legacy-assignments", "GET")][InlineData("/rules", "PUT")][InlineData("/user-rules", "GET")][InlineData("/user-rules", "PUT")]
    public async Task DailyProgrammingAssignmentAdministrationRequiresActualAdministratorRole(string suffix, string method)
    {
        _factory.SetIdentity("Analista", [.. DailyProgrammingPermissions.All]);
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        _client.DefaultRequestHeaders.Authorization = Token();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/planning/daily" + suffix);
        if (method == "PUT") request.Content = JsonContent.Create(new { });
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Administración")]
    [InlineData("Laboratorio Analítico")]
    [InlineData("Laboratorio Químico")]
    [InlineData("Laboratorio Físico Externo")]
    public async Task DailyProgrammingAndPhysicalRejectOtherDepartmentsEvenWithAllPermissionsAndOldPhysicalJwt(string? department)
    {
        _factory.PermissionRepository.Current = new("Usuario", [.. DailyProgrammingPermissions.All, .. Lims.Contracts.Physical.PhysicalPermissions.All, Lims.Contracts.Planning.PlanningPermissions.View], true) { Department = department };
        _client.DefaultRequestHeaders.Authorization = Token("Laboratorio Físico");
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/planning/daily?Day=2026-12-15")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/physical/templates")).StatusCode);
        using var write = new HttpRequestMessage(HttpMethod.Post, "/api/planning/daily/marks") { Content = JsonContent.Create(new { }) };
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(write)).StatusCode);
        var workspaces = (await _client.GetFromJsonAsync<Lims.Contracts.Planning.WorkspaceAccess>("/api/workspaces"))!;
        Assert.DoesNotContain(workspaces.Permissions, Lims.Contracts.Physical.PhysicalDepartmentAccess.IsScopedPermission);
        Assert.Contains(Lims.Contracts.Planning.PlanningPermissions.View, workspaces.Permissions);
    }

    [Theory]
    [InlineData("Laboratorio Físico")]
    [InlineData(" Laboratorio Fisico ")]
    public async Task PhysicalPermissionUsesCurrentDepartmentAndLosesAccessWhenDepartmentChanges(string department)
    {
        _factory.PermissionRepository.Current = new("Usuario", [Lims.Contracts.Physical.PhysicalPermissions.View], true) { Department = department };
        _client.DefaultRequestHeaders.Authorization = Token("Laboratorio Químico");
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/physical/templates")).StatusCode);
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current with { Department = "Laboratorio Químico" };
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/physical/templates")).StatusCode);
    }

    [Fact]
    public async Task AdministratorKeepsPhysicalAccessOutsideThePhysicalDepartment()
    {
        _factory.PermissionRepository.Current = new("Administrador", [], true) { Department = "Administración" };
        _client.DefaultRequestHeaders.Authorization = Token();
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/physical/templates")).StatusCode);
    }
}
