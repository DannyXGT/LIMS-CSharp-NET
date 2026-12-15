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
        _client.DefaultRequestHeaders.Authorization = Token();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/planning/daily" + suffix) { Content = JsonContent.Create(new { }) };
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }
    [Theory]
    [InlineData("/rules")][InlineData("/preview?day=2026-12-15")][InlineData("/users")][InlineData("/legacy-assignments")]
    public async Task DailyProgrammingSupervisionCannotManageAssignments(string suffix)
    {
        _factory.SetIdentity("Analista", DailyProgrammingPermissions.View, DailyProgrammingPermissions.Supervise);
        _client.DefaultRequestHeaders.Authorization = Token();
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/planning/daily" + suffix)).StatusCode);
    }
    [Theory]
    [InlineData("/rules", "GET")][InlineData("/users", "GET")][InlineData("/assignment-tests", "GET")]
    [InlineData("/legacy-assignments", "GET")][InlineData("/rules", "PUT")][InlineData("/user-rules", "GET")][InlineData("/user-rules", "PUT")]
    public async Task DailyProgrammingAssignmentAdministrationRequiresActualAdministratorRole(string suffix, string method)
    {
        _factory.SetIdentity("Analista", [.. DailyProgrammingPermissions.All]);
        _client.DefaultRequestHeaders.Authorization = Token();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/planning/daily" + suffix);
        if (method == "PUT") request.Content = JsonContent.Create(new { });
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }
}
