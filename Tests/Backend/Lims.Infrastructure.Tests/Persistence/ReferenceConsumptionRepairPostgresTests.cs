using System.Text.Json;
using Lims.Application.ReferencePreparations;
using Lims.Infrastructure.Persistence;
using Lims.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class ReferenceConsumptionRepairPostgresTests
{
    [StockPostgresFact]
    public async Task StandaloneRepairAndMigrationUseIdenticalSqlAndPreserveAllStoredRowsOnRepeatedApplication()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        var result = await new StockService(new StockRepository(db), TimeProvider.System).CreateAsync(fixture.Request(50), 42, default);
        Assert.True(result.IsSuccess, result.Error?.Message);
        var before = await SnapshotAsync(db);
        var sql = await ScriptAsync("repair-reference-consumption.sql");
        var operation = Assert.Single(new RepairReferenceConsumptionValidation().UpOperations.OfType<SqlOperation>());
        Assert.Equal(sql.Replace("\r\n", "\n", StringComparison.Ordinal).Trim()["BEGIN;\n".Length..^"\nCOMMIT;".Length], operation.Sql);
        var trigger = await db.Database.SqlQueryRaw<long>("SELECT oid::bigint AS \"Value\" FROM pg_trigger WHERE tgrelid = 'reference_material_movements'::regclass AND tgname = 'ck_reference_consumption_link'").SingleAsync();
        await db.Database.ExecuteSqlRawAsync(await ScriptAsync("preflight-reference-consumption.sql"));
        await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Equal(before, await SnapshotAsync(db));
        Assert.Equal(trigger, await db.Database.SqlQueryRaw<long>("SELECT oid::bigint AS \"Value\" FROM pg_trigger WHERE tgrelid = 'reference_material_movements'::regclass AND tgname = 'ck_reference_consumption_link'").SingleAsync());
        Assert.False(await db.Database.SqlQueryRaw<bool>("SELECT to_regclass('\"__EFMigrationsHistory\"') IS NOT NULL AS \"Value\"").SingleAsync());
        Assert.Contains("20261223100000_RepairReferenceConsumptionValidation", db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task MissingOrDisabledTriggerFailsClosedWithoutChangingTheExistingValidator()
    {
        foreach (var missing in new[] { false, true })
        {
            await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
            await using var db = fixture.Context();
            await db.Database.OpenConnectionAsync();
            var before = await db.Database.SqlQueryRaw<string>("SELECT pg_get_functiondef('check_reference_consumption()'::regprocedure) AS \"Value\"").SingleAsync();
            await db.Database.ExecuteSqlRawAsync(missing
                ? "DROP TRIGGER ck_reference_consumption_link ON reference_material_movements"
                : "ALTER TABLE reference_material_movements DISABLE TRIGGER ck_reference_consumption_link");
            var sql = await ScriptAsync("repair-reference-consumption.sql");
            var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal("55000", exception.SqlState);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            Assert.Equal(before, await db.Database.SqlQueryRaw<string>("SELECT pg_get_functiondef('check_reference_consumption()'::regprocedure) AS \"Value\"").SingleAsync());
        }
    }

    [StockPostgresFact]
    public async Task MissingMeasuredVolumePrerequisiteRollsBackWithoutChangingTheValidator()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        await db.Database.OpenConnectionAsync();
        var before = await db.Database.SqlQueryRaw<string>("SELECT pg_get_functiondef('check_reference_consumption()'::regprocedure) AS \"Value\"").SingleAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE reference_preparations RENAME COLUMN source_volume_taken TO hidden_source_volume_taken");
        var sql = await ScriptAsync("repair-reference-consumption.sql");
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Equal("55000", exception.SqlState);
        await db.Database.ExecuteSqlRawAsync("ROLLBACK");
        Assert.Equal(before, await db.Database.SqlQueryRaw<string>("SELECT pg_get_functiondef('check_reference_consumption()'::regprocedure) AS \"Value\"").SingleAsync());
    }

    private static Task<string> ScriptAsync(string name) => File.ReadAllTextAsync(Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../../artifacts/sql", name)));

    private static async Task<string> SnapshotAsync(LimsDbContext db)
    {
        var materials = await db.ReferenceMaterials.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.AvailableQuantity, item.Version, item.UpdatedAt }).ToArrayAsync();
        var preparations = await db.ReferencePreparations.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.AvailableVolume, item.Version, item.ResultsJson, item.RequestFingerprint }).ToArrayAsync();
        var movements = await db.ReferenceMaterialMovements.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.PreparationId, item.SourceMaterialId, item.Quantity, item.Unit, item.BalanceBefore, item.BalanceAfter, item.ActorUserId }).ToArrayAsync();
        var components = await db.ReferencePreparationComponents.AsNoTracking().OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.PreparationId, item.SourceMaterialId, item.SourcePreparationId, item.SourceSnapshotJson }).ToArrayAsync();
        return JsonSerializer.Serialize(new { materials, preparations, movements, components });
    }
}
