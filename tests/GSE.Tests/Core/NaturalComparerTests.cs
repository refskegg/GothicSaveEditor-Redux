using GSE.Core.ZenGin;

namespace GSE.Tests.Core;

public class NaturalComparerTests
{
    [Fact]
    public void Compare_HandlesNaturalNumbers_AndCaseSensitivity()
    {
        Assert.True(NaturalStringComparer.Compare("item2", "item10", ignoreCase: false) < 0);
        Assert.True(NaturalStringComparer.Compare("ITEM2", "item10", ignoreCase: true) < 0);
        Assert.Equal(0, NaturalStringComparer.Compare("MIS_Test_01", "mis_test_01", ignoreCase: true));
    }

    [Fact]
    public void Compare_Handles30DigitNumbersWithoutOverflow()
    {
        string a = "VAR_100000000000000000000000000001";
        string b = "VAR_100000000000000000000000000002";
        Assert.True(NaturalStringComparer.Compare(a, b, ignoreCase: true) < 0);
    }
}
