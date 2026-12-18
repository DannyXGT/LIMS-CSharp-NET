using Lims.Contracts.ReferencePreparations;

namespace Lims.Application.Tests.ReferenceMaterials;

public sealed class SolutionGroupCalculatorTests
{
    [Fact]
    public void MultipleStandardsShareAforoKeepSeparateResultsAndAggregateRepeatedPhysicalOrigins()
    {
        var source = Source(); var standard = Source();
        var part = Part(source, 10, 20) with { InternalStandard = new(standard.Id, standard.Version, 2, "mL"),
            AdditionalInternalStandards = [new(source.Id, source.Version, .003m, "L"), new(standard.Id, standard.Version, 1, "mL")] };
        var result = SolutionGroupCalculator.Calculate(new(1, [part]), [source, standard]);
        var solution = Assert.Single(result.Parts);
        Assert.Equal(3, solution.AllInternalStandards.Count);
        Assert.Equal(50, solution.Results[0].Concentration);
        Assert.Collection(solution.AllInternalStandards,
            s => Assert.Equal(10m, s.Results[0].Concentration),
            s => Assert.Equal(15m, s.Results[0].Concentration),
            s => Assert.Equal(5m, s.Results[0].Concentration));
        Assert.Equal(13, result.Debits.Single(d => d.Source.Id == source.Id).Quantity);
        Assert.Equal(3, result.Debits.Single(d => d.Source.Id == standard.Id).Quantity);
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part with { FinalVolume = 15 }]), [source, standard]));
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.Equal(3, System.Text.Json.JsonSerializer.Deserialize<SolutionCalculation>(json)!.Parts[0].AllInternalStandards.Count);
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part with {
            AdditionalInternalStandards = [new(source.Id, Guid.NewGuid(), 1, "mL")] }]), [source, standard]));
    }
    [Fact]
    public void InternalStandardSharesAforoButKeepsItsConcentrationAndPhysicalDebit()
    {
        var source = Source(); var standard = Source();
        var part = Part(source, 10, 100) with { SolventId = 4,
            InternalStandard = new(standard.Id, standard.Version, .002m, "L") };
        var result = SolutionGroupCalculator.Calculate(new(1, [part]), [source, standard], [new(4, "Metanol", "MeOH", true, 0)]);
        Assert.Equal(10, result.Parts[0].Results[0].Concentration);
        Assert.Equal(2, result.Parts[0].InternalStandard!.Results[0].Concentration);
        Assert.Equal("MeOH", result.Parts[0].Solvent!.Abbreviation);
        Assert.Equal(2, result.Debits.Count);
        Assert.Equal(98, result.Debits.Single(d => d.Source.Id == standard.Id).RemainingVolume);
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part with { FinalVolume = 11 }]), [source, standard], [new(4, "Metanol", "MeOH", true, 0)]));
    }

    [Fact]
    public void StandardAndPrincipalFromSameBottleAggregateConsumptionAcrossSolutions()
    {
        var source = Source() with { AvailableVolume = 25 };
        var part = Part(source, 10, 100) with { InternalStandard = new(source.Id, source.Version, 5, "mL") };
        var result = SolutionGroupCalculator.Calculate(new(1, [part, part]), [source]);
        Assert.Equal(30, Assert.Single(result.Debits).Quantity);
        Assert.False(result.HasSufficientVolume);
    }

    [Fact]
    public void InvalidStandardOrSolventCannotEnterTheCalculation()
    {
        var source = Source(); var standard = Source();
        var part = Part(source, 10, 100) with { InternalStandard = new(standard.Id, standard.Version, 1, "mL") };
        foreach (var invalid in new[] { standard with { Kind = "Stock" }, standard with { MethodId = 2 },
            standard with { Version = Guid.NewGuid() }, standard with { Analytes = [] } })
            Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part]), [source, invalid]));
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part with { SolventId = 999 }]), [source, standard], []));
    }

    [Fact]
    public void CommercialInternalStandardRequiresAnExplicitIntermediateRole()
    {
        var source = Source(); var standard = Source() with { Kind = "CommercialMix", IsCommercialIntermediate = true };
        var part = Part(source, 10, 100) with { InternalStandard = new(standard.Id, standard.Version, 1, "mL") };
        Assert.NotNull(SolutionGroupCalculator.Calculate(new(1, [part]), [source, standard]).Parts[0].InternalStandard);
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part]), [source, standard with { IsCommercialIntermediate = false }]));
    }

    [Fact]
    public void IndependentSolutionsRetainOwnAforoEveryAnalyteAndExplicitInternalRole()
    {
        var source = Source();
        var result = SolutionGroupCalculator.Calculate(new(1, [Part(source, 10, 100, true), Part(source, 15, 50)]), [source]);
        Assert.Equal(2, result.Parts.Count);
        Assert.Equal(10, result.Parts[0].Results[0].Concentration);
        Assert.Equal(30, result.Parts[1].Results[0].Concentration);
        Assert.Equal(3, result.Parts[0].Results[1].Concentration);
        Assert.True(result.Parts[0].IsInternalStandard); Assert.False(result.Parts[1].IsInternalStandard);
        var debit = Assert.Single(result.Debits); Assert.Equal(25, debit.Quantity); Assert.Equal(75, debit.RemainingVolume);
        Assert.Equal(source.Analytes[0].MaterialId, result.Parts[1].Results[0].MaterialId);
        Assert.Equal("LOT-A", result.Parts[0].Results[0].Lot);
    }
    [Fact]
    public void ConversionsPreserveOriginalConcentrationUnitAndDecimalPrecision()
    {
        var source = Source() with { VolumeUnit = "L", AvailableVolume = 1, Analytes = [new(Guid.NewGuid(), "A", null, "L", 1m, "g/L")] };
        var part = Part(source, .001m, 3) with { VolumeUnit = "L" };
        var result = SolutionGroupCalculator.Calculate(new(1, [part]), [source]);
        Assert.Equal(1m / 3m, result.Parts[0].Results[0].Concentration);
        Assert.Equal("g/L", result.Parts[0].Results[0].Unit);
        Assert.Equal(.999m, result.Debits[0].RemainingVolume);
    }
    [Fact]
    public void RepeatedOriginIsValidatedByAggregateDebitAndNotPerRowOrAnalyte()
    {
        var source = Source(); var part = Part(source, 60, 100);
        var result = SolutionGroupCalculator.Calculate(new(1, [part, part]), [source]);
        Assert.False(result.HasSufficientVolume); Assert.Equal(-20, Assert.Single(result.Debits).RemainingVolume);
    }
    [Fact]
    public void UnsupportedSourcesUnitsVersionsQuantitiesAndIncompleteGroupsAreRejected()
    {
        var source = Source(); var part = Part(source, 10, 100);
        foreach (var invalid in new[] { part with { VolumeTaken = -1 }, part with { VolumeTaken = 101 }, part with { FinalVolume = 0 },
            part with { VolumeUnit = "g" }, part with { FinalVolumeUnit = "mg/L" }, part with { SourceVersion = Guid.NewGuid() } })
            Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [invalid]), [source]));
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, []), [source]));
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(2, [part]), [source]));
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part]), [source with { Kind = "Stock" }]));
        Assert.Throws<ArgumentException>(() => SolutionGroupCalculator.Calculate(new(1, [part]), [source with { Analytes = [source.Analytes[0] with { Unit = "%" }] }]));
    }
    private static SolutionPartRequest Part(IntermediateSource s, decimal taken, decimal final, bool internalStandard = false) => new(s.Id, s.Version, taken, "mL", final, "mL", internalStandard);
    private static IntermediateSource Source() => new(Guid.NewGuid(), "Intermedia", "INT-TEST", "Multianalito", 1, "Ensayo", 100, 100, "mL", new(2026, 1, 1), new(2099, 1, 1), Guid.NewGuid(),
        [new(Guid.NewGuid(), "A", "64-17-5", "LOT-A", 100, "mg/L"), new(Guid.NewGuid(), "B", "50-00-0", "LOT-B", 30, "mg/L")]);
}
