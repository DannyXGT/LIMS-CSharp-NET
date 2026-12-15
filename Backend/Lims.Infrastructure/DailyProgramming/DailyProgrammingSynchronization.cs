using Npgsql;
using Lims.Contracts.DailyProgramming;

namespace Lims.Infrastructure.DailyProgramming;

public sealed partial class DailyProgrammingStore
{
    // This is a projection of central Planning data, never a new source of eligibility.
    // Synchronizing a read must not check Report List, close a JOB, or reset laboratory marks.
    private static async Task<DailyPreview> Synchronize(NpgsqlConnection c, NpgsqlTransaction tx, DateOnly day, int actor, CancellationToken ct)
    {
        await Scalar(c, tx, "SELECT pg_advisory_xact_lock(20261215,1)", ct).ConfigureAwait(false);
        var preview = await Preview(c, tx, day, ct).ConfigureAwait(false);
        if (preview.Items.Count == 0 && !preview.HasPublishedPlan) return preview;
        await Exec(c, tx, "INSERT INTO planning.daily_days(day,published_by) VALUES(@day,@actor) ON CONFLICT(day) DO NOTHING",
            ct, ("day", day), ("actor", actor)).ConfigureAwait(false);
        var payload = Encode(preview.Items);
        // Capture affected identity/version history before applying the projection.
        var before = new Dictionary<Guid, string>();
        await using (var cmd = Cmd(c, tx, "SELECT id,to_jsonb(i)::text FROM planning.daily_items i WHERE day=@day", ("day", day)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await r.ReadAsync(ct).ConfigureAwait(false)) before.Add(r.GetGuid(0), r.GetString(1));
        var changed = new HashSet<Guid>();
        const string incoming = """
            WITH incoming AS (SELECT * FROM jsonb_to_recordset(@items::jsonb) AS s(
              "executionId" uuid,job text,test text,"dueDate" date,service text,"closingCandidate" boolean,assignments jsonb))
            """;
        await using (var cmd = Cmd(c, tx, incoming + """
            INSERT INTO planning.daily_items AS i(id,day,execution_id,job,test,due_date,service,closing_candidate,
              prepared,prepared_by,prepared_at,completed,completed_by,completed_at)
            SELECT gen_random_uuid(),@day,s."executionId",s.job,s.test,s."dueDate",s.service,s."closingCandidate",
              coalesce(previous.prepared,false),previous.prepared_by,previous.prepared_at,
              coalesce(previous.completed,false),previous.completed_by,previous.completed_at
            FROM incoming s LEFT JOIN LATERAL(
              SELECT p.prepared,p.prepared_by,p.prepared_at,p.completed,p.completed_by,p.completed_at
              FROM planning.daily_items p WHERE p.execution_id=s."executionId" ORDER BY p.day DESC LIMIT 1
            ) previous ON true
            ON CONFLICT(day,execution_id) DO UPDATE SET retired=false,job=EXCLUDED.job,test=EXCLUDED.test,
              due_date=EXCLUDED.due_date,service=EXCLUDED.service,closing_candidate=EXCLUDED.closing_candidate,version=i.version+1
            WHERE i.retired OR (i.job,i.test,i.due_date,i.service,i.closing_candidate) IS DISTINCT FROM
              (EXCLUDED.job,EXCLUDED.test,EXCLUDED.due_date,EXCLUDED.service,EXCLUDED.closing_candidate)
            RETURNING id
            """, ("items", payload), ("day", day)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await r.ReadAsync(ct).ConfigureAwait(false)) changed.Add(r.GetGuid(0));
        var assignmentsChanged = new HashSet<Guid>();
        const string assigned = """
            ,desired AS (SELECT i.id AS item_id,a."technicianId" AS technician_id,a.category
              FROM incoming s JOIN planning.daily_items i ON i.execution_id=s."executionId" AND i.day=@day
              CROSS JOIN LATERAL jsonb_to_recordset(s.assignments) AS a("technicianId" integer,category text))
            """;
        await using (var cmd = Cmd(c, tx, incoming + assigned + """
            UPDATE planning.daily_assignments a SET active=false
            WHERE a.active AND EXISTS(SELECT 1 FROM planning.daily_items i WHERE i.id=a.item_id AND i.day=@day)
              AND NOT EXISTS(SELECT 1 FROM desired d WHERE d.item_id=a.item_id AND d.technician_id=a.technician_id)
            RETURNING a.item_id
            """, ("items", payload), ("day", day)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await r.ReadAsync(ct).ConfigureAwait(false)) assignmentsChanged.Add(r.GetGuid(0));
        await using (var cmd = Cmd(c, tx, incoming + assigned + """
            INSERT INTO planning.daily_assignments AS a(item_id,technician_id,category,active)
            SELECT item_id,technician_id,category,true FROM desired
            ON CONFLICT(item_id,technician_id) DO UPDATE SET active=true,category=EXCLUDED.category
            WHERE NOT a.active OR a.category<>EXCLUDED.category RETURNING item_id
            """, ("items", payload), ("day", day)))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await r.ReadAsync(ct).ConfigureAwait(false)) assignmentsChanged.Add(r.GetGuid(0));
        await Exec(c, tx, "UPDATE planning.daily_items SET version=version+1 WHERE id=ANY(@ids)", ct,
            ("ids", assignmentsChanged.Where(id => !changed.Contains(id)).ToArray())).ConfigureAwait(false);
        changed.UnionWith(assignmentsChanged);
        var retired = new HashSet<Guid>();
        await using (var cmd = Cmd(c, tx, """
            UPDATE planning.daily_items SET retired=true,version=version+1
            WHERE day=@day AND NOT retired AND NOT(execution_id=ANY(@ids)) RETURNING id
            """, ("day", day), ("ids", preview.Items.Select(i => i.ExecutionId).ToArray())))
        await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await r.ReadAsync(ct).ConfigureAwait(false)) retired.Add(r.GetGuid(0));
        changed.UnionWith(retired);
        if (changed.Count == 0) return preview; // Polls with no source changes do not invalidate optimistic versions or add audit noise.
        await using (var cmd = Cmd(c, tx, "SELECT id,to_jsonb(i)::text FROM planning.daily_items i WHERE id=ANY(@ids)", ("ids", changed.ToArray())))
        {
            var after = new Dictionary<Guid, string>();
            await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                while (await r.ReadAsync(ct).ConfigureAwait(false)) after.Add(r.GetGuid(0), r.GetString(1));
            foreach (var (id, value) in after)
                await Event(c, tx, id, day, retired.Contains(id) ? "Retired" : before.ContainsKey(id) ? "Reconciled" : "Scheduled", actor,
                    "Sincronización automática desde Consulta de Jobs, Report List y asignaciones; el usuario solo consultó la programación.",
                    before.TryGetValue(id, out var previous) ? Decode<System.Text.Json.JsonElement>(previous) : null,
                    Decode<System.Text.Json.JsonElement>(value), ct).ConfigureAwait(false);
        }
        await Exec(c, tx, "UPDATE planning.daily_days SET revision=revision+1,published_at=now(),published_by=@actor WHERE day=@day",
            ct, ("day", day), ("actor", actor)).ConfigureAwait(false);
        return preview;
    }
}
