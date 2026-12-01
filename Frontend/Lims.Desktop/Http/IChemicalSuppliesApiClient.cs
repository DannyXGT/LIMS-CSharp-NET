using Lims.Contracts.ChemicalSupplies;

namespace Lims.Desktop.Http;

public interface IChemicalSuppliesApiClient
{
    Task<ApiCallResult<ChemicalSupplyPage>> ListAsync(string? search, string? status, bool includeDeleted, int page, CancellationToken ct, ChemicalSupplyFilter? filter = null);
    Task<ApiCallResult<ChemicalSupply>> GetAsync(Guid id, CancellationToken ct);
    Task<ApiCallResult<IReadOnlyList<ChemicalSupplyHistory>>> HistoryAsync(Guid id, CancellationToken ct);
    Task<ApiCallResult<ChemicalSupply>> CreateAsync(SaveChemicalSupplyRequest request, CancellationToken ct);
    Task<ApiCallResult<ChemicalSupply>> UpdateAsync(Guid id, SaveChemicalSupplyRequest request, CancellationToken ct);
    Task<ApiCallResult<ChemicalSupply>> ReplaceAsync(Guid id, ReplaceChemicalSupplyRequest request, CancellationToken ct);
    Task<ApiCallResult<ChemicalSupply>> DeleteAsync(Guid id, DeleteChemicalSupplyRequest request, CancellationToken ct);
}
