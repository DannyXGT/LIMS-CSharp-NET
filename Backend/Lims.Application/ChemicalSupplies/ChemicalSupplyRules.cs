using Lims.Application.Common;
using Lims.Contracts.ChemicalSupplies;
using Lims.Contracts.Errors;

namespace Lims.Application.ChemicalSupplies;

public static class ChemicalSupplyRules
{
    public static OperationError? Validate(ChemicalSupplyData? data)
    {
        if (data is null) return new(ErrorCodes.ValidationError, "Complete los datos del suministro.");
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!ChemicalSupplyLaboratories.All.Contains(data.Laboratory, StringComparer.Ordinal))
            errors[nameof(data.Laboratory)] = ["Seleccione un laboratorio válido."];
        Text(nameof(data.MethodName), data.MethodName, 200, true);
        Text(nameof(data.ReagentName), data.ReagentName, 300, true);
        Text(nameof(data.CasNumber), data.CasNumber, 60);
        Text(nameof(data.Manufacturer), data.Manufacturer, 200, true);
        Text(nameof(data.ProductCode), data.ProductCode, 100);
        Text(nameof(data.LotNumber), data.LotNumber, 100, true);
        Text(nameof(data.PurityGrade), data.PurityGrade, 100);
        Text(nameof(data.Concentration), data.Concentration, 150);
        Text(nameof(data.Unit), data.Unit, 30, true);
        Text(nameof(data.StorageConditions), data.StorageConditions, 500);
        Text(nameof(data.StorageLocation), data.StorageLocation, 200);
        Text(nameof(data.Responsible), data.Responsible, 200, true);
        Text(nameof(data.Notes), data.Notes, 4000);
        if (!ChemicalSupplyStatuses.All.Contains(data.Status, StringComparer.Ordinal)) errors[nameof(data.Status)] = ["Seleccione un estado válido."];
        if (data.ReceivedDate == default) errors[nameof(data.ReceivedDate)] = ["Indique la fecha de recepción."];
        if (data.ReceivedQuantity <= 0 || data.ReceivedQuantity > 999999999999m || decimal.Round(data.ReceivedQuantity, 6) != data.ReceivedQuantity)
            errors[nameof(data.ReceivedQuantity)] = ["La cantidad recibida debe ser positiva y tener como máximo 6 decimales."];
        if (data.AvailableQuantity < 0 || data.AvailableQuantity > data.ReceivedQuantity || decimal.Round(data.AvailableQuantity, 6) != data.AvailableQuantity)
            errors[nameof(data.AvailableQuantity)] = ["La cantidad disponible debe estar entre cero y la recibida, con un máximo de 6 decimales."];
        if (data.Status == ChemicalSupplyStatuses.Depleted && data.AvailableQuantity != 0)
            errors[nameof(data.AvailableQuantity)] = ["Un suministro agotado debe tener cantidad disponible igual a cero."];
        if (data.OpenedDate < data.ReceivedDate) errors[nameof(data.OpenedDate)] = ["La apertura no puede ser anterior a la recepción."];
        if (data.AfterOpeningExpiryDate is not null && (data.OpenedDate is null || data.AfterOpeningExpiryDate < data.OpenedDate))
            errors[nameof(data.AfterOpeningExpiryDate)] = ["Indique una apertura y un vencimiento posterior o igual a ella."];
        return errors.Count == 0 ? null : new(ErrorCodes.ValidationError, "Revise los campos del formulario.", errors);

        void Text(string key, string? value, int max, bool required = false)
        {
            if (required && string.IsNullOrWhiteSpace(value)) errors[key] = ["Este campo es obligatorio."];
            else if (value?.Length > max) errors[key] = [$"Use como máximo {max} caracteres."];
        }
    }

    public static bool ValidReason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Length <= 1000;
}
