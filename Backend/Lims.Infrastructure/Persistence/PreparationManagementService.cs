using System.Text.Json;
using Lims.Application.Common;
using Lims.Contracts.Errors;
using Lims.Contracts.ReferencePreparations;
using Lims.Domain.ReferencePreparations;
using Microsoft.EntityFrameworkCore;

namespace Lims.Infrastructure.Persistence;

public sealed class PreparationManagementService(LimsDbContext db, TimeProvider clock)
{
    public async Task<OperationResult<PreparationManagementDetail>> GetAsync(string kind, Guid id, CancellationToken ct)
    {
        var preparation = await db.ReferencePreparations.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id && p.Kind == kind, ct).ConfigureAwait(false);
        if (preparation is null) return Fail(ErrorCodes.NotFound, "La preparación no existe.");
        var changes = await (from audit in db.Set<PreparationAudit>().AsNoTracking()
            join actor in db.Users.AsNoTracking() on audit.ActorUserId equals actor.Id
            where audit.PreparationId == id orderby audit.OccurredAt descending, audit.Id
            select new { Audit = audit, Actor = actor.Name }).ToArrayAsync(ct).ConfigureAwait(false);
        return OperationResult.Success(new PreparationManagementDetail(id, kind, preparation.Code, preparation.Status,
            Metadata(preparation), preparation.Version, changes.Select(a => new PreparationChange(a.Audit.Id, a.Audit.Action,
                a.Audit.Reason, a.Actor, a.Audit.OccurredAt, JsonSerializer.Deserialize<PreparationMetadata>(a.Audit.BeforeJson)!,
                JsonSerializer.Deserialize<PreparationMetadata>(a.Audit.AfterJson)!)).ToArray()));
    }

    public Task<OperationResult<PreparationManagementDetail>> UpdateAsync(string kind, Guid id, UpdatePreparationRequest request, int actor, CancellationToken ct) =>
        ChangeAsync(kind, id, request.Version, request.Reason, request.Metadata, false, actor, ct);
    public Task<OperationResult<PreparationManagementDetail>> ArchiveAsync(string kind, Guid id, ArchivePreparationRequest request, int actor, CancellationToken ct) =>
        ChangeAsync(kind, id, request.Version, request.Reason, null, true, actor, ct);

    private Task<OperationResult<PreparationManagementDetail>> ChangeAsync(string kind, Guid id, Guid version, string reason,
        PreparationMetadata? metadata, bool archive, int actor, CancellationToken ct)
    {
        if (actor <= 0) return Task.FromResult(Fail(ErrorCodes.InvalidSession, "La sesión no es válida."));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500 || version == Guid.Empty || (!archive && metadata is null))
            return Task.FromResult(Fail(ErrorCodes.ValidationError, "Indique un motivo de hasta 500 caracteres y actualice la ficha."));
        return db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            try
            {
                var preparation = await db.ReferencePreparations.SingleOrDefaultAsync(p => p.Id == id && p.Kind == kind, ct).ConfigureAwait(false);
                if (preparation is null) return Fail(ErrorCodes.NotFound, "La preparación no existe.");
                if (preparation.Version != version) return Fail(ErrorCodes.Conflict, "La preparación cambió. Cierre y vuelva a abrir la ficha antes de continuar.");
                var before = Metadata(preparation);
                var now = clock.GetUtcNow();
                try
                {
                    if (archive) preparation.Archive(actor, now);
                    else preparation.UpdateMetadata(metadata!.Name, metadata.PreparationDate, metadata.ExpirationDate, metadata.Notes,
                            metadata.StorageTemperature, actor, now, HistoricalEntryPolicy.EnforcePreparationDates);
                }
                catch (ArgumentException e) { return Fail(ErrorCodes.ValidationError, e.Message); }
                catch (InvalidOperationException e) { return Fail(ErrorCodes.InvalidState, e.Message); }
                db.Set<PreparationAudit>().Add(new(id, archive ? "Archived" : "Updated", reason, actor, now,
                    JsonSerializer.Serialize(before), JsonSerializer.Serialize(Metadata(preparation))));
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false); db.ChangeTracker.Clear();
                return Fail(ErrorCodes.Conflict, "Otra operación cambió la preparación. Cierre y actualice la ficha.");
            }
            return await GetAsync(kind, id, ct).ConfigureAwait(false);
        });
    }
    private static PreparationMetadata Metadata(ReferencePreparation p) => new(p.Name, p.PreparationDate, p.ExpirationDate, p.Notes, p.StorageTemperature);
    private static OperationResult<PreparationManagementDetail> Fail(string code, string message) => OperationResult.Failure<PreparationManagementDetail>(new(code, message));
}
