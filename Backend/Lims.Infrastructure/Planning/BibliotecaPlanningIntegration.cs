using System.Globalization;
using Lims.Application.Planning;
using Lims.Contracts.Planning;
using Npgsql;

namespace Lims.Infrastructure.Planning;

public sealed partial class PostgresPlanningStore
{
    private static async Task<PlanningPlan> BibliotecaPlan(NpgsqlConnection c,NpgsqlTransaction tx,PlanningImportInput input,PlanningPlan plan,
        IReadOnlyList<StoredEpisode> episodes,IReadOnlyList<StoredExecution> stored,CancellationToken ct)
    {
        var data=await PostgresBiblioteca.Load(c,tx,ct,plan.Executions.Select(x=>BibliotecaEngine.Key(x.OriginalTest)).Distinct(StringComparer.Ordinal).ToArray()).ConfigureAwait(false);
        var resolutions=new Dictionary<Guid,BibliotecaResolution>();var rows=input.Rows.Where(r=>PlanningReconciler.IsTestSource(r.File)).ToLookup(r=>r.Row);
        var executions=plan.Executions.Select(x=>
        {
            var previous=stored.SingleOrDefault(s=>s.Id==x.Id);
            // Existing assignments change only through an explicit audited recalculation.
            if(previous is not null)return x with{Equivalence=previous.Equivalence,Laboratory=previous.Laboratory,NoProgram=previous.NoProgram};
            if(x.SourceRows.Count==0)return x;
            var row=rows[x.SourceRows[0]].First();var e=plan.Episodes.Single(p=>p.Id==x.EpisodeId);
            var request=BibliotecaFiles.Request(x.Job,x.Id.ToString("D",CultureInfo.InvariantCulture),x.OriginalTest,row.Fields,e.Source.Buyer,e.Source.Vendor);
            var resolved=data.Resolve(request);resolutions.Add(x.Id,resolved);var entry=resolved.ResolvedPlanning;
            return x with{Equivalence=BibliotecaEngine.Operative(entry)?entry!.PlanningName:null,Laboratory=entry?.Laboratory,NoProgram=BibliotecaEngine.Operative(entry)&&entry!.Laboratory=="NO PROGRAMAR"};
        }).ToArray();
        var changes=plan.Changes.Where(ch=>ch.Entity!="Classification").ToArray();
        var result=PlanningImportRules.Apply(input,plan with{Executions=executions,Changes=changes,Reviews=plan.Reviews.Where(r=>r.Category is not ("Admission" or "MissingEquivalence")).ToArray(),Admissions=null,BibliotecaVersion=data.Version,BibliotecaResolutions=resolutions},episodes,stored);
        var retired=stored.Where(s=>s.ExecutionType is "DisneyRfSccp:v1" or "ReactToxicElements:v1"&&!s.HasReportSource).Select(s=>s.Id).ToHashSet();
        result=result with{Admissions=result.Admissions?.Select(a=>retired.Contains(a.ExecutionId)?a with{State="RuleRetired",Reason="Regla anterior retirada; requiere revisión explícita con Biblioteca."}:a).ToArray()};
        return result with{BibliotecaStateToken=await PostgresBiblioteca.StateToken(c,tx,ct).ConfigureAwait(false),Reviews=result.Reviews.Concat(resolutions.Where(p=>p.Value.ResolvedPlanning is null).Select(p=>new ImportReview("MissingEquivalence",p.Value.Request.ReportNo,executions.Single(x=>x.Id==p.Key).EpisodeId,p.Value.Request.TestName,"Sin regla válida en Biblioteca; requiere revisión."))).ToArray()};
    }
    internal static async Task ReprojectBiblioteca(NpgsqlConnection c,NpgsqlTransaction tx,Guid[] ids,int actor,CancellationToken ct)
    {
        if(ids.Length==0)return;
        var jobs=new List<string>();var affectedEpisodes=new HashSet<Guid>();await using(var cmd=Command(c,tx,"SELECT DISTINCT e.id,e.job FROM planning.executions x JOIN planning.episodes e ON e.id=x.episode_id WHERE x.id=ANY(@ids)",("ids",ids)))
        await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false)){affectedEpisodes.Add(r.GetGuid(0));jobs.Add(r.GetString(1));}
        var episodes=(await Episodes(c,tx,jobs.ToArray(),ct).ConfigureAwait(false)).Where(e=>affectedEpisodes.Contains(e.Id)).ToArray();var selected=ids.ToHashSet();var stored=(await Executions(c,tx,episodes.Select(e=>e.Id).ToArray(),ct).ConfigureAwait(false)).Where(x=>selected.Contains(x.Id)).ToArray();
        if(await HasReactLinks(c,tx,ct).ConfigureAwait(false)&&stored.Length>0)
        {
            var sourceEpisodes=episodes.Where(e=>stored.Any(x=>x.EpisodeId==e.Id)).Select(e=>new ProposedEpisode(e.Id,e.Job,e.Wip,false,0,e.Official,e.HasSummarySource)).ToArray();
            var proposed=stored.Select(x=>new ProposedExecution(x.Id,x.EpisodeId,sourceEpisodes.Single(e=>e.Id==x.EpisodeId).Job,x.OriginalTest,x.Equivalence,x.Laboratory,x.NoProgram,"Observe",[],x.ExecutionType,Origin:x.Origin)).ToArray();
            var input=new PlanningImportInput(new("Noon",DateOnly.MinValue,"HtmlReact"),[],[],"","","reconcile-persisted-biblioteca",[],[],[],BibliotecaActive:true);
            var plan=PlanningImportRules.Apply(input,new(sourceEpisodes,proposed,[],[],[]),episodes,stored);
            var retired=stored.Where(s=>s.ExecutionType is "DisneyRfSccp:v1" or "ReactToxicElements:v1"&&!s.HasReportSource).Select(s=>s.Id).ToHashSet();
            plan=plan with{Admissions=plan.Admissions?.Select(a=>retired.Contains(a.ExecutionId)?a with{State="RuleRetired",Reason="Regla anterior retirada; revisar con Biblioteca."}:a).ToArray()};
            plan=await PrepareReactPlan(c,tx,plan,ct).ConfigureAwait(false);
            var batches=new Dictionary<Guid,Guid?>();await using(var cmd=Command(c,tx,"SELECT execution_id,batch_id FROM planning.react_execution_links WHERE execution_id=ANY(@ids)",("ids",ids)))
            await using(var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))while(await r.ReadAsync(ct).ConfigureAwait(false))batches.Add(r.GetGuid(0),r.IsDBNull(1)?null:r.GetGuid(1));
            foreach(var group in plan.Executions.GroupBy(x=>batches.GetValueOrDefault(x.Id)))
            {var groupIds=group.Select(x=>x.Id).ToHashSet();await ApplyReactPlan(c,tx,group.Key,plan with{Executions=group.ToArray(),Admissions=plan.Admissions?.Where(a=>groupIds.Contains(a.ExecutionId)).ToArray()},actor,ct).ConfigureAwait(false);}
        }
        var episodeIds=episodes.Select(e=>e.Id).ToArray();var audit=new List<ImportAudit>();await RefreshSummaryTray(c,tx,episodeIds,ct).ConfigureAwait(false);await ReconcileImportIncidents(c,tx,episodeIds,audit,ct).ConfigureAwait(false);
        foreach(var item in audit)await Audit(c,tx,item.EpisodeId,item.Action,actor,"Conciliación tras actualización de Biblioteca",item.Details,ct).ConfigureAwait(false);
        await ReopenReportAlerts(c,tx,ct).ConfigureAwait(false);
    }
}
