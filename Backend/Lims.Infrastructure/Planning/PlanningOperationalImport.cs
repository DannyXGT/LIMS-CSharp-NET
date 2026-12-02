using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    // React counts the incremental JOB + classified test projection. Native source executions
    // and their UUIDs remain separate; several technical names can support one operational row.
    private static async Task<PlanningOperationalImport> OperationalImport(NpgsqlConnection c,NpgsqlTransaction tx,PlanningPlan plan,CancellationToken ct)
    {
        var activeKeys=new HashSet<string>(StringComparer.Ordinal);var activeJobs=new HashSet<string>(StringComparer.Ordinal);
        await using(var cmd=Command(c,tx,"SELECT job_prueba,jobs FROM public.planificacion_activa WHERE nullif(trim(job_prueba),'') IS NOT NULL"))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while(await r.ReadAsync(ct).ConfigureAwait(false))
            {activeKeys.Add(PlanningReconciler.TestKey(r.GetString(0)));if(!r.IsDBNull(1))activeJobs.Add(PlanningReconciler.TestKey(r.GetString(1)));}
        var admissions=(plan.Admissions??[]).ToDictionary(a=>a.ExecutionId);
        var rows=new List<PlanningOperationalImportRow>();var seen=new HashSet<string>(StringComparer.Ordinal);var existing=0;
        foreach(var x in plan.Executions)
        {
            if(!admissions.TryGetValue(x.Id,out var a)||a.State is "Closed" or "Revision" or "ReportWithoutSummary" or "OutsideDate" or "ManualArchived" or "Consolidated" or "RuleRetired"||x.NoProgram)continue;
            var key=PlanningReconciler.TestKey(x.Job+" - "+(x.Equivalence??x.OriginalTest));
            if(x.Equivalence is not null&&activeKeys.Contains(key)){existing+=Math.Max(1,x.SourceRows.Count);continue;}
            if(!seen.Add(key))continue;
            rows.Add(new(x.EpisodeId,x.Job,x.OriginalTest,x.Equivalence,x.Laboratory,a.State,x.SourceRows.Count>0?x.SourceRows[0]:0));
        }
        return new(rows.Count,rows.Select(r=>PlanningReconciler.TestKey(r.Job)).Distinct(StringComparer.Ordinal).Count(j=>!activeJobs.Contains(j)),existing,
            rows.Count(r=>r.State is "Active" or "NoProgram"),rows.Count(r=>r.State is not ("Active" or "NoProgram")),rows);
    }
}
