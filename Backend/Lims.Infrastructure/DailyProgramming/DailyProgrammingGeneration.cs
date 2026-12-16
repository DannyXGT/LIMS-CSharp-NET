using System.Data;
using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;
using Lims.Infrastructure.Planning;
using Npgsql;

namespace Lims.Infrastructure.DailyProgramming;

public sealed partial class DailyProgrammingStore
{
    private sealed record SourceRow(Guid Id, string Job, string Test, DateOnly? Due, string? Service, bool Closing, DateOnly? InDate, string? ExecutionType);
    private static async Task<(string Prefix, string From, (string, object?)[] Args)> PendingPhysicalSource(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct)
    {
        var source = await PostgresPlanningStore.PhysicalSource(c, tx, ct).ConfigureAwait(false);
        var from = " FROM planning.episodes e JOIN " + source.Executions + " x ON x.episode_id=e.id " + source.Join +
            " LEFT JOIN planning.job_controls jc ON jc.job=upper(trim(e.job)) WHERE " + source.Active +
            " AND nullif(trim(x.equivalence),'') IS NOT NULL AND upper(trim(x.equivalence))<>'SIN EQUIVALENCIA'" +
            " AND upper(trim(coalesce(x.laboratory,'')))='PHYSICAL' AND (x.digitized_at IS NULL OR x.tested_on IS NULL)";
        return (source.Prefix, from, source.Args);
    }
    private static async Task<(List<SourceRow> Rows, int Incomplete)> Sources(NpgsqlConnection c, NpgsqlTransaction tx, CancellationToken ct, DateOnly? day = null)
    {
        var source = await PendingPhysicalSource(c, tx, ct).ConfigureAwait(false);
        var from = source.From;
        var args = source.Args.Concat(new (string, object?)[] { ("daily_day", day) }).ToArray();
        // Ordinary admissions enter the next calendar day; unchecked older work carries over.
        // Repeat executions are explicitly sent back to the lab and enter immediately.
        var dateFilter = " AND (@daily_day::date IS NULL OR e.in_date<@daily_day::date OR x.execution_type IN ('Reprocess:v1','Reanalysis:v1','Revalidation:v1'))";
        var incomplete = Convert.ToInt32(await Scalar(c, tx, source.Prefix + " SELECT count(*)::int" + from +
            dateFilter + " AND upper(trim(coalesce(x.laboratory,'')))='PHYSICAL' AND ((x.digitized_at IS NULL) <> (x.tested_on IS NULL))", ct, args).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        // Report List's pending predicate is authoritative: both fields must exist to be checked.
        // Closure is resolved below against the complete unfiltered Report List universe.
        await using var cmd = Cmd(c, tx, source.Prefix + "SELECT * FROM (" + """
             SELECT x.id,CASE WHEN x.execution_type='Reanalysis:v1' THEN 'RE'||e.job ELSE e.job END AS job,
               coalesce(x.equivalence,x.original_test),e.due_date,e.service,
               false AS closing,e.in_date,x.execution_type,x.laboratory AS lab
            """ + from + " AND (x.digitized_at IS NULL OR x.tested_on IS NULL)" + dateFilter +
            ") pending WHERE upper(trim(coalesce(pending.lab,'')))='PHYSICAL' ORDER BY pending.job,pending.id", args);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<SourceRow> rows = [];
        while (await r.ReadAsync(ct).ConfigureAwait(false)) rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2),
            r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3), Text(r, 4), r.GetBoolean(5),
            r.IsDBNull(6) ? null : r.GetFieldValue<DateOnly>(6), Text(r, 7)));
        await r.DisposeAsync().ConfigureAwait(false);
        var last = await PostgresPlanningStore.LastReportPendingExecutions(c, tx, rows.Select(row => row.Id).ToArray(), ct).ConfigureAwait(false);
        return (rows.Select(row => row with { Closing = last.Contains(row.Id) }).ToList(), incomplete);
    }
    public async Task<DailyPreview> PreviewAsync(DateOnly day, CancellationToken ct)
    {
        ValidateDay(day);
        await using var c = await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await c.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        await RequireSchema(c, tx, ct).ConfigureAwait(false);
        return await Preview(c, tx, day, ct).ConfigureAwait(false);
    }
    private static async Task<DailyPreview> Preview(NpgsqlConnection c, NpgsqlTransaction tx, DateOnly day, CancellationToken ct)
    {
        var rules = (await ReadRules(c, tx, ct).ConfigureAwait(false)).Where(r => r.Active).ToLookup(r => r.Test, StringComparer.Ordinal);
        var (rows, incomplete) = await Sources(c, tx, ct, day).ConfigureAwait(false);
        List<DailyCandidate> candidates = [];
        List<string> unassigned = [];
        var already = 0;
        foreach (var row in rows)
        {
            var assignments = rules[Normalize(row.Test)].Select(r => new DailyAssignment(r.TechnicianId, r.Technician, r.Category)).OrderBy(a => a.TechnicianId).ToArray();
            if (assignments.Length == 0) { unassigned.Add(row.Test); continue; }
            candidates.Add(new(row.Id, row.Job, row.Test, row.Due, row.Service, row.Closing, assignments));
        }
        var revision = await Scalar(c, tx, "SELECT revision FROM planning.daily_days WHERE day=@day", ct, ("day", day)).ConfigureAwait(false);
        return new(day, Hash(new { day, candidates, incomplete, revision }), candidates, unassigned.Count,
            unassigned.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), already, incomplete, revision is not null);
    }
    public Task<DailyPublished> PublishAsync(DailyPublish request, int actor, CancellationToken ct)
    {
        ValidateDay(request.Day);
        var reason = Reason(request.Reason);
        if (request.Fingerprint?.Length != 64) throw new PlanningValidationException("Revise la programación antes de publicarla.");
        return Mutate(request.RequestId, actor, request, async (c, tx) =>
        {
            // Lock only the executions in this preview, not the entire planning history.
            var initial = await Preview(c, tx, request.Day, ct).ConfigureAwait(false);
            await Exec(c, tx, "SELECT id FROM planning.executions WHERE id=ANY(@ids) ORDER BY id FOR SHARE", ct,
                ("ids", initial.Items.Select(i => i.ExecutionId).ToArray())).ConfigureAwait(false);
            var preview = await Preview(c, tx, request.Day, ct).ConfigureAwait(false);
            if (preview.Fingerprint != request.Fingerprint) throw new PlanningConflictException("La programación o las asignaciones cambiaron. Genere una nueva revisión antes de publicar.");
            if (preview.Items.Count == 0 && !preview.HasPublishedPlan) throw new PlanningValidationException("No hay pruebas con asignación para publicar. Revise las asignaciones y los pendientes.");
            var previous = new HashSet<Guid>();
            await using (var cmd = Cmd(c, tx, "SELECT execution_id FROM planning.daily_items WHERE day=@day", ("day", request.Day)))
            await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                while (await r.ReadAsync(ct).ConfigureAwait(false)) previous.Add(r.GetGuid(0));
            await Synchronize(c, tx, request.Day, actor, ct).ConfigureAwait(false);
            var revision = (long)(await Scalar(c, tx, "SELECT revision FROM planning.daily_days WHERE day=@day", ct, ("day", request.Day)).ConfigureAwait(false))!;
            var desired = preview.Items.Select(i => i.ExecutionId).ToHashSet();
            var result = new DailyPublished(request.Day, desired.Count(id => !previous.Contains(id)), desired.Count(previous.Contains), previous.Count(id => !desired.Contains(id)), revision);
            await Event(c, tx, null, request.Day, "Published", actor, reason, null, result, ct).ConfigureAwait(false);
            return result;
        }, ct);
    }
}
