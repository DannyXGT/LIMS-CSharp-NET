using Lims.Contracts.ReferencePreparations;

namespace Lims.Desktop.Presentation;

internal static class StockSourceSearchPresentation
{
    public static string Summary(StockSourcePage page, int loaded)
    {
        var eligible = $"Mostrando {loaded} de {page.TotalCount} estándares utilizables por pesada. La búsqueda consulta todo el catálogo.";
        if (page.Exclusions is null) return eligible + " El servidor no informa los motivos de exclusión; solicite actualizar la API para consultarlos.";
        if (page.Exclusions.Count == 0) return eligible;
        return eligible + Environment.NewLine + "Otros registros encontrados: " + string.Join("; ", page.Exclusions.Select(group =>
            $"{group.Count}: {Reason(group.Reason)}")) + ".";
    }

    private static string Reason(string reason) => reason switch
    {
        "archived" => "archivados (cada frasco se evalúa por separado)",
        "inactive" => "estado no habilitado para uso",
        "commercial" => "producto comercial (revise la opción Comercial / comprado)",
        "no_balance" => "sin saldo disponible",
        "expired" => "vigencia vencida",
        "volume_inventory" => "inventario en mL/L: este formulario calcula por peso; se requieren datos de conversión documentados para utilizarlo por pesada",
        "unsupported_unit" => "unidad de inventario no compatible con g, mg o µg",
        _ => "no utilizables por pesada; revise la ficha del estándar",
    };
}
