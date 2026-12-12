using FileGuard.Core.Detection;

namespace FileGuard.UnitTests.Detection;

public class EntropyCalculatorTests
{
    [Fact]
    public void NoBytes_HasZeroEntropy()
    {
        Assert.Equal(0, EntropyCalculator.Calculate(new long[256]));
    }

    [Fact]
    public void OneRepeatedByteValue_HasZeroEntropy()
    {
        var counts = new long[256];
        counts[0] = 1000;

        Assert.Equal(0, EntropyCalculator.Calculate(counts));
    }

    [Fact]
    public void TwoByteValuesEquallyOften_HaveOneBitOfEntropy()
    {
        var counts = new long[256];
        counts[10] = 500;
        counts[200] = 500;

        Assert.Equal(1.0, EntropyCalculator.Calculate(counts), precision: 10);
    }

    [Fact]
    public void EveryByteValueEquallyOften_HasEightBitsOfEntropy()
    {
        var counts = new long[256];
        Array.Fill(counts, 7L);

        Assert.Equal(8.0, EntropyCalculator.Calculate(counts), precision: 10);
    }

    [Fact]
    public void UnevenSplit_MatchesTheFormula()
    {
        // p = 0.75 and 0.25: -(0.75 * log2(0.75) + 0.25 * log2(0.25)) = 0.811278...
        var counts = new long[256];
        counts[1] = 3;
        counts[2] = 1;

        Assert.Equal(0.8112781244591328, EntropyCalculator.Calculate(counts), precision: 10);
    }

    [Fact]
    public void OnlyTheProportionsMatter_NotTheTotal()
    {
        var small = new long[256];
        small[1] = 3;
        small[2] = 1;
        var large = new long[256];
        large[1] = 3_000_000;
        large[2] = 1_000_000;

        Assert.Equal(EntropyCalculator.Calculate(small), EntropyCalculator.Calculate(large), precision: 10);
    }
}
