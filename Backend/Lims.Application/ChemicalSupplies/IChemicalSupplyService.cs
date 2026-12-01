using Lims.Application.Common;
using Lims.Contracts.ChemicalSupplies;

namespace Lims.Application.ChemicalSupplies;

public interface IChemicalSupplyService
{
    Task<ChemicalSupplyPage> ListAsync(string? search, string? status, bool includeDeleted, int page, int pageSize, CancellationToken ct, ChemicalSupplyFilter? filter = null);
    Task<OperationResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct);
    Task<OperationResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct);
    Task<OperationResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, int actor, CancellationToken ct);
    Task<OperationResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, int actor, CancellationToken ct);
    Task<OperationResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, int actor, CancellationToken ct);
    Task<OperationResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, int actor, CancellationToken ct);
}
