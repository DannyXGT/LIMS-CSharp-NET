using Lims.Application.Authentication;
using Lims.Application.Authentication.Ports;
using Lims.Contracts.Errors;
using Lims.Contracts.Permissions;
using Lims.Contracts.Planning;
using Lims.Contracts.Users;
using Lims.Domain.Authentication;
using Lims.Domain.Identity;
using Lims.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lims.Infrastructure.Tests.Persistence;

public sealed class UserAdministrationRepositoryTests
{
    [Fact]
    public async Task CreatePersistsIdentityHashPermissionsAndAuditTogether()
    {
        await using var f = await Fixture.Create();
        var saved = await f.Repository.SaveAsync(1, null, Request() with { Email = " NEW.USER@INTERTEK.COM " }, default);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("new.user@intertek.com", saved.Value!.Email);
        Assert.True(saved.Value.Id > 2);
        Assert.Equal([PlanningPermissions.View, "report_list"], saved.Value.Permissions);
        var user = await f.Db.Users.SingleAsync(u => u.Id == saved.Value.Id);
        Assert.Equal("hash:StrongPass!10", user.PasswordHash);
        Assert.Equal(DateTimeKind.Unspecified, user.CreatedAt.Kind);
        var audit = Assert.Single(await f.Db.Set<UserAdministrationAudit>().ToArrayAsync());
        Assert.Equal(1, audit.ActorUserId); Assert.True(audit.PasswordChanged); Assert.Equal("Creado", audit.Action);
        Assert.DoesNotContain("StrongPass", audit.After, StringComparison.Ordinal);
        Assert.DoesNotContain("passwordHash", audit.After, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task UpdatePreservesExternalSupplyKeysAndAuditsGrantAndRevoke()
    {
        await using var f = await Fixture.Create();
        var before = (await f.Repository.GetAsync(1, 2, default)).Value!;
        var request = Request(before) with { Name = "Nombre actualizado", Password = null, Permissions = [PermissionCatalog.StockView, "report_list", PlanningPermissions.View] };
        var saved = await f.Repository.SaveAsync(1, 2, request, default);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Contains(PermissionCatalog.StockView, saved.Value!.Permissions);
        Assert.DoesNotContain("programacion", saved.Value.Permissions);
        var audit = Assert.Single((await f.Repository.HistoryAsync(1, 2, 1, default)).Value!.Items);
        Assert.False(audit.PasswordChanged); Assert.Contains("programacion", audit.Before!, StringComparison.Ordinal);
        Assert.Contains("report_list", audit.After, StringComparison.Ordinal);
        Assert.NotEqual(before.Version, saved.Value.Version);
        // The existing individual matrix still owns native supply permissions.
        var invalid = await f.Repository.SaveAsync(1, 2, request with { Version = saved.Value.Version, Permissions = ["report_list"] }, default);
        Assert.Equal(ErrorCodes.ValidationError, invalid.Error?.Code);
    }
    [Fact]
    public async Task ArchiveAndReactivatePreserveIdentityPermissionsAndRevokeSessions()
    {
        await using var f = await Fixture.Create();
        var session = new AuthSession(Guid.NewGuid(), 2, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        f.Db.Add(session); await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var before = (await f.Repository.GetAsync(1, 2, default)).Value!;
        var archived = await f.Repository.ArchiveAsync(1, 2, before.Version, default);
        Assert.True(archived.IsSuccess, archived.Error?.Message); Assert.False(archived.Value!.IsActive);
        Assert.Equal(before.Permissions, archived.Value.Permissions);
        Assert.NotNull((await f.Db.AuthSessions.SingleAsync()).RevokedAt);
        Assert.DoesNotContain((await f.Repository.ListAsync(1, null, "active", 1, default)).Value!.Items, u => u.Id == 2);
        Assert.Equal(2, Assert.Single((await f.Repository.ListAsync(1, null, "archived", 1, default)).Value!.Items).Id);
        var restored = await f.Repository.SaveAsync(1, 2, Request(archived.Value) with { IsActive = true, Password = null }, default);
        Assert.True(restored.IsSuccess, restored.Error?.Message); Assert.True(restored.Value!.IsActive);
        Assert.Equal(2, restored.Value.Id);
        Assert.Equal(2, (await f.Repository.HistoryAsync(1, 2, 1, default)).Value!.Total);
    }
    [Fact]
    public async Task PasswordResetRevokesExistingSessionAndNeverLeaksSecretInHistory()
    {
        await using var f = await Fixture.Create();
        f.Db.Add(new AuthSession(Guid.NewGuid(), 2, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1)));
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var user = (await f.Repository.GetAsync(1, 2, default)).Value!;
        var saved = await f.Repository.SaveAsync(1, 2, Request(user) with { Password = "OtherStrong!123" }, default);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.NotNull((await f.Db.AuthSessions.SingleAsync()).RevokedAt);
        var audit = Assert.Single((await f.Repository.HistoryAsync(1, 2, 1, default)).Value!.Items);
        Assert.True(audit.PasswordChanged); Assert.DoesNotContain("OtherStrong", audit.After, StringComparison.Ordinal);
    }
    [Fact]
    public async Task StaleEditsAndArchivesAreRejectedWithoutPartialMutation()
    {
        await using var f = await Fixture.Create();
        var before = (await f.Repository.GetAsync(1, 2, default)).Value!;
        await f.Db.Users.Where(u => u.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, "Editado desde React"));
        Assert.Equal(ErrorCodes.Conflict, (await f.Repository.SaveAsync(1, 2, Request(before), default)).Error?.Code);
        Assert.Equal(ErrorCodes.Conflict, (await f.Repository.ArchiveAsync(1, 2, before.Version, default)).Error?.Code);
        Assert.Empty(await f.Db.Set<UserAdministrationAudit>().ToArrayAsync());
        Assert.Equal("Editado desde React", (await f.Repository.GetAsync(1, 2, default)).Value!.Name);
    }
    [Fact]
    public async Task InvalidCatalogPasswordDuplicateEmailAndUnknownPermissionDoNotCreateAnything()
    {
        await using var f = await Fixture.Create();
        var cases = new[] { Request() with { RoleId = 999 }, Request() with { DepartmentId = 999 },
            Request() with { Password = "short" }, Request() with { Email = "outside@example.com" },
            Request() with { Permissions = ["forged.permission"] }, Request() with { Permissions = ["report_list", "report_list"] } };
        foreach (var request in cases) Assert.Equal(ErrorCodes.ValidationError, (await f.Repository.SaveAsync(1, null, request, default)).Error?.Code);
        Assert.Equal(ErrorCodes.Conflict, (await f.Repository.SaveAsync(1, null, Request() with { Email = "ADMIN@INTERTEK.COM" }, default)).Error?.Code);
        Assert.Equal(2, await f.Db.Users.CountAsync()); Assert.Empty(await f.Db.Set<UserAdministrationAudit>().ToArrayAsync());
    }
    [Fact]
    public async Task AdministratorCannotArchiveOrDemoteOwnAccountAndOrdinaryUserCannotManage()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(ErrorCodes.Forbidden, (await f.Repository.OptionsAsync(2, default)).Error?.Code);
        Assert.Equal(ErrorCodes.Forbidden, (await f.Repository.ListAsync(2, null, "all", 1, default)).Error?.Code);
        Assert.Equal(ErrorCodes.Forbidden, (await f.Repository.SaveAsync(2, null, Request(), default)).Error?.Code);
        Assert.Equal(ErrorCodes.Forbidden, (await f.Repository.ArchiveAsync(2, 1, "", default)).Error?.Code);
        Assert.Equal(ErrorCodes.Forbidden, (await f.Repository.HistoryAsync(2, 1, 1, default)).Error?.Code);
        var admin = (await f.Repository.GetAsync(1, 1, default)).Value!;
        Assert.Equal(ErrorCodes.ValidationError, (await f.Repository.ArchiveAsync(1, 1, admin.Version, default)).Error?.Code);
        Assert.Equal(ErrorCodes.ValidationError, (await f.Repository.SaveAsync(1, 1, Request(admin) with { RoleId = 2 }, default)).Error?.Code);
    }
    [Fact]
    public async Task LegacyAccountWithoutCatalogAssignmentsCanStillBeArchived()
    {
        await using var f = await Fixture.Create();
        await f.Db.Users.Where(u => u.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(u => u.RoleId, (int?)null).SetProperty(u => u.DepartmentId, (int?)null));
        var user = (await f.Repository.GetAsync(1, 2, default)).Value!;
        Assert.True((await f.Repository.ArchiveAsync(1, 2, user.Version, default)).IsSuccess);
    }
    [Fact]
    public async Task SearchUsesActualRoleAndDepartmentAndPagingIsBounded()
    {
        await using var f = await Fixture.Create();
        Assert.Equal(2, Assert.Single((await f.Repository.ListAsync(1, "ANALISTA", "all", 1, default)).Value!.Items).Id);
        Assert.Equal(2, (await f.Repository.ListAsync(1, "laboratorio", "all", 1, default)).Value!.Total);
        Assert.Empty((await f.Repository.ListAsync(1, "missing", "all", 1, default)).Value!.Items);
        Assert.Equal(ErrorCodes.ValidationError, (await f.Repository.ListAsync(1, null, "invented", 1, default)).Error?.Code);
    }
    private static SaveUserRequest Request(ManagedUser? u = null) => u is null
        ? new("Nuevo usuario", "new.user@intertek.com", 2, 1, true, ["report_list", PlanningPermissions.View], "StrongPass!10")
        : new(u.Name, u.Email, u.RoleId ?? 2, u.DepartmentId ?? 1, u.IsActive, u.Permissions, Version: u.Version);

    private sealed class Fixture(SqliteConnection connection, LimsDbContext db) : IAsyncDisposable
    {
        public LimsDbContext Db { get; } = db;
        public UserAdministrationRepository Repository => new(Db, new FakePasswords(), new(new()), TimeProvider.System);
        public static async Task<Fixture> Create()
        {
            var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
            var db = new LimsDbContext(new DbContextOptionsBuilder<LimsDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UserTestModel>().Options);
            await db.Database.EnsureCreatedAsync();
            var role = new Role(1, "Administrador"); var analyst = new Role(2, "Analista"); var department = new Department(1, "Laboratorio Analítico");
            db.Users.AddRange(new User(1, "Admin", "admin@intertek.com", "hash", true, role, department),
                new User(2, "Analista", "analyst@intertek.com", "hash", true, analyst, department, [new(2, PermissionCatalog.StockView), new(2, "programacion")]));
            await db.SaveChangesAsync(); db.ChangeTracker.Clear(); return new(connection, db);
        }
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await connection.DisposeAsync(); }
    }
    private sealed class FakePasswords : IPasswordHashService
    {
        public string Hash(string password) => "hash:" + password;
        public PasswordCheckResult Verify(string password, string encodedHash) => new(encodedHash == Hash(password), false);
    }
    private sealed class UserTestModel(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            foreach (var sequence in modelBuilder.Model.GetSequences().ToArray()) modelBuilder.Model.RemoveSequence(sequence.Name, sequence.Schema);
            foreach (var type in modelBuilder.Model.GetEntityTypes().ToArray())
                if (type.ClrType.Namespace != typeof(User).Namespace && type.ClrType.Namespace != typeof(AuthSession).Namespace) modelBuilder.Ignore(type.ClrType);
            foreach (var type in modelBuilder.Model.GetEntityTypes()) type.SetIsTableExcludedFromMigrations(false);
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()).Where(p => p.ClrType == typeof(DateTimeOffset)))
                property.SetValueConverter(new DateTimeOffsetToBinaryConverter());
        }
    }
}
