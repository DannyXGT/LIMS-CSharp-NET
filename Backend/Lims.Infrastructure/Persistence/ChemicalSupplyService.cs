using System.Text.Json;
using Lims.Application.ChemicalSupplies;
using Lims.Application.Common;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lims.Infrastructure.Persistence;

public sealed class ChemicalSupplyService(LimsDbContext db, TimeProvider clock) : IChemicalSupplyService
{
    private IQueryable<ChemicalSupplyRow> Rows => db.Set<ChemicalSupplyRow>();
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "America/Guatemala").DateTime);

    public async Task<ChemicalSupplyPage> ListAsync(string? search, string? status, bool includeDeleted, int page, int pageSize, CancellationToken ct, ChemicalSupplyFilter? filter = null)
    {
        page = Math.Clamp(page, 1, 1000000); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = Rows.AsNoTracking();
        if (!includeDeleted) query = query.Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(x => EF.Functions.ILike(x.Data.ReagentName, term, "\\") || EF.Functions.ILike(x.Data.MethodName, term, "\\") ||
                (x.Data.CasNumber != null && EF.Functions.ILike(x.Data.CasNumber, term, "\\")) || EF.Functions.ILike(x.Data.Manufacturer, term, "\\") ||
                (x.Data.ProductCode != null && EF.Functions.ILike(x.Data.ProductCode, term, "\\")) || EF.Functions.ILike(x.Data.LotNumber, term, "\\") ||
                (x.Data.StorageLocation != null && EF.Functions.ILike(x.Data.StorageLocation, term, "\\")) || EF.Functions.ILike(x.Data.Responsible, term, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(filter?.Laboratory)) query = query.Where(x => x.Data.Laboratory == filter.Laboratory);
        var methods = await query.Select(x => x.Data.MethodName).Distinct().OrderBy(x => x).ToArrayAsync(ct).ConfigureAwait(false);
        var locations = await query.Where(x => x.Data.StorageLocation != null && x.Data.StorageLocation != "").Select(x => x.Data.StorageLocation!).Distinct().OrderBy(x => x).ToArrayAsync(ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(filter?.Method)) query = query.Where(x => x.Data.MethodName == filter.Method);
        if (!string.IsNullOrWhiteSpace(filter?.Location)) query = query.Where(x => x.Data.StorageLocation == filter.Location);
        var today = Today;
        var soon = today.AddDays(30);
        var operational = query.Where(x => !x.IsDeleted).Select(x => new
        {
            State = x.Data.Status == ChemicalSupplyStatuses.Discarded || x.Data.Status == ChemicalSupplyStatuses.Quarantine
                ? x.Data.Status : x.Data.Status == ChemicalSupplyStatuses.Expired || x.Data.ManufacturerExpiryDate < today || x.Data.AfterOpeningExpiryDate < today
                    ? ChemicalSupplyStatuses.Expired : x.Data.AvailableQuantity == 0 ? ChemicalSupplyStatuses.Depleted : x.Data.Status,
            Expiry = x.Data.ManufacturerExpiryDate == null ? x.Data.AfterOpeningExpiryDate : x.Data.AfterOpeningExpiryDate == null || x.Data.ManufacturerExpiryDate <= x.Data.AfterOpeningExpiryDate
                ? x.Data.ManufacturerExpiryDate : x.Data.AfterOpeningExpiryDate,
        });
        var counts = await operational.GroupBy(x => new { x.State, IsSoon = x.State == ChemicalSupplyStatuses.Available && x.Expiry >= today && x.Expiry <= soon })
            .Select(g => new { g.Key.State, g.Key.IsSoon, Total = g.Count() }).ToArrayAsync(ct).ConfigureAwait(false);
        // Only aggregate buckets cross the wire; inventory rows stay paginated on the server.
        var overview = new ChemicalSupplyOverview(counts.Sum(x => x.Total), counts.Where(x => x.State == ChemicalSupplyStatuses.Available).Sum(x => x.Total),
            counts.Where(x => x.IsSoon).Sum(x => x.Total), counts.Where(x => x.State == ChemicalSupplyStatuses.Expired).Sum(x => x.Total),
            counts.Where(x => x.State == ChemicalSupplyStatuses.Quarantine).Sum(x => x.Total), counts.Where(x => x.State == ChemicalSupplyStatuses.Depleted).Sum(x => x.Total));
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => (x.Data.Status == ChemicalSupplyStatuses.Discarded || x.Data.Status == ChemicalSupplyStatuses.Quarantine
                ? x.Data.Status : x.Data.Status == ChemicalSupplyStatuses.Expired || x.Data.ManufacturerExpiryDate < today || x.Data.AfterOpeningExpiryDate < today
                    ? ChemicalSupplyStatuses.Expired : x.Data.AvailableQuantity == 0 ? ChemicalSupplyStatuses.Depleted : x.Data.Status) == status);
        if (filter?.Expiry == "soon") query = query.Where(x => !x.IsDeleted && x.Data.Status == ChemicalSupplyStatuses.Available && x.Data.AvailableQuantity > 0 &&
            (x.Data.ManufacturerExpiryDate == null || x.Data.ManufacturerExpiryDate >= today) && (x.Data.AfterOpeningExpiryDate == null || x.Data.AfterOpeningExpiryDate >= today) &&
            (x.Data.ManufacturerExpiryDate <= soon || x.Data.AfterOpeningExpiryDate <= soon));
        else if (filter?.Expiry == "missing") query = query.Where(x => x.Data.ManufacturerExpiryDate == null && x.Data.AfterOpeningExpiryDate == null);
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var ordered = filter?.Sort switch
        {
            "name" => query.OrderBy(x => x.Data.ReagentName).ThenBy(x => x.Id),
            "expiry" => query.OrderBy(x => x.Data.ManufacturerExpiryDate == null && x.Data.AfterOpeningExpiryDate == null)
                .ThenBy(x => x.Data.ManufacturerExpiryDate == null ? x.Data.AfterOpeningExpiryDate : x.Data.AfterOpeningExpiryDate == null || x.Data.ManufacturerExpiryDate <= x.Data.AfterOpeningExpiryDate
                    ? x.Data.ManufacturerExpiryDate : x.Data.AfterOpeningExpiryDate).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id),
        };
        var rows = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct).ConfigureAwait(false);
        return new(rows.Select(ToDto).ToArray(), page, pageSize, total) { Overview = overview, Methods = methods, Locations = locations, AsOfDate = today };
    }

    public async Task<OperationResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Rows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        return row is null ? Failure(ErrorCodes.NotFound, "No se encontró el suministro.") : OperationResult.Success(ToDto(row));
    }

    public async Task<OperationResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (!await Rows.AnyAsync(x => x.Id == id, ct).ConfigureAwait(false))
            return OperationResult.Failure<IReadOnlyList<ChemicalSupplyHistory>>(new(ErrorCodes.NotFound, "No se encontró el suministro."));
        var rows = await (from audit in db.Set<ChemicalSupplyAuditRow>().AsNoTracking()
                          join user in db.Users on audit.ActorUserId equals user.Id
                          where audit.SupplyId == id
                          orderby audit.At descending, audit.Id
                          select new { Audit = audit, user.Name }).ToListAsync(ct).ConfigureAwait(false);
        return OperationResult.Success<IReadOnlyList<ChemicalSupplyHistory>>(rows.Select(x => new ChemicalSupplyHistory(x.Audit.Id,
            x.Audit.Action, x.Audit.ActorUserId, x.Name, x.Audit.At, x.Audit.Reason,
            x.Audit.BeforeJson is null ? null : JsonSerializer.Deserialize<ChemicalSupplyData>(x.Audit.BeforeJson),
            JsonSerializer.Deserialize<ChemicalSupplyData>(x.Audit.AfterJson)!)).ToArray());
    }

    public async Task<OperationResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, int actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ChemicalSupplyRules.Validate(request.Data) is { } error) return OperationResult.Failure<ChemicalSupply>(error);
        if (request.Id == Guid.Empty || actor <= 0) return Failure(ErrorCodes.ValidationError, "La solicitud o el responsable de la operación no es válido.");
        var existing = await Rows.SingleOrDefaultAsync(x => x.Id == request.Id, ct).ConfigureAwait(false);
        if (existing is not null) return existing.Data == request.Data && !existing.IsDeleted && existing.ReplacedById is null
            ? OperationResult.Success(ToDto(existing)) : Failure(ErrorCodes.Conflict, "Este identificador ya fue utilizado. Actualice la tabla.");
        var row = NewRow(request.Id, request.Data);
        db.Add(row); Audit(row, "Registro", actor, null, null);
        return await SaveAsync(row, ct).ConfigureAwait(false);
    }

    public async Task<OperationResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, int actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ChemicalSupplyRules.Validate(request.Data) is { } error) return OperationResult.Failure<ChemicalSupply>(error);
        if (request.Id != id || !ChemicalSupplyRules.ValidReason(request.Reason)) return Failure(ErrorCodes.ValidationError, "Indique el motivo del cambio (máximo 1000 caracteres).");
        var row = await Rows.SingleOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (Check(row, request.Version) is { } failed) return failed;
        var before = row!.Data;
        row.Data = request.Data; Touch(row); Audit(row, "Edición", actor, request.Reason, before);
        return await SaveAsync(row, ct).ConfigureAwait(false);
    }

    public async Task<OperationResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, int actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ChemicalSupplyRules.ValidReason(request.Reason)) return Failure(ErrorCodes.ValidationError, "Indique el motivo de eliminación (máximo 1000 caracteres).");
        var row = await Rows.SingleOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (Check(row, request.Version) is { } failed) return failed;
        row!.IsDeleted = true; Touch(row); Audit(row, "Eliminación", actor, request.Reason, row.Data);
        return await SaveAsync(row, ct).ConfigureAwait(false);
    }

    public async Task<OperationResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, int actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ChemicalSupplyRules.Validate(request.Data) is { } error) return OperationResult.Failure<ChemicalSupply>(error);
        if (request.ReplacementId == Guid.Empty || request.ReplacementId == id || !ChemicalSupplyRules.ValidReason(request.Reason))
            return Failure(ErrorCodes.ValidationError, "Indique un nuevo registro y el motivo del reemplazo (máximo 1000 caracteres).");
        var row = await Rows.SingleOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        var replacement = await Rows.SingleOrDefaultAsync(x => x.Id == request.ReplacementId, ct).ConfigureAwait(false);
        if (row?.ReplacedById == request.ReplacementId && replacement is not null && replacement.Data == request.Data)
            return OperationResult.Success(ToDto(replacement));
        if (Check(row, request.Version) is { } failed) return failed;
        if (replacement is not null) return Failure(ErrorCodes.Conflict, "El identificador del reemplazo ya fue utilizado.");
        replacement = NewRow(request.ReplacementId, request.Data);
        db.Add(replacement);
        var before = row!.Data;
        row.Data = before with { Status = ChemicalSupplyStatuses.Discarded };
        row.ReplacedById = replacement.Id; Touch(row);
        Audit(row, "Reemplazo", actor, request.Reason + " · Nuevo registro: " + replacement.Id, before);
        Audit(replacement, "Registro por reemplazo", actor, request.Reason + " · Registro anterior: " + row.Id, null);
        return await SaveAsync(replacement, ct).ConfigureAwait(false);
    }

    private ChemicalSupplyRow NewRow(Guid id, ChemicalSupplyData data) => new()
    { Id = id, Version = Guid.NewGuid(), Data = data, CreatedAt = clock.GetUtcNow(), UpdatedAt = clock.GetUtcNow() };
    private void Touch(ChemicalSupplyRow row) { row.Version = Guid.NewGuid(); row.UpdatedAt = clock.GetUtcNow(); }
    private ChemicalSupply ToDto(ChemicalSupplyRow row) => new(row.Id, row.Version, row.Data,
        ChemicalSupplyStatuses.Effective(row.Data, Today), row.ReplacedById, row.IsDeleted, row.CreatedAt, row.UpdatedAt);
    private static OperationResult<ChemicalSupply>? Check(ChemicalSupplyRow? row, Guid version) => row switch
    {
        null => Failure(ErrorCodes.NotFound, "No se encontró el suministro."),
        { IsDeleted: true } or { ReplacedById: not null } => Failure(ErrorCodes.InvalidState, "El registro fue eliminado o reemplazado; su historial se conserva."),
        _ when row.Version != version || version == Guid.Empty => Failure(ErrorCodes.Conflict, "Otra persona modificó este suministro. Actualice la tabla antes de continuar."),
        _ => null,
    };
    private void Audit(ChemicalSupplyRow row, string action, int actor, string? reason, ChemicalSupplyData? before) =>
        db.Add(new ChemicalSupplyAuditRow { Id = Guid.NewGuid(), SupplyId = row.Id, Action = action, ActorUserId = actor,
            At = clock.GetUtcNow(), Reason = reason, BeforeJson = before is null ? null : JsonSerializer.Serialize(before), AfterJson = JsonSerializer.Serialize(row.Data) });
    private async Task<OperationResult<ChemicalSupply>> SaveAsync(ChemicalSupplyRow row, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct).ConfigureAwait(false); return OperationResult.Success(ToDto(row)); }
        catch (DbUpdateConcurrencyException)
        { return Failure(ErrorCodes.Conflict, "Otra persona modificó este suministro. Actualice la tabla antes de continuar."); }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        { return Failure(ErrorCodes.Conflict, "La solicitud ya fue registrada. Actualice la tabla antes de continuar."); }
    }
    private static OperationResult<ChemicalSupply> Failure(string code, string message) => OperationResult.Failure<ChemicalSupply>(new(code, message));
}
