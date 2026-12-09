using Lims.Contracts.ReferencePreparations;
using Lims.Desktop.Presentation;

namespace Lims.Desktop.Tests;

public sealed class StockSourceSearchPresentationTests
{
    [Fact]
    public void ExplainsVolumeAndArchivedMatchesWithoutClaimingTheCasDoesNotExist()
    {
        var message = StockSourceSearchPresentation.Summary(new([], 1, 25, 0,
            [new("volume_inventory", 1), new("archived", 1)]), 0);
        Assert.Contains("0 de 0", message, StringComparison.Ordinal);
        Assert.Contains("1: inventario en mL/L", message, StringComparison.Ordinal);
        Assert.Contains("datos de conversión documentados", message, StringComparison.Ordinal);
        Assert.Contains("1: archivados", message, StringComparison.Ordinal);
        Assert.DoesNotContain("no existe", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShowsRealLoadedAndTotalCountsAndDistinguishesLegacyApi()
    {
        var legacy = StockSourceSearchPresentation.Summary(new([], 1, 25, 40), 25);
        Assert.Contains("25 de 40", legacy, StringComparison.Ordinal);
        Assert.Contains("todo el catálogo", legacy, StringComparison.Ordinal);
        Assert.Contains("no informa", legacy, StringComparison.Ordinal);
        var current = StockSourceSearchPresentation.Summary(new([], 1, 25, 40, []), 25);
        Assert.DoesNotContain("no informa", current, StringComparison.Ordinal);
        Assert.DoesNotContain("Otros registros", current, StringComparison.Ordinal);
    }
}
