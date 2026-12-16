using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lims.Application.Authentication;
using Lims.Application.Authentication.Ports;
using Lims.Application.Common;
using Lims.Application.Users;
using Lims.Contracts.Errors;
using Lims.Contracts.Users;
using Lims.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lims.Infrastructure.Persistence;

public sealed class UserAdministrationRepository(LimsDbContext db, IPasswordHashService passwords,
    UserIdentifierNormalizer identifiers, TimeProvider clock) : IUserAdministrationRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IQueryable<User> Users => db.Users.Include(u => u.Role).Include(u => u.Department).Include(u => u.Permissions);
    private Task<bool> IsAdmin(int actor, CancellationToken ct) => db.Users.AnyAsync(u => u.Id == actor && u.IsActive && u.Role != null && u.Role.Name == "Administrador", ct);
    private static OperationResult<T> Fail<T>(string code, string message) => OperationResult.Failure<T>(new(code, message));
    private static OperationResult<T> Denied<T>() => Fail<T>(ErrorCodes.Forbidden, "Solo un administrador activo puede gestionar usuarios.");
    private static OperationResult<ManagedUser> Conflict() => Fail<ManagedUser>(ErrorCodes.Conflict, "La cuenta cambió desde que se abrió. Recargue el usuario antes de guardar.");
    private static ManagedUser Display(User u)
    {
        var keys = u.Permissions.Select(p => p.Key).Order(StringComparer.Ordinal).ToArray();
        // Includes the password hash only in the opaque concurrency digest, never in the response or audit.
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new { u.Name, u.Email, u.RoleId, u.DepartmentId, u.IsActive, u.PasswordHash, Keys = keys }, Json))));
        return new(u.Id, u.Name, u.Email, u.RoleId, u.Role?.Name ?? "Sin rol", u.DepartmentId,
            u.Department?.Name ?? "Sin departamento", u.IsActive, u.CreatedAt, keys, version);
    }
    public async Task<OperationResult<UserAdministrationOptions>> OptionsAsync(int actor, CancellationToken ct)
    {
        if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<UserAdministrationOptions>();
        var roles = await db.Roles.OrderBy(r => r.Name).Select(r => new UserOption(r.Id, r.Name)).ToArrayAsync(ct).ConfigureAwait(false);
        var departments = await db.Departments.OrderBy(d => d.Name).Select(d => new UserOption(d.Id, d.Name)).ToArrayAsync(ct).ConfigureAwait(false);
        return OperationResult.Success(new UserAdministrationOptions(roles, departments, UserModuleCatalog.All));
    }
    public async Task<OperationResult<ManagedUserPage>> ListAsync(int actor, string? search, string? status, int page, CancellationToken ct)
    {
        if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<ManagedUserPage>();
        if (status is not (null or "" or "active" or "archived" or "all")) return Fail<ManagedUserPage>(ErrorCodes.ValidationError, "Seleccione un estado válido.");
        page = Math.Clamp(page, 1, 100000);
        var query = Users.AsNoTracking();
        if (status is "archived") query = query.Where(u => !u.IsActive);
        else if (status is not "all") query = query.Where(u => u.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            // EF translates ToLower to database LOWER; culture/StringComparison overloads are not translatable.
#pragma warning disable CA1304, CA1311, CA1862
            query = query.Where(u => u.Name.ToLower().Contains(term) || u.Email.ToLower().Contains(term)
                || u.Role != null && u.Role.Name.ToLower().Contains(term) || u.Department != null && u.Department.Name.ToLower().Contains(term));
#pragma warning restore CA1304, CA1311, CA1862
        }
        var count = await query.CountAsync(ct).ConfigureAwait(false);
        var users = await query.OrderBy(u => u.Name).ThenBy(u => u.Id).Skip((page - 1) * 50).Take(50).ToArrayAsync(ct).ConfigureAwait(false);
        return OperationResult.Success(new ManagedUserPage(users.Select(Display).ToArray(), page, count));
    }
    public async Task<OperationResult<ManagedUser>> GetAsync(int actor, int id, CancellationToken ct)
    {
        if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<ManagedUser>();
        var user = await Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
        return user is null ? Fail<ManagedUser>(ErrorCodes.NotFound, "El usuario no existe. Actualice la lista.") : OperationResult.Success(Display(user));
    }
    public async Task<OperationResult<ManagedUser>> SaveAsync(int actor, int? id, SaveUserRequest request, CancellationToken ct)
    {
        // Avoid expensive hashing and account validation for unauthorized callers.
        if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<ManagedUser>();
        var email = identifiers.Normalize(request.Email);
        if (!email.IsValid) return Fail<ManagedUser>(ErrorCodes.ValidationError, email.Error!);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100 || request.RoleId <= 0 || request.DepartmentId <= 0)
            return Fail<ManagedUser>(ErrorCodes.ValidationError, "Indique nombre (hasta 100 caracteres), rol y departamento válidos.");
        if (id is null && string.IsNullOrEmpty(request.Password) || request.Password is not null && request.Password.Length is < 10 or > 128)
            return Fail<ManagedUser>(ErrorCodes.ValidationError, "La contraseña debe tener entre 10 y 128 caracteres; es obligatoria al crear la cuenta.");
        if (request.Permissions is null || request.Permissions.Count > 200 || request.Permissions.Any(string.IsNullOrWhiteSpace)
            || request.Permissions.Distinct(StringComparer.Ordinal).Count() != request.Permissions.Count)
            return Fail<ManagedUser>(ErrorCodes.ValidationError, "Seleccione permisos válidos sin duplicados.");
        var hash = request.Password is null ? null : passwords.Hash(request.Password);
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
                if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<ManagedUser>();
                var user = id is null ? null : await Users.SingleOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
                if (id is not null && user is null) return Fail<ManagedUser>(ErrorCodes.NotFound, "El usuario no existe. Actualice la lista.");
                var before = user is null ? null : Display(user);
                if (before is not null && before.Version != request.Version) return Conflict();
                var role = await db.Roles.SingleOrDefaultAsync(r => r.Id == request.RoleId, ct).ConfigureAwait(false);
                var department = await db.Departments.SingleOrDefaultAsync(d => d.Id == request.DepartmentId, ct).ConfigureAwait(false);
                if (role is null || department is null) return Fail<ManagedUser>(ErrorCodes.ValidationError, "El rol o departamento ya no existe. Actualice los catálogos.");
                if (actor == id && (!request.IsActive || role.Name != "Administrador"))
                    return Fail<ManagedUser>(ErrorCodes.ValidationError, "No puede archivar su propia cuenta ni quitarse el rol Administrador.");
                if (user?.IsActive == true && user.Role?.Name == "Administrador" && (!request.IsActive || role.Name != "Administrador")
                    && !await db.Users.AnyAsync(u => u.Id != id && u.IsActive && u.Role != null && u.Role.Name == "Administrador", ct).ConfigureAwait(false))
                    return Fail<ManagedUser>(ErrorCodes.ValidationError, "Debe conservar al menos un administrador activo.");
#pragma warning disable CA1304, CA1311, CA1862 // SQL LOWER, including existing mixed-case legacy emails.
                if (await db.Users.AnyAsync(u => u.Email.ToLower() == email.Email && (id == null || u.Id != id), ct).ConfigureAwait(false))
#pragma warning restore CA1304, CA1311, CA1862
                    return Fail<ManagedUser>(ErrorCodes.Conflict, "Ya existe una cuenta con ese correo, incluso entre los archivados.");
                var editable = UserModuleCatalog.All.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
                var existing = user?.Permissions.Select(p => p.Key).ToHashSet(StringComparer.Ordinal) ?? [];
                // Preserve all keys outside this module, including native supply permissions and future legacy keys.
                if (request.Permissions.Any(p => !editable.Contains(p) && !existing.Contains(p))
                    || existing.Any(p => !editable.Contains(p) && !request.Permissions.Contains(p, StringComparer.Ordinal)))
                    return Fail<ManagedUser>(ErrorCodes.ValidationError, "Los permisos externos a este módulo deben conservarse. Los de Suministros se editan en Gestión de permisos.");
                var at = clock.GetUtcNow();
                if (user is null)
                {
                    user = User.Create(request.Name, email.Email!, hash!, request.IsActive, role, department, DateTime.SpecifyKind(at.UtcDateTime, DateTimeKind.Unspecified));
                    db.Users.Add(user);
                    await db.SaveChangesAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    user.UpdateProfile(request.Name, email.Email!, role, department, request.IsActive);
                    if (hash is not null) user.ReplacePasswordHash(hash);
                }
                db.UserPermissionGrants.RemoveRange(user.Permissions.Where(p => editable.Contains(p.Key) && !request.Permissions.Contains(p.Key, StringComparer.Ordinal)));
                foreach (var key in request.Permissions.Where(p => !existing.Contains(p))) db.UserPermissionGrants.Add(new(user.Id, key));
                // Password resets and security changes invalidate existing C# sessions atomically.
                if (before is not null && (hash is not null || before.IsActive != request.IsActive || before.Email != email.Email
                    || before.RoleId != role.Id || before.DepartmentId != department.Id || !existing.SetEquals(request.Permissions)))
                {
                    var sessions = await db.AuthSessions.Where(s => s.UserId == user.Id && s.RevokedAt == null).ToArrayAsync(ct).ConfigureAwait(false);
                    foreach (var session in sessions) session.Revoke(at, "user_administration_changed");
                }
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                // Reload to include inserted/deleted permission rows in the confirmed result and concurrency version.
                db.ChangeTracker.Clear();
                var after = Display(await Users.SingleAsync(u => u.Id == user.Id, ct).ConfigureAwait(false));
                var action = before is null ? "Creado" : before.IsActive && !after.IsActive ? "Archivado" : !before.IsActive && after.IsActive ? "Reactivado" : "Actualizado";
                db.Add(new UserAdministrationAudit { Id = Guid.NewGuid(), UserId = after.Id, ActorUserId = actor, At = at, Action = action,
                    Before = before is null ? null : JsonSerializer.Serialize(before with { Version = string.Empty }, Json),
                    After = JsonSerializer.Serialize(after with { Version = string.Empty }, Json), PasswordChanged = hash is not null });
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return OperationResult.Success(after);
            }).ConfigureAwait(false);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Fail<ManagedUser>(ErrorCodes.Conflict, "Ya existe esa cuenta. Actualice la lista antes de reintentar."); }
        catch (Exception e) when (e is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }
            || e is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } })
        { return Conflict(); }
    }
    public async Task<OperationResult<ManagedUser>> ArchiveAsync(int actor, int id, string version, CancellationToken ct)
    {
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct).ConfigureAwait(false);
            if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<ManagedUser>();
            if (actor == id) return Fail<ManagedUser>(ErrorCodes.ValidationError, "No puede archivar su propia cuenta.");
            var user = await Users.SingleOrDefaultAsync(u => u.Id == id, ct).ConfigureAwait(false);
            if (user is null) return Fail<ManagedUser>(ErrorCodes.NotFound, "El usuario no existe. Actualice la lista.");
            var before = Display(user);
            if (before.Version != version) return Conflict();
            if (!user.IsActive) return OperationResult.Success(before);
            // An authorized active administrator other than the target is already required above.
            user.Archive();
            var at = clock.GetUtcNow();
            var sessions = await db.AuthSessions.Where(s => s.UserId == id && s.RevokedAt == null).ToArrayAsync(ct).ConfigureAwait(false);
            foreach (var session in sessions) session.Revoke(at, "user_archived");
            var after = Display(user);
            db.Add(new UserAdministrationAudit { Id = Guid.NewGuid(), UserId = id, ActorUserId = actor, At = at, Action = "Archivado",
                Before = JsonSerializer.Serialize(before with { Version = string.Empty }, Json),
                After = JsonSerializer.Serialize(after with { Version = string.Empty }, Json) });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return OperationResult.Success(after);
        }).ConfigureAwait(false);
    }
    public async Task<OperationResult<UserAdministrationHistoryPage>> HistoryAsync(int actor, int id, int page, CancellationToken ct)
    {
        if (!await IsAdmin(actor, ct).ConfigureAwait(false)) return Denied<UserAdministrationHistoryPage>();
        if (!await db.Users.AnyAsync(u => u.Id == id, ct).ConfigureAwait(false)) return Fail<UserAdministrationHistoryPage>(ErrorCodes.NotFound, "El usuario no existe.");
        page = Math.Clamp(page, 1, 100000);
        var query = db.Set<UserAdministrationAudit>().AsNoTracking().Where(a => a.UserId == id);
        var count = await query.CountAsync(ct).ConfigureAwait(false);
        var items = await query.OrderByDescending(a => a.At).ThenBy(a => a.Id).Skip((page - 1) * 30).Take(30)
            .Join(db.Users, a => a.ActorUserId, u => u.Id, (a, u) => new UserAdministrationHistory(a.Id, a.Action, u.Name, a.At, a.Before, a.After, a.PasswordChanged))
            .ToArrayAsync(ct).ConfigureAwait(false);
        return OperationResult.Success(new UserAdministrationHistoryPage(items, page, count));
    }
}
