using Lims.Contracts.Users;
using Lims.Desktop.Http;

namespace Lims.Desktop.VisualHarness;

internal sealed class FixtureUsersApi : IUserAdministrationApiClient
{
    private readonly List<ManagedUser> _users = CreateUsers();
    private static List<ManagedUser> CreateUsers()
    {
        List<ManagedUser> users = [
        new(84, "Ana López", "ana.lopez@intertek.com", 2, "Analista", 1, "Laboratorio Analítico", true, new(2026, 1, 1), ["report_list", "planning.view"], "fixture-84"),
        new(85, "Carlos Méndez", "carlos.mendez@intertek.com", 2, "Analista", 2, "Laboratorio Químico", true, new(2026, 1, 1), ["programacion_quimica"], "fixture-85"),
        new(86, "Usuario archivado", "archived@intertek.com", 2, "Analista", 1, "Laboratorio Analítico", false, new(2026, 1, 1), [], "fixture-86")];
        string[] names = ["Daniela Morales", "Diego Herrera", "Elena Castro", "Gabriel Ruiz", "Isabel Torres", "Javier Soto", "Laura Medina", "Luis Pérez", "María Ríos", "Miguel Vargas", "Natalia Reyes", "Pablo García", "Paula Romero"];
        for (var i = 0; i < 65; i++)
        {
            var id = 200 + i;
            var department = i % 3 + 1;
            users.Add(new(id, names[i % names.Length] + (i >= names.Length ? $" {i / names.Length + 1}" : ""), $"equipo.{id}@ejemplo.test",
                i % 7 == 0 ? 1 : 2, i % 7 == 0 ? "Administrador" : "Analista", department,
                department switch { 1 => "Laboratorio Analítico", 2 => "Laboratorio Químico", _ => "Laboratorio Físico" },
                true, new(2026, 1, i % 28 + 1), ["planning.view", "planning.review", "report_list"], $"fixture-{id}"));
        }
        return users;
    }
    private static Task<ApiCallResult<T>> Ok<T>(T value) => Task.FromResult(new ApiCallResult<T>(true, value, null, 200));
    public Task<ApiCallResult<UserAdministrationOptions>> OptionsAsync(CancellationToken ct = default) => Ok(new UserAdministrationOptions([new(1, "Administrador"), new(2, "Analista")], [new(1, "Laboratorio Analítico"), new(2, "Laboratorio Químico"), new(3, "Laboratorio Físico")], UserModuleCatalog.All));
    public Task<ApiCallResult<ManagedUserPage>> ListAsync(string? search, string status, int page, CancellationToken ct = default)
    {
        var rows = _users.Where(u => status == "all" || u.IsActive == (status == "active"))
            .Where(u => string.IsNullOrWhiteSpace(search) || u.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || u.Email.Contains(search, StringComparison.OrdinalIgnoreCase) || u.Role.Contains(search, StringComparison.OrdinalIgnoreCase) || u.Department.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        return Ok(new ManagedUserPage(rows.Skip((page - 1) * 50).Take(50).ToArray(), page, rows.Length));
    }
    public Task<ApiCallResult<ManagedUser>> GetAsync(int id, CancellationToken ct = default) => Ok(_users.Single(u => u.Id == id));
    public Task<ApiCallResult<ManagedUser>> SaveAsync(int? id, SaveUserRequest request, CancellationToken ct = default)
    {
        var user = new ManagedUser(id ?? 100 + _users.Count, request.Name, request.Email, request.RoleId, request.RoleId == 1 ? "Administrador" : "Analista",
            request.DepartmentId, request.DepartmentId switch { 1 => "Laboratorio Analítico", 2 => "Laboratorio Químico", _ => "Laboratorio Físico" }, request.IsActive, new(2026, 1, 1), request.Permissions, Guid.NewGuid().ToString());
        _users.RemoveAll(u => u.Id == id); _users.Add(user); return Ok(user);
    }
    public Task<ApiCallResult<ManagedUser>> ArchiveAsync(int id, string version, CancellationToken ct = default)
    {
        var index = _users.FindIndex(u => u.Id == id); _users[index] = _users[index] with { IsActive = false, Version = Guid.NewGuid().ToString() }; return Ok(_users[index]);
    }
    public Task<ApiCallResult<UserAdministrationHistoryPage>> HistoryAsync(int id, int page, CancellationToken ct = default) => Ok(new UserAdministrationHistoryPage([], page, 0));
}
