using Lims.Application.Planning;
using Lims.Contracts.DailyProgramming;

namespace Lims.Infrastructure.DailyProgramming;

public sealed partial class DailyProgrammingStore
{
    public Task<DailyMarked> MarkAsync(DailyMark request, int actor, bool canManage, CancellationToken ct)
    {
        if (request.Items is not { Count: > 0 and <= 100 } || request.Items.Any(i => i.Id == Guid.Empty) ||
            request.Items.Select(i => i.Id).Distinct().Count() != request.Items.Count ||
            request.Action is not ("Prepare" or "Complete" or "UndoPrepare" or "UndoComplete"))
            throw new PlanningValidationException("Seleccione de 1 a 100 pruebas y una acción válida.");
        var reason = request.Action.StartsWith("Undo", StringComparison.Ordinal) ? Reason(request.Reason) : request.Action == "Prepare" ? "Preparación registrada" : "Trabajo completado";
        return Mutate(request.RequestId, actor, request, async (c, tx) =>
        {
            var ids = request.Items.Select(i => i.Id).ToArray();
            var days = new List<DateOnly>();
            await using (var cmd = Cmd(c, tx, "SELECT DISTINCT day FROM planning.daily_items WHERE id=ANY(@ids)", ("ids", ids)))
            await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
                while (await r.ReadAsync(ct).ConfigureAwait(false)) days.Add(r.GetFieldValue<DateOnly>(0));
            foreach (var day in days) await Synchronize(c, tx, day, actor, ct).ConfigureAwait(false);
            await Exec(c, tx, "SELECT x.id FROM planning.executions x JOIN planning.daily_items i ON i.execution_id=x.id WHERE i.id=ANY(@ids) ORDER BY x.id FOR SHARE OF x", ct, ("ids", ids)).ConfigureAwait(false);
            var eligible = (await Sources(c, tx, ct).ConfigureAwait(false)).Rows.Select(r => r.Id).ToHashSet();
            foreach (var selected in request.Items.OrderBy(i => i.Id))
            {
                await CheckAccess(c, tx, selected.Id, actor, canManage, false, ct).ConfigureAwait(false);
                var raw = await Scalar(c, tx, "SELECT to_jsonb(i)::text FROM planning.daily_items i WHERE id=@id FOR UPDATE", ct, ("id", selected.Id)).ConfigureAwait(false) as string
                    ?? throw new PlanningConflictException("La prueba ya no está disponible.");
                using var doc = System.Text.Json.JsonDocument.Parse(raw);
                var item = doc.RootElement;
                if (item.GetProperty("version").GetInt64() != selected.Version) throw new PlanningConflictException("Otra persona actualizó la prueba. Actualice la programación antes de marcar.");
                if (item.GetProperty("retired").GetBoolean() || !eligible.Contains(item.GetProperty("execution_id").GetGuid()))
                    throw new PlanningConflictException("El ensayo salió del trabajo activo o ya fue digitado. Actualice la programación.");
                await CheckAccess(c, tx, selected.Id, actor, canManage, true, ct).ConfigureAwait(false);
                var prepared = item.GetProperty("prepared").GetBoolean(); var complete = item.GetProperty("completed").GetBoolean();
                var ownerKey = request.Action == "UndoPrepare" ? "prepared_by" : "completed_by";
                if (request.Action.StartsWith("Undo", StringComparison.Ordinal) && !canManage &&
                    (item.GetProperty(ownerKey).ValueKind != System.Text.Json.JsonValueKind.Number || item.GetProperty(ownerKey).GetInt32() != actor))
                    throw new DailyProgrammingAccessException("Solo la persona que hizo la marca o un administrador puede retirarla.");
                var update = request.Action switch
                {
                    "Prepare" when !prepared && !complete => "prepared=true,prepared_by=@actor,prepared_at=now()",
                    "Complete" when !complete => "completed=true,completed_by=@actor,completed_at=now(),prepared=true,prepared_by=coalesce(prepared_by,@actor),prepared_at=coalesce(prepared_at,now())",
                    "UndoPrepare" when prepared && !complete => "prepared=false,prepared_by=NULL,prepared_at=NULL",
                    "UndoComplete" when complete => "completed=false,completed_by=NULL,completed_at=NULL",
                    _ => throw new PlanningConflictException("El estado ya cambió o la acción no corresponde. Actualice antes de continuar.")
                };
                // The same execution can be on consecutive published plans. Keep its operational
                // state consistent across those plans; never propagate by JOB + test name.
                Dictionary<Guid, System.Text.Json.JsonElement> before = [];
                await using (var read = Cmd(c, tx, "SELECT id,to_jsonb(i)::text FROM planning.daily_items i WHERE execution_id=@execution AND NOT retired ORDER BY id FOR UPDATE",
                    ("execution", item.GetProperty("execution_id").GetGuid())))
                await using (var r = await read.ExecuteReaderAsync(ct).ConfigureAwait(false))
                    while (await r.ReadAsync(ct).ConfigureAwait(false)) before.Add(r.GetGuid(0), System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(r.GetString(1)));
                List<(Guid Id, DateOnly Day, System.Text.Json.JsonElement Value)> changed = [];
                await using (var write = Cmd(c, tx, "UPDATE planning.daily_items i SET " + update + ",version=version+1 WHERE execution_id=@execution AND NOT retired RETURNING id,day,to_jsonb(i)::text",
                    ("actor", actor), ("execution", item.GetProperty("execution_id").GetGuid())))
                await using (var r = await write.ExecuteReaderAsync(ct).ConfigureAwait(false))
                    while (await r.ReadAsync(ct).ConfigureAwait(false)) changed.Add((r.GetGuid(0), r.GetFieldValue<DateOnly>(1), System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(r.GetString(2))));
                foreach (var affected in changed)
                    await Event(c, tx, affected.Id, affected.Day, request.Action, actor, reason, before[affected.Id], affected.Value, ct).ConfigureAwait(false);
            }
            return new DailyMarked(ids);
        }, ct);
    }
    public Task<DailyMarked> CommentAsync(Guid id, DailyComment request, int actor, bool canManage, CancellationToken ct)
    {
        var text = Reason(request.Text);
        return Mutate(request.RequestId, actor, new { id, request }, async (c, tx) =>
        {
            await CheckAccess(c, tx, id, actor, canManage, true, ct).ConfigureAwait(false);
            await using var cmd = Cmd(c, tx, "SELECT day,version FROM planning.daily_items WHERE id=@id FOR UPDATE", ("id", id));
            DateOnly day;
            await using (var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                if (!await r.ReadAsync(ct).ConfigureAwait(false)) throw new PlanningConflictException("La prueba ya no está disponible.");
                day = r.GetFieldValue<DateOnly>(0);
                if (r.GetInt64(1) != request.Version) throw new PlanningConflictException("La prueba cambió. Actualice antes de guardar la nota.");
            }
            await Event(c, tx, id, day, "Comment", actor, text, null, new { text }, ct).ConfigureAwait(false);
            await Exec(c, tx, "UPDATE planning.daily_items SET version=version+1 WHERE id=@id", ct, ("id", id)).ConfigureAwait(false);
            return new DailyMarked([id]);
        }, ct);
    }
}
