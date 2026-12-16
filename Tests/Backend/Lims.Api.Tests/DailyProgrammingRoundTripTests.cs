using System.Net;
using System.Net.Http.Json;
using Lims.Contracts.DailyProgramming;
using Lims.Infrastructure.DailyProgramming;
using Lims.Infrastructure.Planning;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Lims.Api.Tests;

public sealed class DailyApiDatabaseFactAttribute : FactAttribute
{
    public DailyApiDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION")))
            Skip = "Requiere PostgreSQL CI local aislado: scripts/test-daily-programming.ps1.";
    }
}

public sealed partial class PlanningAuthorizationTests
{
    [DailyApiDatabaseFact]
    public async Task DailyProgrammingApiPublishesMarksAndQueriesTheSamePersistedRecordsWithExistingAuthentication()
    {
        var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LIMS_PLANNING_TEST_CONNECTION"));
        if (cs.Host != "127.0.0.1" || cs.Port != 55441 || cs.Database != "lims_planning_dev") throw new InvalidOperationException("Destino de pruebas rechazado.");
        cs.Database = "postgres"; var admin = cs.ConnectionString; var name = "lims_planning_ci_" + Guid.NewGuid().ToString("N");
        await using (var c = new NpgsqlConnection(admin)) { await c.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE " + name, c); await cmd.ExecuteNonQueryAsync(); }
        cs.Database = name;
        try
        {
            await using (var c = new NpgsqlConnection(cs.ConnectionString))
            {
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand("""
                    CREATE TABLE public.departamentos(id integer PRIMARY KEY,nombre text);
                    CREATE TABLE public.usuarios(id integer PRIMARY KEY,nombre text,id_departamento integer,activo boolean);
                    CREATE TABLE public.usuarios_permisos(id_usuario integer,permiso_key text);
                    INSERT INTO public.departamentos VALUES(1,'Laboratorio Físico'),(2,'Laboratorio Químico');
                    INSERT INTO public.usuarios VALUES(42,'Actor API sintético',1,true),(43,'Otro departamento',2,true),
                      (44,'Físico inactivo',1,false),(45,'Sin departamento',NULL,true);
                    """ + PlanningSchema.Sql + PlanningNotesSchema.Sql + PlanningControlsSchema.Sql + PlanningOfficialSchema.Sql + PlanningReviewSchema.Sql + PlanningIdentitySchema.Sql + DailyProgrammingSchema.Sql + """
                    INSERT INTO planning.actors VALUES(42,'Actor API sintético');
                    INSERT INTO planning.episodes(id,job,service,due_date,in_date) VALUES('aaaaaaaa-1111-4444-8888-aaaaaaaaaaaa','SYNTHETICDAILYAPI','Regular','2026-12-14','2026-12-14');
                    INSERT INTO planning.executions(id,episode_id,original_test,test_key,equivalence,laboratory,origin)
                    VALUES('bbbbbbbb-1111-4444-8888-bbbbbbbbbbbb','aaaaaaaa-1111-4444-8888-aaaaaaaaaaaa','CROCKING','CROCKING','CROCKING','Physical','Manual');
                    """, c);
                await cmd.ExecuteNonQueryAsync();
            }
            using (var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ProgrammingWeb:AllowedOrigins:0"] = "https://magenta-tarsier-d2b085.netlify.app" }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<PlanningDatabase>(); services.RemoveAll<PlanningIdentityDatabase>();
                    services.AddSingleton(new PlanningDatabase(cs.ConnectionString));
                    services.AddSingleton(new PlanningIdentityDatabase(cs.ConnectionString));
                });
            }))
            using (var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
            {
                _factory.SetIdentity("Administrador", [.. DailyProgrammingPermissions.All]); client.DefaultRequestHeaders.Authorization = Token();
                const string path = "/api/planning/daily";
                var candidates = (await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/users")).EnumerateArray().ToArray();
                Assert.Equal(42, Assert.Single(candidates).GetProperty("id").GetInt32());
                foreach (var target in new[] { 43, 44, 45 })
                {
                    var rejected = await client.PutAsJsonAsync(path + "/user-rules", new DailyUserRuleEdit(Guid.NewGuid(), null, 0, "CROCKING", target, true, "Intento sintético fuera del departamento"));
                    Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
                    Assert.Contains("Laboratorio Físico", await rejected.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                }
                var legacyRejected = await client.PutAsJsonAsync(path + "/rules", new DailyRuleEdit(Guid.NewGuid(), null, 0, "CROCKING", 43, "Group", true, "Intento por endpoint anterior"));
                Assert.Equal(HttpStatusCode.BadRequest, legacyRejected.StatusCode);
                var rule = await client.PutAsJsonAsync(path + "/user-rules", new DailyUserRuleEdit(Guid.NewGuid(), null, 0, "CROCKING", 42, true, "Asignación API sintética sin clasificación"));
                Assert.Equal(HttpStatusCode.OK, rule.StatusCode);
                Assert.DoesNotContain("category", await rule.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
                var binding = (await rule.Content.ReadFromJsonAsync<DailyUserRule>())!;
                var removedResponse = await client.PutAsJsonAsync(path + "/user-rules", new DailyUserRuleEdit(Guid.NewGuid(), binding.Id, binding.Version, binding.Test, binding.TechnicianId, false, "Retiro sintético por usuario"));
                Assert.Equal(HttpStatusCode.OK, removedResponse.StatusCode);
                var removed = (await removedResponse.Content.ReadFromJsonAsync<DailyUserRule>())!;
                var restoredResponse = await client.PutAsJsonAsync(path + "/user-rules", new DailyUserRuleEdit(Guid.NewGuid(), removed.Id, removed.Version, removed.Test, removed.TechnicianId, true, "Restauración sintética por usuario"));
                Assert.Equal(HttpStatusCode.OK, restoredResponse.StatusCode);
                Assert.Equal(binding.Id, (await restoredResponse.Content.ReadFromJsonAsync<DailyUserRule>())!.Id);
                Assert.Contains("CROCKING", (await client.GetFromJsonAsync<string[]>(path + "/assignment-tests"))!);
                // A read projects central pending work; no review/publication request is necessary.
                var query = path + "?Day=2026-12-15";
                var row = Assert.Single((await client.GetFromJsonAsync<DailyPage>(query))!.Items);
                var mark = new DailyMark(Guid.NewGuid(), [new(row.Id, row.Version)], "Complete");
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(path + "/marks", mark)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(path + "/marks", mark)).StatusCode);
                var completed = Assert.Single((await client.GetFromJsonAsync<DailyPage>(query))!.Items);
                Assert.True(completed.Prepared); Assert.True(completed.Completed); Assert.Equal(row.ExecutionId, completed.ExecutionId);
                var events = (await client.GetFromJsonAsync<DailyEvent[]>(path + $"/events?day=2026-12-15&itemId={row.Id}"))!;
                Assert.Single(events, e => e.Action == "Complete");
                _factory.SetIdentity("Usuario", DailyProgrammingPermissions.View);
                _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
                var readOnly = (await client.GetFromJsonAsync<DailyPage>(query))!;
                Assert.False(Assert.Single(readOnly.Items).CanMark); Assert.False(readOnly.CanManage); Assert.False(readOnly.CanSupervise);
                Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/marks", mark)).StatusCode);
                _factory.SetIdentity("Usuario", DailyProgrammingPermissions.View, DailyProgrammingPermissions.Mark);
                _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Laboratorio Físico" };
                Assert.True(Assert.Single((await client.GetFromJsonAsync<DailyPage>(query))!.Items).CanMark);
                // Administrators keep entry from Administration; assignment targets must still belong to Physical.
                _factory.SetIdentity("Administrador");
                _factory.PermissionRepository.Current = _factory.PermissionRepository.Current! with { Department = "Administración" };
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(query)).StatusCode);
                Assert.Single((await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/users")).EnumerateArray());
                using var preflight = new HttpRequestMessage(HttpMethod.Options, query);
                preflight.Headers.Add("Origin", "https://magenta-tarsier-d2b085.netlify.app");
                preflight.Headers.Add("Access-Control-Request-Method", "GET");
                preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
                var cors = await client.SendAsync(preflight);
                Assert.Equal("https://magenta-tarsier-d2b085.netlify.app", Assert.Single(cors.Headers.GetValues("Access-Control-Allow-Origin")));
                var portal = await client.GetAsync("/programacion/index.html");
                Assert.Equal(HttpStatusCode.OK, portal.StatusCode);
                Assert.Contains("Programación física", await portal.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                Assert.True(portal.Headers.Contains("Content-Security-Policy"));
            }
        }
        finally
        {
            await DropDailyApiFixture(admin, name);
        }
    }
    private static async Task DropDailyApiFixture(string admin, string name)
    {
        if (!name.StartsWith("lims_planning_ci_", StringComparison.Ordinal) || name.Length != 49) throw new InvalidOperationException("Nombre CI rechazado.");
        await using var c = new NpgsqlConnection(admin); await c.OpenAsync();
        await using var drop = new NpgsqlCommand("DROP DATABASE " + name + " WITH (FORCE)", c); await drop.ExecuteNonQueryAsync();
    }
}
