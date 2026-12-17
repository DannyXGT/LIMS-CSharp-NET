using System.Net;
using System.Net.Http.Json;
using Lims.Contracts.Physical;
using Lims.Contracts.Planning;

namespace Lims.Api.Tests;

public sealed partial class PlanningAuthorizationTests
{
    [Fact]public async Task PhysicalTemplatesExposeFourSuppliedMethodsWithoutServerPaths()
    {
        _factory.SetIdentity("Analista",PhysicalPermissions.View);_client.DefaultRequestHeaders.Authorization=Token();
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        var templates=await _client.GetFromJsonAsync<List<PhysicalTemplate>>("/api/physical/templates");Assert.NotNull(templates);Assert.Equal(4,templates.Count);
        Assert.Contains(templates,t=>t.Code=="ITS-F100"&&t.Revision=="08"&&t.Method=="AATCC TM08-2016e(2022)e");
        Assert.Contains(templates,t=>t.Code=="ITS-F116"&&t.Revision=="07"&&t.Method=="GB/T 3920-2024");
        Assert.All(templates,t=>{Assert.Empty(t.File);Assert.Null(t.PdfFile);Assert.Empty(t.Cells);Assert.Null(t.PdfPlacements);Assert.NotEmpty(t.Fields!);});
    }
    [Theory]
    [InlineData("worksheet?code=GUAT26000001")][InlineData("programming")][InlineData("templates")][InlineData("prints")][InlineData("status")]
    [InlineData("runs/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/specimens")]
    [InlineData("runs/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/forms")][InlineData("runs/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/stickers")]
    [InlineData("runs/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/history")][InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/reports")]
    [InlineData("reports/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/file")]
    public async Task PhysicalReadsRequireExistingAuthenticationAndSpecificViewPermission(string path)
    {
        Assert.Equal(HttpStatusCode.Unauthorized,(await _client.GetAsync("/api/physical/"+path)).StatusCode);
        _factory.SetIdentity("Analista",PlanningPermissions.View);_client.DefaultRequestHeaders.Authorization=Token();
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        Assert.Equal(HttpStatusCode.Forbidden,(await _client.GetAsync("/api/physical/"+path)).StatusCode);
    }
    [Theory]
    [InlineData("stickers","POST")][InlineData("prints","POST")][InlineData("forms","POST")][InlineData("routes","POST")]
    [InlineData("specimens","PUT")]
    [InlineData("runs/repeat","POST")][InlineData("runs/reopen","POST")]
    [InlineData("runs/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/prepare","POST")]
    [InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/results","PUT")]
    [InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/issue","POST")]
    [InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/print","POST")]
    [InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/void","POST")]
    [InlineData("forms/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/template","POST")]
    public async Task PhysicalViewCannotWriteOrCaptureOfficialResultsDespiteOldAdminToken(string path,string method)
    {
        _factory.SetIdentity("Analista",PhysicalPermissions.View);_client.DefaultRequestHeaders.Authorization=Token();
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        using var request=new HttpRequestMessage(new HttpMethod(method),"/api/physical/"+path){Content=JsonContent.Create(new{})};
        Assert.Equal(HttpStatusCode.Forbidden,(await _client.SendAsync(request)).StatusCode);
    }
    [Theory][InlineData("Stickers")][InlineData("Cut")][InlineData("Laundry")][InlineData("Forms")][InlineData("Prepare")][InlineData("Verify")]
    public async Task PhysicalScanChecksEachModePermissionBeforeDatabaseAccess(string mode)
    {
        _factory.SetIdentity("Analista",PhysicalPermissions.View);_client.DefaultRequestHeaders.Authorization=Token();
        _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
        var response=await _client.PostAsJsonAsync("/api/physical/scan",new PhysicalScan(Guid.NewGuid(),mode,"SYNTHETIC","SYNTHETIC-STATION"));
        Assert.Equal(HttpStatusCode.Forbidden,response.StatusCode);
    }
}
