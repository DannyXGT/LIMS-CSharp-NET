using Lims.Application.Planning;
using Lims.Contracts.Physical;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    private static async Task<bool> HasSpecimens(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)=>
        await Scalar(c,tx,"SELECT to_regclass('planning.physical_specimens') IS NOT NULL AND to_regclass('planning.physical_form_specimens') IS NOT NULL",ct).ConfigureAwait(false) is true;
    private static async Task RequireSpecimens(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {if(!await HasSpecimens(c,tx,ct).ConfigureAwait(false))throw new PlanningValidationException("La identificación de partes requiere la actualización 20261209_02 del servidor. No se modificó ninguna muestra.");}
    private static async Task<List<PhysicalSpecimen>> Specimens(NpgsqlConnection c,NpgsqlTransaction tx,Guid run,CancellationToken ct)
    {
        await RequireSpecimens(c,tx,ct).ConfigureAwait(false);var items=new List<PhysicalSpecimen>();
        await using var cmd=Cmd(c,tx,"SELECT s.id,s.identifier,s.surface,s.description,EXISTS(SELECT 1 FROM planning.physical_form_specimens f WHERE f.specimen_id=s.id) FROM planning.physical_specimens s WHERE s.run_id=@run AND s.active ORDER BY s.position,s.id",("run",run));
        await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await reader.ReadAsync(ct).ConfigureAwait(false))items.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetBoolean(4)));return items;
    }
    public async Task<PhysicalSpecimenSet> SpecimensAsync(Guid run,CancellationToken ct)
    {
        await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);await using var tx=await c.BeginTransactionAsync(ct).ConfigureAwait(false);
        var data=await Run(c,tx,run,ct).ConfigureAwait(false);return new(run,data.Version,await Specimens(c,tx,run,ct).ConfigureAwait(false));
    }
    public Task<PhysicalSpecimenSet> SaveSpecimensAsync(PhysicalSpecimenSave request,int actor,CancellationToken ct)=>Mutate(request.RequestId,actor,new{Operation="CutSpecimens",Request=request},async(c,tx)=>
    {
        await RequireSpecimens(c,tx,ct).ConfigureAwait(false);var execution=await Scalar(c,tx,"SELECT execution_id FROM planning.physical_runs WHERE id=@run",ct,("run",request.RunId)).ConfigureAwait(false) as Guid? ??throw new PlanningValidationException("Ejecución física desconocida.");await LockExecution(c,tx,execution,ct).ConfigureAwait(false);var run=await Run(c,tx,request.RunId,ct).ConfigureAwait(false);var row=await Row(c,tx,run.Execution,ct).ConfigureAwait(false);
        if(row.RunId!=request.RunId||run.States["Verify"]=="Done")throw new PlanningValidationException("Las partes solo se identifican en la ejecución activa todavía no verificada.");
        if(run.Version!=request.Version)throw new PlanningConflictException("El ensayo cambió. Vuelva a cargar antes de guardar la identificación.");
        if(request.Items is not {Count:>=1 and <=100}||request.Items.Any(s=>s is null||s.Identifier is null||s.Description is null))throw new PlanningValidationException("Registre entre 1 y 100 partes explícitas con identificación y descripción válidas.");
        var items=request.Items.Select(s=>s with{Identifier=s.Identifier.Trim(),Description=s.Description.Trim()}).ToArray();
        if(items.Any(s=>s.Id==Guid.Empty||s.Identifier.Length>100||s.Description.Length>150||s.Identifier.Any(char.IsControl)||s.Description.Any(char.IsControl)||s.Surface is not ("Fabric" or "Print" or "Other")||s.Surface=="Other"&&s.Description.Length==0)||items.Select(s=>s.Id).Distinct().Count()!=items.Length)throw new PlanningValidationException("Revise la identificación y seleccione Fabric, Print u Otra parte con descripción.");
        if(items.GroupBy(s=>s.Identifier+"\u001f"+s.Surface+"\u001f"+s.Description,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw new PlanningValidationException("Hay partes duplicadas con la misma identificación, tipo y descripción.");
        var previous=await Specimens(c,tx,request.RunId,ct).ConfigureAwait(false);
        foreach(var old in previous.Where(s=>s.Locked))
        {var next=items.SingleOrDefault(s=>s.Id==old.Id);if(next is null||next.Identifier!=old.Identifier||next.Surface!=old.Surface||next.Description!=old.Description)throw new PlanningValidationException("Una parte con hojas vinculadas conserva su identidad. Registre una parte nueva para otra identificación.");}
        foreach(var item in items)
        {
            var owner=await Scalar(c,tx,"SELECT run_id FROM planning.physical_specimens WHERE id=@id",ct,("id",item.Id)).ConfigureAwait(false);
            if(owner is Guid id&&id!=request.RunId)throw new PlanningValidationException("La identificación pertenece a otro ensayo.");
        }
        await Exec(c,tx,"UPDATE planning.physical_specimens SET active=false WHERE run_id=@run",ct,("run",request.RunId)).ConfigureAwait(false);
        for(var i=0;i<items.Length;i++)
        {
            var item=items[i];await Exec(c,tx,"INSERT INTO planning.physical_specimens(id,run_id,identifier,surface,description,position) VALUES(@id,@run,@identifier,@surface,@description,@position) ON CONFLICT(id) DO UPDATE SET identifier=excluded.identifier,surface=excluded.surface,description=excluded.description,position=excluded.position,active=true",ct,("id",item.Id),("run",request.RunId),("identifier",item.Identifier),("surface",item.Surface),("description",item.Description),("position",i)).ConfigureAwait(false);
        }
        await Exec(c,tx,"UPDATE planning.physical_runs SET version=version+1 WHERE id=@run",ct,("run",request.RunId)).ConfigureAwait(false);
        await Event(c,tx,request.RunId,"CutSpecimensIdentified",actor,"Cut","Identificación explícita de letras y superficies",previous,items,ct).ConfigureAwait(false);
        return new PhysicalSpecimenSet(request.RunId,run.Version+1,await Specimens(c,tx,request.RunId,ct).ConfigureAwait(false));
    },ct);
    private static async Task<string> FormProjection(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)=>FormColumns+(await HasSpecimens(c,tx,ct).ConfigureAwait(false)?",(SELECT specimen_id FROM planning.physical_form_specimens link WHERE link.form_id=planning.physical_forms.id)":",NULL::uuid");
    private static readonly string[] FabricGradeKeys=["fabricDry","fabricWet"],PrintGradeKeys=["printDry","printWet"];
    private static string[] NonApplicableGrades(PhysicalTemplate? template,string? surface)=>template?.Family=="ISO"&&FabricGradeKeys.Concat(PrintGradeKeys).All(template.GradeFields.Contains)?surface switch{"Fabric"=>PrintGradeKeys,"Print"=>FabricGradeKeys,_=>[]}:[];
    private static async Task ValidateSpecimenResults(NpgsqlConnection c,NpgsqlTransaction tx,PhysicalForm form,PhysicalTemplate? template,IReadOnlyDictionary<string,string> results,CancellationToken ct)
    {
        if(form.SpecimenId is not {} id)return;var surface=await Scalar(c,tx,"SELECT surface FROM planning.physical_specimens WHERE id=@id",ct,("id",id)).ConfigureAwait(false) as string;
        if(NonApplicableGrades(template,surface).Any(key=>results.GetValueOrDefault(key)!="N/A"))throw new PlanningValidationException("Los campos de otra superficie deben conservar N/A. Capture su evaluación en la hoja de la parte correspondiente.");
    }
}
