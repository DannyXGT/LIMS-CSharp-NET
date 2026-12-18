using Lims.Application.Physical;
using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    public async Task<IReadOnlyList<PhysicalRunSummary>> RunsAsync(Guid execution,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var cmd=Cmd(c,null,"SELECT id,number,version,states::text,created_at FROM planning.physical_runs WHERE execution_id=@execution ORDER BY number DESC",("execution",execution));
        var items=new List<PhysicalRunSummary>();await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await reader.ReadAsync(ct).ConfigureAwait(false))items.Add(new(reader.GetGuid(0),reader.GetInt32(1),reader.GetInt64(2),Decode<Dictionary<string,string>>(reader.GetString(3)),reader.GetFieldValue<DateTimeOffset>(4)));return items;
    }
    public IReadOnlyList<PhysicalTemplate> Templates()=>options.Templates.Select(t=>t with {File="",PdfFile=null,Cells=new Dictionary<string,string>(),PdfPlacements=null}).ToArray();
    public async Task<IReadOnlyList<PhysicalForm>> FormsAsync(Guid run,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        return await Forms(c,tx,run,ct).ConfigureAwait(false);
    }
    private static PhysicalForm ReadForm(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetString(7),r.GetString(8),r.GetInt64(9),r.GetBoolean(10),Decode<Dictionary<string,string>>(r.GetString(11)),r.GetString(12),Text(r,13),r.FieldCount>14&&!r.IsDBNull(14)?r.GetGuid(14):null);
    private const string FormColumns="id,run_id,family,method,template_id,template_revision,template_sha256,component,state,version,prepared,results::text,document_state,document_error";
    private static async Task<IReadOnlyList<PhysicalForm>> Forms(NpgsqlConnection c,NpgsqlTransaction tx,Guid run,CancellationToken ct)
    {
        var forms=new List<PhysicalForm>();await using var cmd=Cmd(c,tx,"SELECT "+await FormProjection(c,tx,ct).ConfigureAwait(false)+" FROM planning.physical_forms WHERE run_id=@run ORDER BY created_at,id",("run",run));
        await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await r.ReadAsync(ct).ConfigureAwait(false))forms.Add(ReadForm(r));return forms;
    }
    public Task<IReadOnlyList<PhysicalForm>> CreateFormsAsync(PhysicalFormRequest request,int actor,CancellationToken ct)=>Mutate<IReadOnlyList<PhysicalForm>>(request.RequestId,actor,new{Operation="Forms",Request=request},async(c,tx)=>
    {
        if(request.Quantity is <1 or >100||request.Family is not ("ISO" or "AATCC")||string.IsNullOrWhiteSpace(request.Method)||request.Method.Length>150||request.SpecimenIds is not {Count:>0}&&(string.IsNullOrWhiteSpace(request.Component)||request.Component.Length>150))throw new PlanningValidationException("Seleccione familia, método normativo, componente y cantidad (1 a 100).");
        var run=await Run(c,tx,request.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=request.RunId||run.States["Cut"]!="Done")throw new PlanningValidationException("Complete corte en la ejecución activa antes de generar formatos.");
        if(!string.Equals(row.Test,"CROCKING",StringComparison.OrdinalIgnoreCase))throw new PlanningValidationException("Esta prueba necesita su editor especializado.");
        if(run.States["Prepare"]=="Done")throw new PlanningValidationException("Este trabajo ya fue enviado a verificación. No genere otra hoja para repetirlo.");
        if(run.States["Verify"]=="Done")throw new PlanningValidationException("La ejecución ya está verificada; solicite una repetición autorizada.");
        var template=options.Templates.SingleOrDefault(t=>t.Id==request.TemplateId&&t.Method==request.Method&&t.Family==request.Family);
        if(request.TemplateId!=""&&template is null)throw new PlanningValidationException("La plantilla no corresponde al método seleccionado.");
        List<(Guid? Id,string Label,string? Surface)> parts=[];
        if(request.SpecimenIds is {Count:>0} selected)
        {
            if(selected.Count>100||selected.Distinct().Count()!=selected.Count||selected.Count*request.Quantity>100)throw new PlanningValidationException("Seleccione partes únicas y hasta 100 hojas en total.");
            var identified=await Specimens(c,tx,request.RunId,ct).ConfigureAwait(false);
            foreach(var id in selected){var part=identified.SingleOrDefault(s=>s.Id==id)??throw new PlanningValidationException("La parte no pertenece a este ensayo o fue retirada.");parts.Add((part.Id,part.Label,part.Surface));}
        }
        else parts.Add((null,request.Component.Trim(),null));
        var previousForms=await Forms(c,tx,request.RunId,ct).ConfigureAwait(false);
        if(parts.Any(part=>previousForms.Any(f=>f.State!="Voided"&&f.Family==request.Family&&f.Method.Trim().Equals(request.Method.Trim(),StringComparison.OrdinalIgnoreCase)&&
            (part.Id is {} specimen?f.SpecimenId==specimen:f.Component.Trim().Equals(part.Label.Trim(),StringComparison.OrdinalIgnoreCase)))))
            throw new PlanningConflictException("Este trabajo ya está iniciado, enviado o verificado. Abra la hoja existente; reimprimir conserva su identidad. Una repetición requiere autorización.");
        // Method is chosen by the technician. Snapshot an explicit method route only when the first form is created.
        if(!previousForms.Any(f=>f.Method==request.Method))
        {
            var methodRoute=await Scalar(c,tx,"SELECT route::text FROM planning.physical_routes WHERE test=upper(trim(@test)) AND method=@method ORDER BY revision DESC LIMIT 1",ct,("test",row.Test),("method",request.Method)).ConfigureAwait(false) as string;
            if(methodRoute is not null)
            {
                var selectedRoute=Decode<PhysicalRoute>(methodRoute);PhysicalRules.ValidateRoute(selectedRoute);
                if(previousForms.Count>0&&!selectedRoute.Order.SequenceEqual(run.Route.Order))throw new PlanningValidationException("Este método requiere otra ruta. Solicite una ejecución independiente.");
                if(previousForms.Count==0)
                {
                    var nextStates=PhysicalRules.Initial(selectedRoute);
                    foreach(var (station,state) in run.States.Where(s=>s.Value=="Done"))
                    {if(!selectedRoute.Order.Contains(station,StringComparer.Ordinal))throw new PlanningValidationException("La ruta del método contradice estaciones ya ejecutadas.");nextStates[station]=state;}
                    run=(selectedRoute,nextStates,run.Version,run.Execution);
                    await Exec(c,tx,"UPDATE planning.physical_runs SET route=@route::jsonb,states=@states::jsonb WHERE id=@run",ct,("route",methodRoute),("states",Encode(nextStates)),("run",request.RunId)).ConfigureAwait(false);
                    await Event(c,tx,request.RunId,"MethodRouteSelected",actor,"Forms","Ruta confirmada al seleccionar el método de la worksheet",new{},selectedRoute,ct).ConfigureAwait(false);
                }
            }
        }
        // With missing originals, capture is available but these forms cannot be issued as official documents.
        var ids=new List<Guid>();
        foreach(var part in parts)for(var i=0;i<request.Quantity;i++)
        {
            var id=Guid.NewGuid();ids.Add(id);var initial=NonApplicableGrades(template,part.Surface).ToDictionary(key=>key,_=>"N/A",StringComparer.Ordinal);
            await Exec(c,tx,"INSERT INTO planning.physical_forms(id,run_id,family,method,template_id,template_revision,template_sha256,template_snapshot,component,results) VALUES(@id,@run,@family,@method,@template,@revision,@sha,@snapshot::jsonb,@component,@results::jsonb)",ct,
                ("id",id),("run",request.RunId),("family",request.Family),("method",request.Method.Trim()),("template",template?.Id??""),("revision",template?.Revision??""),("sha",template?.Sha256??""),("snapshot",template is null?null:Encode(template)),("component",part.Label),("results",Encode(initial))).ConfigureAwait(false);
            if(part.Id is {} specimen)await Exec(c,tx,"INSERT INTO planning.physical_form_specimens(form_id,specimen_id) VALUES(@form,@specimen)",ct,("form",id),("specimen",specimen)).ConfigureAwait(false);
        }
        if(run.States["Prepare"]!="NA")run.States["Prepare"]=(await Forms(c,tx,request.RunId,ct).ConfigureAwait(false)).Any(f=>f.State!="Voided"&&f.Prepared)?"Partial":"Pending";run.States["Verify"]="Pending";
        await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@run",ct,("states",Encode(run.States)),("run",request.RunId)).ConfigureAwait(false);
        await Event(c,tx,request.RunId,"FormsCreated",actor,"Forms","Formatos adicionales con identidad independiente",new{},new{ids,request.Method,request.Family,request.Component,Specimens=parts.Select(p=>new{p.Id,p.Label,p.Surface}),Template=template?.Id},ct).ConfigureAwait(false);
        return(await Forms(c,tx,request.RunId,ct).ConfigureAwait(false)).Where(f=>ids.Contains(f.Id)).ToArray();
    },ct);
    private static async Task<PhysicalForm> Form(NpgsqlConnection c,NpgsqlTransaction tx,Guid id,CancellationToken ct)
    {
        var run=await Scalar(c,tx,"SELECT run_id FROM planning.physical_forms WHERE id=@id",ct,("id",id)).ConfigureAwait(false);
        if(run is not Guid runId)throw new PlanningValidationException("Formato desconocido.");
        await Run(c,tx,runId,ct).ConfigureAwait(false);
        await using var cmd=Cmd(c,tx,"SELECT "+await FormProjection(c,tx,ct).ConfigureAwait(false)+" FROM planning.physical_forms WHERE id=@id FOR UPDATE",("id",id));await using var r=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if(!await r.ReadAsync(ct).ConfigureAwait(false))throw new PlanningValidationException("Formato desconocido.");return ReadForm(r);
    }
    private static async Task<PhysicalTemplate?> Template(NpgsqlConnection c,NpgsqlTransaction tx,Guid form,CancellationToken ct)
    {
        var raw=await Scalar(c,tx,"SELECT template_snapshot::text FROM planning.physical_forms WHERE id=@id",ct,("id",form)).ConfigureAwait(false) as string;
        return raw is null?null:Decode<PhysicalTemplate>(raw);
    }
    public Task<PhysicalForm> BindTemplateAsync(Guid id,PhysicalTemplateBind request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="BindTemplate",id,Request=request},async(c,tx)=>
    {
        var reason=Reason(request.Reason);var form=await Form(c,tx,id,ct).ConfigureAwait(false);var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=form.RunId||form.State!="Draft")throw new PlanningValidationException("Solo se puede vincular una plantilla a un formato activo todavía no emitido.");
        if(form.Version!=request.Version)throw new PlanningConflictException("El formato cambió; vuelva a cargarlo.");
        var definition=options.Templates.SingleOrDefault(t=>t.Id==request.TemplateId&&t.Family==form.Family&&t.Method==form.Method&&t.Approved)??throw new PlanningValidationException("Seleccione una plantilla aprobada para la misma familia y método.");
        PhysicalRules.ValidateResults(form.Results,definition,false);await ValidateSpecimenResults(c,tx,form,definition,form.Results,ct).ConfigureAwait(false);
        await Exec(c,tx,"UPDATE planning.physical_forms SET template_id=@template,template_revision=@revision,template_sha256=@sha,template_snapshot=@snapshot::jsonb,version=version+1,document_state='Pending',document_error=NULL WHERE id=@id",ct,("template",definition.Id),("revision",definition.Revision),("sha",definition.Sha256),("snapshot",Encode(definition)),("id",id)).ConfigureAwait(false);
        await Exec(c,tx,"INSERT INTO planning.physical_result_versions(form_id,version,results,actor_id) VALUES(@id,@version,@results::jsonb,@actor)",ct,("id",id),("version",form.Version+1),("results",Encode(form.Results)),("actor",actor)).ConfigureAwait(false);
        await Event(c,tx,form.RunId,"TemplateBound",actor,"Correction",reason,new{form.TemplateId,form.TemplateRevision,form.TemplateSha256},definition,ct).ConfigureAwait(false);
        return await Form(c,tx,id,ct).ConfigureAwait(false);
    },ct);
    public Task<PhysicalForm> SaveResultsAsync(Guid id,PhysicalResultSave request,int actor,bool correction,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="SaveResults",id,Request=request},async(c,tx)=>
    {
        var form=await Form(c,tx,id,ct).ConfigureAwait(false);var run=await Run(c,tx,form.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=form.RunId||form.State=="Voided")throw new PlanningValidationException("El formato no pertenece a la ejecución activa o está anulado.");
        if(!form.Prepared)throw new PlanningValidationException("Escanee la hoja terminada en Preparación antes de registrar sus resultados.");
        if(form.Version!=request.Version)throw new PlanningConflictException("Otro usuario modificó este formato. Vuelva a cargarlo.");
        if(form.State=="Issued"&&(!correction||string.IsNullOrWhiteSpace(request.Reason)))throw new PlanningValidationException("El reporte definitivo requiere una corrección autorizada y motivo.");
        var reason=form.State=="Issued"?Reason(request.Reason):request.Reason??"Guardado parcial de resultados";
        var template=await Template(c,tx,id,ct).ConfigureAwait(false);PhysicalRules.ValidateResults(request.Results,template,false);await ValidateSpecimenResults(c,tx,form,template,request.Results,ct).ConfigureAwait(false);
        await Exec(c,tx,"UPDATE planning.physical_forms SET results=@results::jsonb,version=version+1,state='Draft',document_state='Pending',document_error=NULL WHERE id=@id",ct,("results",Encode(request.Results)),("id",id)).ConfigureAwait(false);
        await Exec(c,tx,"INSERT INTO planning.physical_result_versions(form_id,version,results,actor_id) VALUES(@id,@version,@results::jsonb,@actor)",ct,("id",id),("version",form.Version+1),("results",Encode(request.Results)),("actor",actor)).ConfigureAwait(false);
        run.States["Verify"]="Pending";
        await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@id",ct,("states",Encode(run.States)),("id",form.RunId)).ConfigureAwait(false);
        await Event(c,tx,form.RunId,form.State=="Issued"?"ResultsCorrected":"ResultsSaved",actor,"Verify",reason,form.Results,request.Results,ct).ConfigureAwait(false);
        return await Form(c,tx,id,ct).ConfigureAwait(false);
    },ct);
    public Task<PhysicalForm> VoidFormAsync(Guid id,PhysicalFormAction request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="Void",id,Request=request},async(c,tx)=>
    {
        var reason=Reason(request.Reason);var form=await Form(c,tx,id,ct).ConfigureAwait(false);await Run(c,tx,form.RunId,ct).ConfigureAwait(false);
        if(form.Version!=request.Version)throw new PlanningConflictException("El formato cambió; vuelva a cargarlo.");
        if(form.Prepared||form.Version>0||form.State!="Draft")throw new PlanningValidationException("Solo se puede anular un formato no utilizado y sin resultados.");
        await Exec(c,tx,"UPDATE planning.physical_forms SET state='Voided',version=version+1 WHERE id=@id",ct,("id",id)).ConfigureAwait(false);
        await Event(c,tx,form.RunId,"FormVoided",actor,"Forms",reason,form,new{id,State="Voided"},ct).ConfigureAwait(false);return await Form(c,tx,id,ct).ConfigureAwait(false);
    },ct);
    public Task<PhysicalRow> RepeatAsync(PhysicalRunAction request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="Repeat",Request=request},async(c,tx)=>
    {
        var reason=Reason(request.Reason);var run=await Run(c,tx,request.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=request.RunId||run.Version!=request.Version)throw new PlanningConflictException("La ejecución cambió; vuelva a cargarla.");
        var id=Guid.NewGuid();await Exec(c,tx,"INSERT INTO planning.physical_runs(id,execution_id,number,route,states) VALUES(@id,@execution,@number,@route::jsonb,@states::jsonb)",ct,("id",id),("execution",run.Execution),("number",row.RunNumber+1),("route",Encode(run.Route)),("states",Encode(PhysicalRules.Initial(run.Route)))).ConfigureAwait(false);
        await Event(c,tx,id,"RunRepeated",actor,"Correction",reason,new{PreviousRun=request.RunId},new{id},ct).ConfigureAwait(false);return await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
    },ct);
    public Task<PhysicalRow> ReopenAsync(PhysicalRunAction request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="Reopen",Request=request},async(c,tx)=>
    {
        var reason=Reason(request.Reason);var run=await Run(c,tx,request.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=request.RunId||run.Version!=request.Version)throw new PlanningConflictException("La ejecución cambió; vuelva a cargarla.");
        var index=run.Route.Order.ToList().IndexOf(request.Station??"");if(index<0)throw new PlanningValidationException("Estación N/A o desconocida.");
        var before=new Dictionary<string,string>(run.States);
        foreach(var station in run.Route.Order.Skip(index))run.States[station]="Pending";
        if(run.Route.Order.Skip(index).Contains("Prepare",StringComparer.Ordinal))await Exec(c,tx,"UPDATE planning.physical_forms SET prepared=false WHERE run_id=@run AND state<>'Voided'",ct,("run",request.RunId)).ConfigureAwait(false);
        await Exec(c,tx,"UPDATE planning.physical_runs SET states=@states::jsonb,version=version+1 WHERE id=@run",ct,("states",Encode(run.States)),("run",request.RunId)).ConfigureAwait(false);
        await Event(c,tx,request.RunId,"StationReopened",actor,"Correction",reason,before,run.States,ct).ConfigureAwait(false);return await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
    },ct);
}
