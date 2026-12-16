using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;
using Lims.Infrastructure.Planning;
using Npgsql;
using NpgsqlTypes;

namespace Lims.Infrastructure.DailyProgramming;

public sealed class DailyProgrammingUnavailableException(string message) : Exception(message);
public sealed class DailyProgrammingAccessException(string message) : Exception(message);

public sealed partial class DailyProgrammingStore(PlanningDatabase database, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string Encode(object? value) => JsonSerializer.Serialize(value, Json);
    private static T Decode<T>(string value) => JsonSerializer.Deserialize<T>(value, Json)
        ?? throw new PlanningValidationException("Datos de programación incompletos.");
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Encode(value))));
    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset? Stamp(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
    private static string Normalize(string value) => string.Join(' ', value.Trim().ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string Reason(string? value) => value?.Trim() is { Length: >= 3 and <= 2000 } text ? text
        : throw new PlanningValidationException("Escriba un motivo de 3 a 2000 caracteres.");
    private static void ValidateDay(DateOnly day)
    {
        if (day.Year is < 2020 or > 2100) throw new PlanningValidationException("Seleccione una fecha válida de programación.");
    }
    private static NpgsqlCommand Cmd(NpgsqlConnection c, NpgsqlTransaction tx, string sql, params (string Key, object? Value)[] args)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (key, value) in args)
        {
            var p = new NpgsqlParameter(key, value ?? DBNull.Value);
            if (value is null) p.NpgsqlDbType = NpgsqlDbType.Text;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }
    private static async Task Exec(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] args)
    {
        await using var cmd = Cmd(c, tx, sql, args);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
    private static async Task<object?> Scalar(NpgsqlConnection c, NpgsqlTransaction tx, string sql, CancellationToken ct, params (string, object?)[] args)
    {
        await using var cmd = Cmd(c, tx, sql, args);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }
    private static async Task RequireSchema(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        var ready = await Scalar(c, tx, """
            SELECT bool_and(to_regclass('planning.'||name) IS NOT NULL)
            FROM unnest(ARRAY['daily_days','daily_rules','daily_items','daily_assignments','daily_events','daily_requests']) name
            """, ct).ConfigureAwait(false);
        if (ready is not true) throw new DailyProgrammingUnavailableException(
            "Falta instalar Programación diaria en la base de Planning. El administrador debe ejecutar scripts/daily-programming/20261215_01_daily_programming.sql y actualizar la API.");
    }
    private async Task<T> Mutate<T>(Guid request, int actor, object input,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> operation, CancellationToken ct)
    {
        if (request == Guid.Empty) throw new PlanningValidationException("La operación requiere una identidad de solicitud.");
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        // All daily writes use this lock; requests are replayed before checking stale versions.
        await Scalar(c, tx, "SELECT pg_advisory_xact_lock(20261215,1)", ct).ConfigureAwait(false);
        var hash = Hash(input);
        await using (var cmd = Cmd(c, tx, "SELECT actor_id,fingerprint,response::text FROM planning.daily_requests WHERE id=@id", ("id", request)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        if (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            if (r.GetInt32(0) != actor || r.GetString(1) != hash) throw new PlanningConflictException("Esta solicitud ya se utilizó con otro contenido o usuario.");
            return Decode<T>(r.GetString(2));
        }
        var result = await operation(c, tx).ConfigureAwait(false);
        await Exec(c, tx, "INSERT INTO planning.daily_requests(id,actor_id,fingerprint,response) VALUES(@id,@actor,@hash,@response::jsonb)", ct,
            ("id", request), ("actor", actor), ("hash", hash), ("response", Encode(result))).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return result;
    }
    private static Task Event(NpgsqlConnection c, NpgsqlTransaction tx, Guid? item, DateOnly? day,
        string action, int actor, string reason, object? before, object? after, CancellationToken ct) => Exec(c, tx, """
            INSERT INTO planning.daily_events(id,item_id,day,action,actor_id,reason,before_value,after_value)
            VALUES(@id,@item::uuid,@day::date,@action,@actor,@reason,@before::jsonb,@after::jsonb)
            """, ct, ("id", Guid.NewGuid()), ("item", item), ("day", day), ("action", action), ("actor", actor),
            ("reason", reason), ("before", Encode(before)), ("after", Encode(after)));

    public async Task<IReadOnlyList<DailyRule>> RulesAsync(CancellationToken ct)
    {
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        return await ReadRules(c, tx, ct).ConfigureAwait(false);
    }
    public async Task<IReadOnlyList<string>> AssignmentTestsAsync(CancellationToken ct)
    {
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        // Names come from eligible LIMS work and confirmed rules, never from a hardcoded web catalogue.
        // Assignment selection does not need rows, closure counts or daily synchronization.
        var source = await PendingPhysicalSource(c, tx, ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, tx, source.Prefix + "SELECT DISTINCT coalesce(x.equivalence,x.original_test) AS test" + source.From +
            " UNION SELECT test FROM planning.daily_rules", source.Args);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var tests = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) tests.Add(Normalize(reader.GetString(0)));
        return tests.Order(StringComparer.Ordinal).ToArray();
    }
    private static async Task<List<DailyRule>> ReadRules(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = Cmd(c, tx, "SELECT r.id,r.test,r.technician_id,a.nombre,r.category,r.active,r.version FROM planning.daily_rules r JOIN planning.actors a ON a.id=r.technician_id ORDER BY r.test,r.technician_id");
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<DailyRule> items = [];
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(new(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt64(6)));
        return items;
    }
    public Task<DailyRule> SaveRuleAsync(DailyRuleEdit edit, int actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(edit.Test) || edit.Test.Length > 250 || edit.TechnicianId <= 0 || edit.Category is not ("Color" or "Group"))
            throw new PlanningValidationException("Indique prueba, usuario del LIMS y grupo o color.");
        var reason = Reason(edit.Reason);
        return Mutate(edit.RequestId, actor, edit, (c, tx) => SaveRuleCore(c, tx, edit.Id, edit.Version,
            edit.Test, edit.TechnicianId, edit.Category, edit.Active, actor, reason, ct), ct);
    }
    public async Task<DailyUserRule> SaveUserRuleAsync(DailyUserRuleEdit edit, int actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(edit.Test) || edit.Test.Length > 250 || edit.TechnicianId <= 0)
            throw new PlanningValidationException("Indique la prueba y el usuario.");
        var reason = Reason(edit.Reason);
        var result = await Mutate(edit.RequestId, actor, edit, (c, tx) => SaveRuleCore(c, tx, edit.Id,
            edit.Version, edit.Test, edit.TechnicianId, null, edit.Active, actor, reason, ct), ct).ConfigureAwait(false);
        return new(result.Id, result.Test, result.TechnicianId, result.Technician, result.Active, result.Version);
    }
    private static async Task<DailyRule> SaveRuleCore(NpgsqlConnection c, NpgsqlTransaction tx, Guid? id,
        long version, string test, int technicianId, string? category, bool active, int actor, string reason, CancellationToken ct)
    {
            var rules = await ReadRules(c, tx, ct).ConfigureAwait(false);
            var old = rules.SingleOrDefault(r => r.Id == id);
            if (id is not null && (old is null || old.Version != version)) throw new PlanningConflictException("La asignación cambió. Actualice antes de guardar.");
            if (rules.Any(r => r.Id != id && r.Test == Normalize(test) && r.TechnicianId == technicianId))
                throw new PlanningConflictException("Esta prueba ya tiene una asignación para el usuario. Actualice para consultar o restaurar la relación existente.");
            var name = await Scalar(c, tx, "SELECT nombre FROM planning.actors WHERE id=@actor", ct, ("actor", technicianId)).ConfigureAwait(false) as string
                ?? throw new PlanningValidationException("El técnico no está registrado en el directorio del LIMS.");
            // Keep the original classification solely for compatibility with historical records.
            // It no longer participates in a user's assignment workflow.
            var saved = new DailyRule(old?.Id ?? Guid.NewGuid(), Normalize(test), technicianId, name, category ?? old?.Category ?? "Group", active, (old?.Version ?? -1) + 1);
            await Exec(c, tx, """
                INSERT INTO planning.daily_rules VALUES(@id,@test,@technician,@category,@active,@version)
                ON CONFLICT(id) DO UPDATE SET test=EXCLUDED.test,technician_id=EXCLUDED.technician_id,
                  category=EXCLUDED.category,active=EXCLUDED.active,version=EXCLUDED.version
                """, ct, ("id", saved.Id), ("test", saved.Test), ("technician", saved.TechnicianId),
                ("category", saved.Category), ("active", saved.Active), ("version", saved.Version)).ConfigureAwait(false);
            await Event(c, tx, null, null, "AssignmentChanged", actor, reason, old, saved, ct).ConfigureAwait(false);
            return saved;
    }
    public async Task<IReadOnlyList<DailyLegacyAssignment>> LegacyAssignmentsAsync(CancellationToken ct)
    {
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        List<DailyLegacyAssignment> result = [];
        foreach (var (table, category) in new[] { ("tecnicos_pruebas", "Group"), ("color_tecnicos", "Color") })
        {
            if (await Scalar(c, tx, "SELECT to_regclass(@table)::text", ct, ("table", "public." + table)).ConfigureAwait(false) is not string) continue;
            // Only these two fixed table names can be interpolated. Read-only suggestions, never inferred identities.
            await using var cmd = Cmd(c, tx, "SELECT prueba,tecnico FROM public." + table + " ORDER BY prueba,tecnico");
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                foreach (var technician in Normalize(r.GetString(1)).Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (category == "Group" && technician is "JAQUELINE" or "KARLA" or "ROMEL") continue;
                    result.Add(new(Normalize(r.GetString(0)), technician, category));
                }
            }
        }
        return result;
    }
}
