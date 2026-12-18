using Lims.Contracts.Physical;
using ZXing.Common;
using ZXing.OneD;

namespace Lims.Desktop.Tests;

public sealed class PhysicalFormBarcodeTests
{
    [Fact]public void FormIdentitySurvivesCode128AndScannerFramingWithoutMatchingSampleOrJob()
    {
        var id=Guid.Parse("11111111-2222-3333-4444-555555555555");var value=PhysicalBarcode.Form(id);
        var modules=new Code128Writer().encode(value);var row=new BitArray(modules.Length+40);
        for(var i=0;i<modules.Length;i++)if(modules[i])row[i+20]=true;
        var decoded=new Code128Reader().decodeRow(0,row,null);Assert.Equal(value,decoded.Text);
        Assert.Equal(id,PhysicalBarcode.FormId("]C0"+decoded.Text.ToLowerInvariant()+"\r\n"));
        Assert.Null(PhysicalBarcode.StickerId(value));Assert.False(PhysicalBarcode.IsWorksheet(value));
    }
    [Theory][InlineData("PF00000000000000000000000000000000")][InlineData("GUAT26000001")][InlineData("PH123ZZ")][InlineData("PF1111111122223333444455555555555Z")][InlineData("11111111-2222-3333-4444-555555555555")]
    public void RejectsOtherNamespacesEmptyIdentityAndCorruptForms(string code)=>Assert.Null(PhysicalBarcode.FormId(code));
}
