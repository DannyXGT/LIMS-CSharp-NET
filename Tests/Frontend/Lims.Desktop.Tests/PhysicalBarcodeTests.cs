using Lims.Contracts.Physical;
using Lims.Desktop.Physical;
using ZXing.Common;
using ZXing.OneD;

namespace Lims.Desktop.Tests;

public sealed class PhysicalBarcodeTests
{
    [Theory][InlineData(1L)][InlineData(2100L)][InlineData(123456789L)][InlineData(9007199254740991L)]
    public void RealCode128LibraryRoundTripsStickerIdentity(long id)
    {
        var value=PhysicalBarcode.Sticker(id);var modules=PhysicalPrintWindow.BarcodeModules(value);var row=new BitArray(modules.Length+40);
        for(var i=0;i<modules.Length;i++)if(modules[i])row[i+20]=true;
        var decoded=new Code128Reader().decodeRow(0,row,null);Assert.NotNull(decoded);Assert.Equal(value,decoded.Text);
    }
}
