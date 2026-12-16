using System.Data;
using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;
using Npgsql;

namespace Lims.Infrastructure.DailyProgramming;

public sealed partial class DailyProgrammingStore
{
    public async Task<DailyPage> QueryAsync(DailyQuery q, int actor, bool canAll, bool canMark, bool canManage, CancellationToken ct)
    {
        ValidateDay(q.Day);
        if (q.Page < 1 || q.Page > 100000 || q.PageSize is < 1 or > 200 || q.Search?.Length > 200 ||
            q.Category is not (null or "" or "Color" or "Group") || q.State is not (null or "" or "Pending" or "Prepared" or "Completed" or "Overdue" or "Retired"))
            throw new PlanningValidationException("Los filtros de programación están fuera de límites.");
        if (!canAll && q.TechnicianId is not null && q.TechnicianId != actor) throw new DailyProgrammingAccessException("Solo puede consultar su programación.");
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        var projection = await Synchronize(c, tx, q.Day, actor, ct).ConfigureAwait(false);
        DateTimeOffset? published = null; string? publisher = null; long revision = 0;
        await using (var cmd = Cmd(c, tx, "SELECT d.published_at,a.nombre,d.revision FROM planning.daily_days d JOIN planning.actors a ON a.id=d.published_by WHERE day=@day", ("day", q.Day)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            if (await r.ReadAsync(ct).ConfigureAwait(false)) { published = r.GetFieldValue<DateTimeOffset>(0); publisher = r.GetString(1); revision = r.GetInt64(2); }
        // Synchronize already resolved current central eligibility and closure.
        // Reuse that projection instead of repeating all source/closure queries.
        var source = projection.Items.Select(item => item.ExecutionId).ToHashSet();
        var technician = canAll ? q.TechnicianId : actor;
        List<DailyRow> rows = [];
        await using (var cmd = Cmd(c, tx, """
            SELECT i.id,i.execution_id,i.job,i.test,i.due_date,i.service,i.closing_candidate,i.prepared,i.completed,
              i.retired,i.version,p.nombre,i.prepared_at,d.nombre,i.completed_at,
              (SELECT jsonb_agg(jsonb_build_object('technicianId',a.technician_id,'name',u.nombre,'category',a.category,'active',a.active) ORDER BY u.nombre)::text
               FROM planning.daily_assignments a JOIN planning.actors u ON u.id=a.technician_id WHERE a.item_id=i.id),
              (SELECT count(*)::int FROM planning.daily_events h WHERE h.item_id=i.id AND h.action='Comment'),
              e.in_date,x.execution_type
            FROM planning.daily_items i LEFT JOIN planning.actors p ON p.id=i.prepared_by
              LEFT JOIN planning.actors d ON d.id=i.completed_by
              JOIN planning.executions x ON x.id=i.execution_id JOIN planning.episodes e ON e.id=x.episode_id
            WHERE i.day=@day AND EXISTS(SELECT 1 FROM planning.daily_assignments a WHERE a.item_id=i.id
              AND (@technician::int IS NULL OR a.technician_id=@technician::int)
              AND (a.active OR @include_retired)
              AND (@category='' OR a.category=@category))
            ORDER BY i.completed,i.due_date NULLS LAST,i.job,i.test,i.id
            """, ("day", q.Day), ("technician", technician), ("category", q.Category ?? ""), ("include_retired", q.State == "Retired")))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var assignments = Decode<DailyAssignment[]>(r.GetString(15));
            var complete = r.GetBoolean(8);
            var retired = r.GetBoolean(9) || !source.Contains(r.GetGuid(1));
            var due = r.IsDBNull(4) ? (DateOnly?)null : r.GetFieldValue<DateOnly>(4);
            rows.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), due, Text(r, 5), r.GetBoolean(6),
                due < q.Day, r.GetBoolean(7), complete, retired, r.GetInt64(10), Text(r, 11), Stamp(r, 12), Text(r, 13), Stamp(r, 14), assignments,
                canMark && !retired && (canManage || assignments.Any(a => a.Active && a.TechnicianId == actor)), r.GetInt32(16),
                r.IsDBNull(17) ? null : r.GetFieldValue<DateOnly>(17), Text(r, 18)));
        }
        var visible = rows.Where(r => !r.Retired).ToArray();
        var summary = new DailySummary(visible.Length, visible.Count(r => !r.Completed), visible.Count(r => r.Prepared && !r.Completed),
            visible.Count(r => r.Completed), visible.Count(r => r.Overdue && !r.Completed), rows.Count(r => r.Retired));
        var team = rows.Where(r => !r.Retired).SelectMany(r => r.Assignments.Where(a => a.Active && (canAll || a.TechnicianId == actor))
            .Select(a => (Row: r, Assignment: a))).GroupBy(x => x.Assignment.TechnicianId).Select(g =>
                new DailyTeam(g.Key, g.First().Assignment.Name, g.Count(), g.Count(x => x.Row.Prepared && !x.Row.Completed),
                    g.Count(x => x.Row.Completed), g.Count(x => x.Row.Overdue && !x.Row.Completed))).OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();
        var filtered = rows.Where(r => q.State switch
        {
            "Pending" => !r.Completed && !r.Retired,
            "Prepared" => r.Prepared && !r.Completed && !r.Retired,
            "Completed" => r.Completed && !r.Retired,
            "Overdue" => r.Overdue && !r.Completed && !r.Retired,
            "Retired" => r.Retired,
            _ => !r.Retired
        }).Where(r => string.IsNullOrWhiteSpace(q.Search) ||
            string.Join(' ', r.Job, r.Test, r.Service, string.Join(' ', r.Assignments.Select(a => a.Name))).Contains(q.Search.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new(filtered.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToArray(), filtered.Length, q.Page, q.PageSize,
            summary, team, published, publisher, revision, clock.GetUtcNow(), canManage, canAll,
            canAll ? projection.Unassigned : 0, canAll ? projection.UnassignedTests : [], canAll ? projection.IncompleteDigitization : 0);
    }
    private static async Task CheckAccess(NpgsqlConnection c, NpgsqlTransaction tx, Guid item, int actor, bool canAll, bool active, CancellationToken ct)
    {
        if (await Scalar(c, tx, """
            SELECT EXISTS(SELECT 1 FROM planning.daily_items i WHERE i.id=@id AND
              (@all OR EXISTS(SELECT 1 FROM planning.daily_assignments a WHERE a.item_id=i.id AND a.technician_id=@actor AND (NOT @active OR a.active))))
            """, ct, ("id", item), ("actor", actor), ("all", canAll), ("active", active)).ConfigureAwait(false) is not true)
            throw new DailyProgrammingAccessException("No tiene acceso a esta asignación.");
    }
    public async Task<IReadOnlyList<DailyEvent>> EventsAsync(DateOnly day, Guid? item, int actor, bool canAll, CancellationToken ct)
    {
        ValidateDay(day);
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        if (item is Guid id) await CheckAccess(c, tx, id, actor, canAll, false, ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, tx, """
            SELECT e.id,e.item_id,e.action,a.nombre,e.at,e.reason,e.before_value::text,e.after_value::text
            FROM planning.daily_events e JOIN planning.actors a ON a.id=e.actor_id
            WHERE e.day=@day AND (@item::uuid IS NULL OR e.item_id=@item::uuid)
              AND (@all OR EXISTS(SELECT 1 FROM planning.daily_assignments s WHERE s.item_id=e.item_id AND s.technician_id=@actor))
            ORDER BY e.at DESC,e.id DESC LIMIT 500
            """, ("day", day), ("item", item), ("all", canAll), ("actor", actor));
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<DailyEvent> events = [];
        while (await r.ReadAsync(ct).ConfigureAwait(false)) events.Add(new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetGuid(1),
            r.GetString(2), r.GetString(3), r.GetFieldValue<DateTimeOffset>(4), r.GetString(5), r.GetString(6), r.GetString(7)));
        return events;
    }
}
