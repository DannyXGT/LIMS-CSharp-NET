using Lims.Contracts.Physical;
using Lims.Application.Planning;
using Npgsql;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    private static readonly string[] RequiredRelations=["physical_routes","physical_runs","physical_stickers","physical_prints","physical_forms","physical_result_versions","physical_reports","physical_events","physical_requests","physical_migrations"];
    private static readonly string[] AvailabilityRelations=[..RequiredRelations,"physical_specimens","physical_form_specimens"];
    private async Task<PhysicalAvailability> Availability(NpgsqlConnection c,NpgsqlTransaction? tx,CancellationToken ct)
    {
        await using var cmd=Cmd(c,tx,"SELECT name FROM unnest(@names::text[]) AS required(name) WHERE to_regclass('planning.' || name) IS NULL",("names",AvailabilityRelations));
        var missing=new List<string>();await using var reader=await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);while(await reader.ReadAsync(ct).ConfigureAwait(false))missing.Add(reader.GetString(0));
        var specimensReady=!missing.Contains("physical_specimens",StringComparer.Ordinal)&&!missing.Contains("physical_form_specimens",StringComparer.Ordinal);missing=missing.Where(name=>RequiredRelations.Contains(name,StringComparer.Ordinal)).ToList();
        return new(missing.Count==0,!string.IsNullOrWhiteSpace(options.ReportRoot)&&Path.IsPathFullyQualified(options.ReportRoot),missing,
            missing.Count==0?null:"Puede consultar la planificación. El seguimiento de etapas aún debe habilitarse en el servidor.",specimensReady);
    }
    public async Task<PhysicalAvailability> AvailabilityAsync(CancellationToken ct)
    {await using var c=await database.Source.OpenConnectionAsync(ct).ConfigureAwait(false);return await Availability(c,null,ct).ConfigureAwait(false);}
    private async Task RequireTracking(NpgsqlConnection c,NpgsqlTransaction tx,CancellationToken ct)
    {if(!(await Availability(c,tx,ct).ConfigureAwait(false)).TrackingReady)throw new PlanningValidationException("El seguimiento físico aún no está habilitado. La planificación se puede consultar, pero no se registró esta operación.");}
}
