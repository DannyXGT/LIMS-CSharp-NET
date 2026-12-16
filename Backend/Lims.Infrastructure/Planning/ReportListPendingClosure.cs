using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    // Match an unfiltered Report List / Pending search of each complete JOB. The laboratory
    // screen's admission date, responsible user, search and page must not turn a row into a closure.
    internal static async Task<HashSet<Guid>> LastReportPendingExecutions(NpgsqlConnection c, NpgsqlTransaction tx,
        Guid[] candidates, CancellationToken ct)
    {
        if (candidates.Length == 0) return [];
        var catalogue = await ReadReportCatalogue(c, tx, ct).ConfigureAwait(false);
        var predicate = VisiblePlanningJobSql + " AND " + ClassifiedReportTestSql +
            " AND (x.digitized_at IS NULL OR x.tested_on IS NULL)" +
            " AND NOT (x.no_program OR upper(coalesce(trim(x.laboratory),''))='NO PROGRAMAR')";
        if (await HasReactLinks(c, tx, ct).ConfigureAwait(false)) predicate += " AND " + ReactOperationalPredicate;
        if (await HasWorkflowSchema(c, tx, ct).ConfigureAwait(false)) predicate += " AND " + WorkflowEligibleSql;
        const string query = """
            SELECT id FROM (
              SELECT x.id,count(*) OVER(PARTITION BY e.job) AS remaining
              FROM planning.episodes e JOIN REPORT_EXECUTIONS x ON x.episode_id=e.id
              WHERE e.job IN (SELECT ce.job FROM planning.executions cx
                JOIN planning.episodes ce ON ce.id=cx.episode_id WHERE cx.id=ANY(@closure_candidates))
              AND REPORT_PENDING
            ) pending WHERE remaining=1
            """;
        await using var cmd = Command(c, tx, catalogue.Sql + query
            .Replace("REPORT_EXECUTIONS", catalogue.Sql.Length > 0 ? "report_executions" : "planning.executions", StringComparison.Ordinal)
            .Replace("REPORT_PENDING", predicate, StringComparison.Ordinal),
            catalogue.Args.Concat(new (string, object?)[] { ("closure_candidates", candidates) }).ToArray());
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var last = new HashSet<Guid>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) last.Add(reader.GetGuid(0));
        return last;
    }
}
