using Lims.Application.ReferencePreparations;
using Lims.Contracts.Errors;
using Lims.Contracts.ReferencePreparations;
using Lims.Domain.ReferencePreparations;
using Lims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class PreparationManagementPostgresTests
{
    [StockPostgresFact]
    public async Task DeploymentPreflightFailsClosedAndUpgradeCanRunTwiceWithoutGrantingPermissions()
    {
        await using var f = await StockPostgresTests.Fixture.CreateAsync(10000);
        await using var db = f.Context();
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../artifacts/sql"));
        var preflight = await File.ReadAllTextAsync(Path.Combine(root, "preflight-preparation-management.sql"));
        var upgrade = await File.ReadAllTextAsync(Path.Combine(root, "upgrade-preparation-management.sql"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(preflight));
        await db.Database.ExecuteSqlRawAsync("DROP TABLE reference_preparation_audit; DELETE FROM permission_catalog WHERE permission_code IN ('stock.edit','stock.archive','intermedia.edit','intermedia.archive','curva.edit','curva.archive','aqs.edit','aqs.archive'); CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" varchar(150) PRIMARY KEY, \"ProductVersion\" varchar(32) NOT NULL); INSERT INTO \"__EFMigrationsHistory\" VALUES ('20261217120000_AddBibliotecaEvidence','10.0.10');");
        await db.Database.ExecuteSqlRawAsync(preflight);
        await db.Database.ExecuteSqlRawAsync(upgrade); await db.Database.ExecuteSqlRawAsync(upgrade);
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '20261218145339_AddPreparationManagement'").SingleAsync());
        Assert.Empty(await db.Set<PreparationAudit>().ToArrayAsync());
        Assert.Equal(8, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM permission_catalog WHERE permission_code IN ('stock.edit','stock.archive','intermedia.edit','intermedia.archive','curva.edit','curva.archive','aqs.edit','aqs.archive')").SingleAsync());
        Assert.Empty(await db.Set<Lims.Domain.Identity.UserPermissionAssignment>().ToArrayAsync());
    }
    [StockPostgresFact]
    public async Task EveryPreparationKindSupportsVersionedMetadataAndArchiveWithImmutableConsumptionHistory()
    {
        await using var f = await StockPostgresTests.Fixture.CreateAsync(10000);
        await using var db = f.Context();
        var stock = await new StockService(new StockRepository(db), TimeProvider.System).CreateAsync(f.Request(1000), 42, default);
        Assert.True(stock.IsSuccess, stock.Error?.Message);
        var intermediateService = new IntermediateService(new IntermediateRepository(db), TimeProvider.System);
        var source = (await intermediateService.OptionsAsync(default)).Value!.Sources.Single(s => s.Kind == "Stock");
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).Date);
        var intermediate = await intermediateService.CreateAsync(new(Guid.NewGuid(), "Intermedia", new(source.MethodId, 100, "mL",
            [new(source.Id, source.Version, 10, "mL")]), today, today.AddDays(30), null), 42, default);
        Assert.True(intermediate.IsSuccess, intermediate.Error?.Message);
        var groups = new SolutionGroupService(new SolutionGroupRepository(db), TimeProvider.System);
        var ids = new List<(string Kind, Guid Id)> { ("Stock", stock.Value!.Preparation.Id), ("Intermedia", intermediate.Value!.Preparation.Id) };
        foreach (var kind in new[] { "Curva", "AQS" })
        {
            var origin = (await groups.OptionsAsync(default)).Sources.Single(s => s.Id == intermediate.Value.Preparation.Id);
            var group = await groups.CreateAsync(kind, new(Guid.NewGuid(), "EDIT-" + kind, kind, new(origin.MethodId,
                [new(origin.Id, origin.Version, 1, "mL", 25, "mL")]), today, today.AddDays(2), null), 42, default);
            Assert.True(group.IsSuccess, group.Error?.Message); ids.Add((kind, group.Value!.Preparation.Id));
        }
        var management = new PreparationManagementService(db, TimeProvider.System);
        var balances = await db.ReferencePreparations.AsNoTracking().Select(p => new { p.Id, p.AvailableVolume, p.ResultsJson, p.ActualConcentration }).ToArrayAsync();
        var movementCount = await db.ReferenceMaterialMovements.CountAsync();
        foreach (var (kind, id) in ids)
        {
            var before = (await management.GetAsync(kind, id, default)).Value!;
            var update = new UpdatePreparationRequest(before.Metadata with { Name = "Nombre corregido " + kind, Notes = "Observación corregida" }, "Corrección documentada", before.Version);
            var edited = await management.UpdateAsync(kind, id, update, 84, default);
            Assert.True(edited.IsSuccess, edited.Error?.Message); Assert.NotEqual(before.Version, edited.Value!.Version);
            var audit = Assert.Single(edited.Value.History);
            Assert.Equal(before.Metadata, audit.Before); Assert.Equal(edited.Value.Metadata, audit.After); Assert.Equal("Ana López", audit.Actor);
            Assert.Equal(ErrorCodes.Conflict, (await management.UpdateAsync(kind, id, update, 42, default)).Error?.Code);
            var archived = await management.ArchiveAsync(kind, id, new("Retiro documentado", edited.Value.Version), 42, default);
            Assert.True(archived.IsSuccess, archived.Error?.Message); Assert.Equal("Archived", archived.Value!.Status); Assert.Equal(2, archived.Value.History.Count);
            Assert.Equal(ErrorCodes.InvalidState, (await management.UpdateAsync(kind, id, update with { Version = archived.Value.Version }, 42, default)).Error?.Code);
            Assert.Equal(ErrorCodes.NotFound, (await management.GetAsync(kind == "Stock" ? "AQS" : "Stock", id, default)).Error?.Code);
        }
        Assert.Equal(movementCount, await db.ReferenceMaterialMovements.CountAsync());
        foreach (var before in balances)
        {
            var after = await db.ReferencePreparations.AsNoTracking().SingleAsync(p => p.Id == before.Id);
            Assert.Equal(before.AvailableVolume, after.AvailableVolume); Assert.Equal(before.ResultsJson, after.ResultsJson); Assert.Equal(before.ActualConcentration, after.ActualConcentration);
        }
        Assert.Empty((await intermediateService.OptionsAsync(default)).Value!.Sources);
        Assert.Equal(1, (await new StockRepository(db).ListAsync(null, 1, 25, default, new("Archived"))).TotalCount);
    }

    [StockPostgresFact]
    public async Task InvalidReasonAndInjectedWriteFailureLeaveMetadataAndAuditUnchanged()
    {
        await using var f = await StockPostgresTests.Fixture.CreateAsync(10000);
        Guid id;
        await using (var setup = f.Context())
        {
            var stock = await new StockService(new StockRepository(setup), TimeProvider.System).CreateAsync(f.Request(1000), 42, default);
            Assert.True(stock.IsSuccess, stock.Error?.Message); id = stock.Value!.Preparation.Id;
        }
        await using var read = f.Context(); var service = new PreparationManagementService(read, TimeProvider.System);
        var before = (await service.GetAsync("Stock", id, default)).Value!;
        Assert.Equal(ErrorCodes.ValidationError, (await service.ArchiveAsync("Stock", id, new(" ", before.Version), 42, default)).Error?.Code);
        await using (var failing = f.Context(new FailAfterSave()))
            await Assert.ThrowsAsync<IOException>(() => new PreparationManagementService(failing, TimeProvider.System).ArchiveAsync("Stock", id, new("Retiro", before.Version), 42, default));
        var after = (await service.GetAsync("Stock", id, default)).Value!;
        Assert.Equal(before.Version, after.Version); Assert.Equal("Active", after.Status); Assert.Empty(after.History);
        Assert.Empty(await read.Set<PreparationAudit>().ToArrayAsync());
    }
    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            throw new IOException("Injected failure after write");
    }
}
