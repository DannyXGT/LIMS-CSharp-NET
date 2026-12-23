using System.Data.Common;
using Lims.Application.ReferencePreparations;
using Lims.Contracts.ReferencePreparations;
using Lims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class PreparationTransactionPostgresTests
{
    [StockPostgresFact]
    public async Task DeferredCommitFailureRetriesWithoutRollingBackCompletedTransactionOrDuplicatingDebits()
    {
        foreach (var kind in new[] { "Intermedia", "Curva", "AQS" })
        {
            var preparation = await PreparationCase.CreateAsync(kind);
            await using var fixture = preparation.Fixture;
            var observer = new CommitObserver();
            await using var db = fixture.Context(observer);
            await InstallCommitFailureAsync(db, "40001", 1);
            await preparation.SaveAsync(db);
            Assert.Equal(0, observer.RollbackCalls);
            Assert.Equal(2, await db.Database.SqlQueryRaw<long>("SELECT last_value AS \"Value\" FROM preparation_commit_attempts").SingleAsync());
            await preparation.SaveAsync(db);
            await preparation.AssertSavedOnceAsync();
        }
    }

    [StockPostgresFact]
    public async Task PermanentCommitFailurePreservesPostgresCauseAndLeavesNoPreparationOrConsumption()
    {
        foreach (var kind in new[] { "Intermedia", "Curva", "AQS" })
        {
            var preparation = await PreparationCase.CreateAsync(kind);
            await using var fixture = preparation.Fixture;
            var observer = new CommitObserver();
            await using var db = fixture.Context(observer);
            await InstallCommitFailureAsync(db, "23514", 10);
            var exception = await Assert.ThrowsAsync<PostgresException>(() => preparation.SaveAsync(db));
            Assert.Equal("23514", exception.SqlState);
            Assert.Contains("Injected deferred commit failure", exception.Message, StringComparison.Ordinal);
            Assert.StartsWith("Confirmar la transacción", Assert.IsType<string>(exception.Data["Lims.Stock.Stage"]), StringComparison.Ordinal);
            Assert.False(exception.Data.Contains("Lims.Stock.RollbackFailure"));
            Assert.Equal(0, observer.RollbackCalls);
            await using var check = fixture.Context();
            Assert.False(await check.ReferencePreparations.AnyAsync(item => item.Id == preparation.RequestId));
            Assert.False(await check.ReferenceMaterialMovements.AnyAsync(item => item.PreparationId == preparation.RequestId));
            Assert.False(await check.ReferencePreparationComponents.AnyAsync(item => item.PreparationId == preparation.RequestId));
            Assert.Equal(preparation.Source.AvailableVolume, await check.ReferencePreparations.Where(item => item.Id == preparation.Source.Id).Select(item => item.AvailableVolume).SingleAsync());
            Assert.Equal(preparation.Source.Version, await check.ReferencePreparations.Where(item => item.Id == preparation.Source.Id).Select(item => item.Version).SingleAsync());
        }
    }

    [StockPostgresFact]
    public async Task LostCommitAcknowledgementRecoversSavedRequestWithoutRollingBackOrDebitingTwice()
    {
        foreach (var kind in new[] { "Intermedia", "Curva", "AQS" })
        {
            var preparation = await PreparationCase.CreateAsync(kind);
            await using var fixture = preparation.Fixture;
            var observer = new CommitObserver(failAcknowledgement: true);
            await using var db = fixture.Context(observer);
            await preparation.SaveAsync(db);
            Assert.Equal(1, observer.CommitCalls);
            Assert.Equal(0, observer.RollbackCalls);
            await preparation.SaveAsync(db);
            await preparation.AssertSavedOnceAsync();
        }
    }

    private static async Task InstallCommitFailureAsync(LimsDbContext db, string sqlState, int failures)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE SEQUENCE preparation_commit_attempts;
            CREATE TABLE preparation_commit_fault (sql_state text NOT NULL, failures integer NOT NULL);
            CREATE FUNCTION fail_preparation_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE fault preparation_commit_fault%ROWTYPE;
            BEGIN
                SELECT * INTO STRICT fault FROM preparation_commit_fault;
                IF nextval('preparation_commit_attempts') <= fault.failures THEN
                    RAISE EXCEPTION 'Injected deferred commit failure' USING ERRCODE = fault.sql_state;
                END IF;
                RETURN NEW;
            END;
            $$;
            CREATE CONSTRAINT TRIGGER preparation_commit_fault
                AFTER INSERT ON reference_preparations DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION fail_preparation_commit();
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO preparation_commit_fault (sql_state, failures) VALUES ({sqlState}, {failures})");
    }

    private sealed record PreparationCase(StockPostgresTests.Fixture Fixture, string Kind, IntermediateSource Source,
        Guid RequestId, CreateIntermediateRequest Intermediate, CreateSolutionGroupRequest Group)
    {
        public static async Task<PreparationCase> CreateAsync(string kind)
        {
            var fixture = await StockPostgresTests.Fixture.CreateAsync(10000);
            await using var db = fixture.Context();
            var stock = await new StockService(new StockRepository(db), TimeProvider.System).CreateAsync(fixture.Request(1000), 42, default);
            Assert.True(stock.IsSuccess, stock.Error?.Message);
            var service = new IntermediateService(new IntermediateRepository(db), TimeProvider.System);
            var source = (await service.OptionsAsync(default)).Value!.Sources.Single();
            var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);
            if (kind != "Intermedia")
            {
                var created = await service.CreateAsync(new(Guid.NewGuid(), "Origen de prueba", new(source.MethodId, 100, "mL",
                    [new(source.Id, source.Version, 10, "mL")]), today, today.AddDays(30), null), 42, default);
                Assert.True(created.IsSuccess, created.Error?.Message);
                source = (await service.OptionsAsync(default)).Value!.Sources.Single(item => item.Id == created.Value!.Preparation.Id);
            }
            var requestId = Guid.NewGuid();
            return new(fixture, kind, source, requestId,
                new(requestId, "Intermedia de prueba", new(source.MethodId, 100, "mL", [new(source.Id, source.Version, 10, "mL")]), today, today.AddDays(10), null),
                new(requestId, "COMMIT-TEST", null, new(source.MethodId, [new(source.Id, source.Version, 10, "mL", 100, "mL")]), today, today.AddDays(10), null));
        }

        public async Task SaveAsync(LimsDbContext db)
        {
            if (Kind == "Intermedia")
            {
                var result = await new IntermediateService(new IntermediateRepository(db), TimeProvider.System).CreateAsync(Intermediate, 42, default);
                Assert.True(result.IsSuccess, result.Error?.Message);
                Assert.Equal(RequestId, result.Value!.Preparation.Id);
            }
            else
            {
                var result = await new SolutionGroupService(new SolutionGroupRepository(db), TimeProvider.System).CreateAsync(Kind, Group, 42, default);
                Assert.True(result.IsSuccess, result.Error?.Message);
                Assert.Equal(RequestId, result.Value!.Preparation.Id);
            }
        }

        public async Task AssertSavedOnceAsync()
        {
            await using var check = Fixture.Context();
            Assert.Single(await check.ReferencePreparations.Where(item => item.Id == RequestId).ToArrayAsync());
            Assert.Single(await check.ReferencePreparationComponents.Where(item => item.PreparationId == RequestId).ToArrayAsync());
            var movement = Assert.Single(await check.ReferenceMaterialMovements.Where(item => item.PreparationId == RequestId).ToArrayAsync());
            Assert.Equal(10, movement.Quantity);
            Assert.Equal(Source.AvailableVolume - 10, await check.ReferencePreparations.Where(item => item.Id == Source.Id).Select(item => item.AvailableVolume).SingleAsync());
        }
    }

    private sealed class CommitObserver(bool failAcknowledgement = false) : DbTransactionInterceptor
    {
        public int CommitCalls { get; private set; }
        public int RollbackCalls { get; private set; }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            CommitCalls++;
            if (failAcknowledgement && CommitCalls == 1)
                throw new NpgsqlException("Injected lost commit acknowledgement", new IOException("Injected connection interruption"));
            return Task.CompletedTask;
        }

        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            RollbackCalls++;
            return ValueTask.FromResult(result);
        }
    }
}
