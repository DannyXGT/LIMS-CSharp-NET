using Lims.Application.ChemicalSupplies;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Errors;
using Lims.Infrastructure.Persistence;
using Lims.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class ChemicalSupplyPostgresTests
{
    private static readonly System.Text.Json.JsonSerializerOptions LegacyJsonOptions = new()
    { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private static readonly ChemicalSupplyData Data = new("Método de prueba", "Metanol de prueba", "67-56-1", "Fabricante de prueba", "CAT-123", "LOTE-001", "HPLC", "99.9 %",
        new(2026, 10, 1), new(2026, 10, 2), new(2027, 10, 1), new(2027, 4, 2), 1000.123456m, 800.654321m, "mL", "Protegido de luz", "Gabinete de prueba", ChemicalSupplyStatuses.Available, "Responsable de prueba", "Datos sintéticos", ChemicalSupplyLaboratories.OrganicAnalytical);
    private static ChemicalSupplyService Service(LimsDbContext db) => new(db, new FixedClock());
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 1, 5, 0, 0, TimeSpan.Zero);
    }

    [StockPostgresFact]
    public async Task LaboratoriesPersistAndFilterCountsAcrossPages()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using (var db = fixture.Context())
        {
            foreach (var laboratory in ChemicalSupplyLaboratories.All)
                for (var i = 0; i < 2; i++)
                    Assert.True((await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty,
                        Data with { Laboratory = laboratory, LotNumber = laboratory + i }), 42, default)).IsSuccess);
        }
        await using var reopened = fixture.Context();
        foreach (var laboratory in ChemicalSupplyLaboratories.All)
        {
            var page = await Service(reopened).ListAsync(null, null, false, 2, 1, default, new(Laboratory: laboratory));
            Assert.Equal(2, page.Total);
            Assert.Equal(2, page.Overview!.Total);
            var row = Assert.Single(page.Items);
            Assert.Equal(laboratory, row.Data.Laboratory);
            Assert.Equal(laboratory, Assert.Single((await Service(reopened).HistoryAsync(row.Id, default)).Value!).After.Laboratory);
        }
        Assert.Equal(10, (await Service(reopened).ListAsync(null, null, false, 1, 25, default)).Total);
    }

    [StockPostgresFact]
    public async Task InvalidLaboratoriesCannotEditOrReplaceExistingLots()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context(); var service = Service(db);
        var saved = (await service.CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default)).Value!;
        foreach (var laboratory in new string?[] { null, "", "Organic", "analitico organico" })
        {
            var invalid = Data with { Laboratory = laboratory };
            Assert.Equal(ErrorCodes.ValidationError, (await service.UpdateAsync(saved.Id,
                new(saved.Id, saved.Version, invalid, "Cambio"), 42, default)).Error?.Code);
            Assert.Equal(ErrorCodes.ValidationError, (await service.ReplaceAsync(saved.Id,
                new(saved.Version, Guid.NewGuid(), invalid, "Reemplazo"), 42, default)).Error?.Code);
        }
        Assert.Single(await db.Set<ChemicalSupplyRow>().ToListAsync());
        Assert.Single((await service.HistoryAsync(saved.Id, default)).Value!);
        Assert.Equal(Data, (await service.GetAsync(saved.Id, default)).Value!.Data);
    }

    [StockPostgresFact]
    public async Task LaboratoryMigrationPreservesUnassignedLotsAndOldAuditSnapshots()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        var legacy = Data with { Laboratory = null };
        var id = Guid.NewGuid(); var at = DateTimeOffset.UtcNow;
        db.Add(new ChemicalSupplyRow { Id = id, Version = Guid.NewGuid(), Data = legacy, CreatedAt = at, UpdatedAt = at });
        var oldJson = System.Text.Json.JsonSerializer.Serialize(legacy, LegacyJsonOptions);
        db.Add(new ChemicalSupplyAuditRow { Id = Guid.NewGuid(), SupplyId = id, Action = "Registro", ActorUserId = 42, At = at, AfterJson = oldJson });
        await db.SaveChangesAsync();
        // Reconstruct the pre-upgrade table only in this disposable schema.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE chemical_supplies DROP COLUMN \"Laboratory\"");
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(new AddChemicalSupplyLaboratory().UpOperations, db.Model);
        foreach (var command in commands) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        db.ChangeTracker.Clear();
        var service = Service(db); var row = (await service.GetAsync(id, default)).Value!;
        Assert.Equal(legacy, row.Data);
        Assert.Equal(legacy, Assert.Single((await service.HistoryAsync(id, default)).Value!).After);
        Assert.True((await service.UpdateAsync(id, new(id, row.Version, Data, "Asignar laboratorio"), 42, default)).IsSuccess);
        Assert.Null(Assert.Single((await service.HistoryAsync(id, default)).Value!, x => x.Action == "Registro").After.Laboratory);
    }

    [StockPostgresFact]
    public async Task OverviewAndFacetsCoverAllPagesAndFiltersUseTheEarlierExpiry()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context(); var service = Service(db);
        foreach (var data in new[] {
            Data,
            Data with { LotNumber = "SOON", AfterOpeningExpiryDate = new(2026, 12, 10) },
            Data with { LotNumber = "EXPIRED", ManufacturerExpiryDate = new(2026, 11, 29) },
            Data with { LotNumber = "QUARANTINE", Status = ChemicalSupplyStatuses.Quarantine, ManufacturerExpiryDate = new(2026, 11, 29) },
            Data with { LotNumber = "DEPLETED", AvailableQuantity = 0, Status = ChemicalSupplyStatuses.Depleted },
            Data with { LotNumber = "DISCARDED", Status = ChemicalSupplyStatuses.Discarded },
            Data with { LotNumber = "MISSING", MethodName = "Otro método", StorageLocation = "Otra ubicación", ManufacturerExpiryDate = null, AfterOpeningExpiryDate = null } })
            Assert.True((await service.CreateAsync(new(Guid.NewGuid(), Guid.Empty, data), 42, default)).IsSuccess);
        var page = await service.ListAsync(null, null, false, 2, 1, default);
        Assert.Single(page.Items); Assert.Equal(7, page.Total);
        Assert.Equal(new ChemicalSupplyOverview(7, 3, 1, 1, 1, 1), page.Overview);
        Assert.Equal(new DateOnly(2026, 11, 30), page.AsOfDate);
        Assert.Equal(2, page.Methods.Count); Assert.Equal(2, page.Locations.Count);
        var soon = await service.ListAsync(null, null, false, 1, 25, default, new(Expiry: "soon"));
        Assert.Equal("SOON", Assert.Single(soon.Items).Data.LotNumber);
        var expired = await service.ListAsync(null, ChemicalSupplyStatuses.Expired, false, 1, 25, default);
        Assert.Single(expired.Items); Assert.Equal(page.Overview, expired.Overview);
        var missing = await service.ListAsync(null, null, false, 1, 25, default, new("Otro método", "Otra ubicación", "missing", "expiry"));
        Assert.Equal("MISSING", Assert.Single(missing.Items).Data.LotNumber); Assert.Equal(1, missing.Overview!.Total);
        var ordered = await service.ListAsync(null, null, false, 1, 25, default, new(Sort: "expiry"));
        Assert.Equal("MISSING", ordered.Items[^1].Data.LotNumber);
        var removed = missing.Items[0];
        Assert.True((await service.DeleteAsync(removed.Id, new(removed.Version, "Prueba de exclusión"), 42, default)).IsSuccess);
        var withDeleted = await service.ListAsync(null, null, true, 1, 25, default);
        Assert.Equal(7, withDeleted.Total); Assert.Equal(6, withDeleted.Overview!.Total); Assert.Equal(2, withDeleted.Overview.Available);
    }

    [StockPostgresFact]
    public async Task DeploymentSqlChecksPrerequisitesAndCanRunTwiceWithoutLosingData()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE chemical_supply_history; DROP TABLE chemical_supplies; DELETE FROM permission_catalog WHERE permission_code LIKE 'chemical_supplies.%';");
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
        var sql = await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../artifacts/sql/chemical_supplies.sql")));
        var missing = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains("AddIndividualPermissions", missing.MessageText, StringComparison.Ordinal);
        await db.Database.ExecuteSqlRawAsync("ROLLBACK");
        // This generated-schema fixture represents an installed permissions baseline, never a server deployment.
        await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow("20261013060720_AddIndividualPermissions", "10.0.10")));
        await db.Database.ExecuteSqlRawAsync(sql);
        var saved = (await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default)).Value!;
        await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Equal(Data, (await Service(db).GetAsync(saved.Id, default)).Value!.Data);
        Assert.Single(await db.Set<ChemicalSupplyAuditRow>().ToListAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '20261201214711_AddChemicalSupplies'").SingleAsync());
    }

    [StockPostgresFact]
    public async Task ActualMigrationCreatesTheModuleAndPermissionSeedsWithoutModelDrift()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        // Only empty module tables in this generated, isolated schema are removed.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE chemical_supply_history; DROP TABLE chemical_supplies; DELETE FROM permission_catalog WHERE permission_code LIKE 'chemical_supplies.%';");
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(
            new AddChemicalSupplies().UpOperations.Concat(new AddChemicalSupplyLaboratory().UpOperations).ToArray(), db.Model);
        foreach (var command in commands) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(5, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM permission_catalog WHERE permission_code LIKE 'chemical_supplies.%'").SingleAsync());
        var saved = await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(Data, (await Service(db).GetAsync(saved.Value!.Id, default)).Value!.Data);
    }

    [StockPostgresFact]
    public async Task AllFieldsSurviveReopeningAndCreateRetryDoesNotDuplicateHistory()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        var id = Guid.NewGuid();
        await using (var db = fixture.Context())
        {
            var service = Service(db); var request = new SaveChemicalSupplyRequest(id, Guid.Empty, Data);
            Assert.True((await service.CreateAsync(request, 42, default)).IsSuccess);
            Assert.True((await service.CreateAsync(request, 42, default)).IsSuccess);
            Assert.Single(await db.Set<ChemicalSupplyAuditRow>().ToListAsync());
        }
        await using var reopened = fixture.Context();
        var saved = (await Service(reopened).GetAsync(id, default)).Value!;
        Assert.Equal(Data, saved.Data);
        Assert.NotEqual(Guid.Empty, saved.Version);
        foreach (var term in new[] { "METANOL", "Método", "67-56-1", "CAT-123", "LOTE-001", "gabinete" })
            Assert.Single((await Service(reopened).ListAsync(term, null, false, 1, 25, default)).Items);
        Assert.Empty((await Service(reopened).ListAsync("%", null, false, 1, 25, default)).Items);
    }

    [StockPostgresFact]
    public async Task EditingIsAuditedAndStaleVersionsCannotOverwriteOrReplace()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        ChemicalSupply saved;
        await using (var db = fixture.Context()) saved = (await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default)).Value!;
        await using (var db = fixture.Context())
        {
            var result = await Service(db).UpdateAsync(saved.Id, new(saved.Id, saved.Version, Data with { AvailableQuantity = 500, StorageLocation = "Refrigerador", Laboratory = ChemicalSupplyLaboratories.InorganicAnalytical }, "Consumo y traslado"), 42, default);
            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.NotEqual(saved.Version, result.Value!.Version);
        }
        await using var stale = fixture.Context();
        Assert.Equal(ErrorCodes.Conflict, (await Service(stale).UpdateAsync(saved.Id, new(saved.Id, saved.Version, Data, "Cambio atrasado"), 42, default)).Error?.Code);
        Assert.Equal(ErrorCodes.Conflict, (await Service(stale).ReplaceAsync(saved.Id, new(saved.Version, Guid.NewGuid(), Data, "Reemplazo atrasado"), 42, default)).Error?.Code);
        Assert.Single(await stale.Set<ChemicalSupplyRow>().ToListAsync());
        var history = (await Service(stale).HistoryAsync(saved.Id, default)).Value!;
        var edit = Assert.Single(history, x => x.Action == "Edición");
        Assert.Equal(800.654321m, edit.Before!.AvailableQuantity); Assert.Equal(500, edit.After.AvailableQuantity);
        Assert.Equal(ChemicalSupplyLaboratories.OrganicAnalytical, edit.Before.Laboratory);
        Assert.Equal(ChemicalSupplyLaboratories.InorganicAnalytical, edit.After.Laboratory);
        Assert.Equal(42, edit.ActorUserId); Assert.Equal("Danny Jimenez", edit.ActorName);
    }

    [StockPostgresFact]
    public async Task ReplacementPreservesOldLotAndDeletionKeepsItsHistory()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context(); var service = Service(db);
        var saved = (await service.CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default)).Value!;
        var replacementData = Data with { LotNumber = "LOTE-002", AvailableQuantity = 1000, ReceivedQuantity = 1000, Laboratory = ChemicalSupplyLaboratories.Microbiology };
        var request = new ReplaceChemicalSupplyRequest(saved.Version, Guid.NewGuid(), replacementData, new string('x', 1000));
        var result = await service.ReplaceAsync(saved.Id, request, 42, default);
        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True((await service.ReplaceAsync(saved.Id, request, 42, default)).IsSuccess);
        var old = (await service.GetAsync(saved.Id, default)).Value!;
        Assert.Equal(saved.Data.LotNumber, old.Data.LotNumber); Assert.Equal(saved.Data.AvailableQuantity, old.Data.AvailableQuantity);
        Assert.Equal(saved.Data.Laboratory, old.Data.Laboratory);
        Assert.Equal(ChemicalSupplyLaboratories.Microbiology, result.Value!.Data.Laboratory);
        Assert.Equal(result.Value!.Id, old.ReplacedById); Assert.Equal(ChemicalSupplyStatuses.Discarded, old.Data.Status);
        Assert.Equal(ErrorCodes.InvalidState, (await service.UpdateAsync(saved.Id, new(saved.Id, old.Version, Data, "Intento"), 42, default)).Error?.Code);
        Assert.True((await service.DeleteAsync(result.Value.Id, new(result.Value.Version, "Registro duplicado"), 42, default)).IsSuccess);
        Assert.Single((await service.ListAsync(null, null, false, 1, 25, default)).Items);
        Assert.Equal(2, (await service.ListAsync(null, null, true, 1, 25, default)).Total);
        Assert.True((await service.GetAsync(result.Value.Id, default)).Value!.IsDeleted);
        Assert.Equal(2, (await service.HistoryAsync(result.Value.Id, default)).Value!.Count);
        Assert.Equal(4, await db.Set<ChemicalSupplyAuditRow>().CountAsync());
    }

    [StockPostgresFact]
    public async Task ExpiryAndInventoryFiltersUseGuatemalaDateAndRespectQuarantine()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context(); var service = Service(db);
        foreach (var data in new[] {
            Data with { ManufacturerExpiryDate = new(2026, 11, 30), AfterOpeningExpiryDate = null },
            Data with { AfterOpeningExpiryDate = new(2026, 11, 29) },
            Data with { AvailableQuantity = 0 },
            Data with { Status = ChemicalSupplyStatuses.Quarantine, ManufacturerExpiryDate = new(2026, 11, 1) } })
            Assert.True((await service.CreateAsync(new(Guid.NewGuid(), Guid.Empty, data), 42, default)).IsSuccess);
        Assert.Equal(1, (await service.ListAsync(null, ChemicalSupplyStatuses.Available, false, 1, 25, default)).Total);
        Assert.Equal(1, (await service.ListAsync(null, ChemicalSupplyStatuses.Expired, false, 1, 25, default)).Total);
        Assert.Equal(1, (await service.ListAsync(null, ChemicalSupplyStatuses.Depleted, false, 1, 25, default)).Total);
        Assert.Equal(1, (await service.ListAsync(null, ChemicalSupplyStatuses.Quarantine, false, 1, 25, default)).Total);
        Assert.Equal(4, (await service.ListAsync(null, null, false, 1, 1, default)).Total);
        Assert.Single((await service.ListAsync(null, null, false, 2, 1, default)).Items);
    }

    [StockPostgresFact]
    public async Task SimultaneousReplacementsCommitOneNewLotAndOneCompleteAudit()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        ChemicalSupply saved;
        await using (var db = fixture.Context()) saved = (await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty, Data), 42, default)).Value!;
        var barrier = new SaveBarrier();
        await using var first = fixture.Context(barrier);
        await using var second = fixture.Context(barrier);
        var results = await Task.WhenAll(
            Service(first).ReplaceAsync(saved.Id, new(saved.Version, Guid.NewGuid(), Data with { LotNumber = "A" }, "Nuevo lote A"), 42, default),
            Service(second).ReplaceAsync(saved.Id, new(saved.Version, Guid.NewGuid(), Data with { LotNumber = "B" }, "Nuevo lote B"), 42, default));
        Assert.Single(results, x => x.IsSuccess); Assert.Equal(ErrorCodes.Conflict, Assert.Single(results, x => !x.IsSuccess).Error?.Code);
        await using var verify = fixture.Context();
        Assert.Equal(2, await verify.Set<ChemicalSupplyRow>().CountAsync());
        Assert.Equal(3, await verify.Set<ChemicalSupplyAuditRow>().CountAsync());
    }

    private sealed class SaveBarrier : SaveChangesInterceptor
    {
        private int _calls;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 2) _ready.TrySetResult();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); return result;
        }
    }

    [StockPostgresFact]
    public async Task InvalidQuantitiesStatesAndOpeningDatesNeverWrite()
    {
        await using var fixture = await StockPostgresTests.Fixture.CreateAsync(100);
        await using var db = fixture.Context();
        foreach (var data in new[] { Data with { AvailableQuantity = -1 }, Data with { AvailableQuantity = 2000 }, Data with { ReceivedQuantity = 0 },
            Data with { ReceivedQuantity = 1.0000001m }, Data with { Status = "Otro" }, Data with { Status = ChemicalSupplyStatuses.Depleted },
            Data with { OpenedDate = null }, Data with { AfterOpeningExpiryDate = new(2026, 9, 30) }, Data with { ReagentName = " " },
            Data with { Laboratory = null }, Data with { Laboratory = " " }, Data with { Laboratory = "Other" } })
            Assert.Equal(ErrorCodes.ValidationError, (await Service(db).CreateAsync(new(Guid.NewGuid(), Guid.Empty, data), 42, default)).Error?.Code);
        Assert.Empty(await db.Set<ChemicalSupplyRow>().ToListAsync()); Assert.Empty(await db.Set<ChemicalSupplyAuditRow>().ToListAsync());
    }
}
