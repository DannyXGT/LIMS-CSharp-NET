using System.Text.Json;
using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    private static async Task<PhysicalScanResult> PaperScan(NpgsqlConnection c,NpgsqlTransaction tx,PhysicalScan request,Guid id,int actor,CancellationToken ct)
    {
        if(request.Mode is not ("Prepare" or "Verify"))throw new PlanningValidationException("Escanee esta hoja en Preparación para entregarla o en Verificación para capturar sus resultados.");
        var form=await Form(c,tx,id,ct).ConfigureAwait(false);
        var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);
        var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=form.RunId||form.State=="Voided")throw new PlanningValidationException("La hoja está anulada o pertenece a una ejecución anterior. No se registró otra entrega.");
        if(form.State=="Issued"&&form.DocumentState=="Stored")
        {
            var verified=await Scalar(c,tx,"SELECT a.nombre||' · '||to_char(h.at AT TIME ZONE 'America/Guatemala','DD/MM/YYYY HH24:MI') FROM planning.physical_reports r JOIN planning.physical_events h ON h.action='ReportStored' AND h.after_value->>'id'=r.id::text JOIN planning.actors a ON a.id=h.actor_id WHERE r.form_id=@id AND r.result_version=@version AND r.state='Stored' ORDER BY h.at DESC LIMIT 1",ct,("id",id),("version",form.Version)).ConfigureAwait(false) as string;
            return new("Duplicate","Este trabajo ya está verificado"+(verified is null?".":" por "+verified+"."),row,[],FormId:id);
        }
        if(request.Mode=="Verify")
        {
            if(!form.Prepared)throw new PlanningValidationException("Esta hoja todavía no fue entregada por Preparación. Escanéela allí al terminar el ensayo.");
            return new("Open","Transcriba los resultados del papel y seleccione Guardar y verificar.",row,[],FormId:id);
        }
        if(form.Prepared)return new("Duplicate","Esta hoja ya fue enviada a verificación. No se duplicó la entrega.",row,[],FormId:id);
        var before=Encode(run.States);
        PhysicalRules.Mark(run.Route,run.States,"Prepare");
        await Exec(c,tx,"UPDATE planning.physical_forms SET prepared=true WHERE id=@id",ct,("id",id)).ConfigureAwait(false);
        var pending=await Scalar(c,tx,"SELECT EXISTS(SELECT 1 FROM planning.physical_forms WHERE run_id=@run AND state<>'Voided' AND NOT prepared)",ct,("run",form.RunId)).ConfigureAwait(false) is true;
        run.States["Prepare"]=pending?"Partial":"Done";
        await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@run",ct,("states",Encode(run.States)),("run",form.RunId)).ConfigureAwait(false);
        await Event(c,tx,form.RunId,"FormSentToVerification",actor,request.Station,"Ensayo terminado; hoja enviada a verificación",Decode<JsonElement>(before),new{States=run.States,CompletedForms=new[]{id},request.Shift},ct).ConfigureAwait(false);
        return new("Success","Ensayo terminado · Hoja enviada a verificación.",await Row(c,tx,run.Execution,ct).ConfigureAwait(false),[],FormId:id);
    }
}
