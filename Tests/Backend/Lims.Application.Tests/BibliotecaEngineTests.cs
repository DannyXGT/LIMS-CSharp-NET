using Lims.Application.Planning;
using Lims.Contracts.Planning;

namespace Lims.Application.Tests;

public sealed class BibliotecaEngineTests
{
    [Theory]
    [InlineData("7440-43-9",true)] [InlineData("7439-92-1",true)] [InlineData("605-50-5",true)]
    [InlineData("7440-43-8",false)] [InlineData("NPEO",false)] [InlineData("",false)] [InlineData("01-11-9",false)]
    public void CasRequiresExactIdentityAndChecksum(string cas,bool expected)=>Assert.Equal(expected,BibliotecaEngine.ValidCas(cas));
    [Fact]public void MethodKeepsEditionAndModifiedAndCasSignaturesCompareActualSets()
    {
        Assert.Equal(BibliotecaEngine.Method("- CPSC-CH-C1001-09.4, Modified."),BibliotecaEngine.Method("CPSC-CH-C1001-09.4 Modified"));
        Assert.NotEqual(BibliotecaEngine.Method("CPSC-CH-C1001-09.4 Modified"),BibliotecaEngine.Method("CPSC-CH-C1001-09.3"));
        Assert.NotEqual(BibliotecaEngine.Signature(["7440-43-9"]),BibliotecaEngine.Signature(["7439-92-1"]));
        Assert.Equal(BibliotecaEngine.Signature(["7440-43-9","7439-92-1"]),BibliotecaEngine.Signature(["7439-92-1","7440-43-9","7440-43-9"]));
    }
    [Fact]public void PredictionsNeverBecomeTrainingAndExplicitTipsOutranksHistory()
    {
        var request=new ReportTestRequest("SYNTH","A","Phthalates","METHOD",ExplicitCas:[new("7440-43-9","Cd","TIPS")]);
        var prediction=new BibliotecaObservation(request,[new("7439-92-1","Pb","Prediction")],"PROPUESTO");
        var result=BibliotecaEngine.Resolve(request,null,[prediction],[],new Dictionary<string,IReadOnlyList<BibliotecaCas>>());
        Assert.Equal("CONFIRMADO_TIPS",result.DecisionStatus);Assert.Equal("7440-43-9",Assert.Single(result.AnalitoCandidates).Cas);Assert.Empty(result.PanelAlternatives);
        Assert.Equal("SIN_EVIDENCIA",BibliotecaEngine.Resolve(request with{ExplicitCas=null},null,[prediction],[],new Dictionary<string,IReadOnlyList<BibliotecaCas>>()).DecisionStatus);
    }
    [Fact]public void MissingMethodIsUncertainAndDifferentBuyerCannotInheritPanel()
    {
        var request=new ReportTestRequest("SYNTH","A","Bisphenols",Buyer:"OTHER");
        var observation=new BibliotecaObservation(request with{Buyer="O5 GROUP",TestMethod="EN ISO 11936:2023"},[new("80-05-7","BPA","AFIRM")],"RESULTADO_AFIRM");
        var result=BibliotecaEngine.Resolve(request,null,[observation],[],new Dictionary<string,IReadOnlyList<BibliotecaCas>>());Assert.Empty(result.AnalitoCandidates);
        var regulatory=BibliotecaEngine.Resolve(request with{TestMethod="REACH Annex XVII"},null,[],[],new Dictionary<string,IReadOnlyList<BibliotecaCas>>());Assert.Contains(regulatory.Warnings,w=>w.Contains("regulatoria",StringComparison.Ordinal));
    }
    [Theory][InlineData("ANALYTICAL / INORGANIC")][InlineData("ANALYTICAL / ORGANIC")][InlineData("PHYSICAL")]
    public void ImportedLaboratoryNamesUseExistingOperationalDepartments(string name)=>Assert.True(PlanningImportRules.IsProgramLaboratory(name));
}
