using Kestrel.Bank;
using Xunit;

public class FeeCalculatorTests(IFeeCalculator fees)
{
    [Fact]
    public void Eft_has_a_flat_fee()
    {
        Assert.Equal(2.50m, fees.FeeFor("eft", 1_000m));
    }

    [Theory]
    [InlineData(2000, 20)]
    public void Instant_costs_one_percent(decimal amount, decimal expected)
    {
        Assert.Equal(expected, fees.FeeFor("instant", amount));
    }
}
