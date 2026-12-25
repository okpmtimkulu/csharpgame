using Kestrel.Bank;
using Xunit;

public class FeeCalculatorTests(IFeeCalculator fees)
{
    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(250000)]
    public void Eft_has_a_flat_fee(decimal amount)
    {
        Assert.Equal(2.50m, fees.FeeFor("eft", amount));
    }

    [Theory]
    [InlineData(50, 0)]
    [InlineData(100, 0)]
    [InlineData(100.01, 5)]
    [InlineData(500, 5)]
    [InlineData(2000, 20)]
    [InlineData(5000, 50)]
    [InlineData(90000, 50)]
    public void Instant_costs_one_percent_between_a_minimum_and_a_maximum(decimal amount, decimal expected)
    {
        Assert.Equal(expected, fees.FeeFor("instant", amount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void The_amount_must_be_positive(decimal amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => fees.FeeFor("eft", amount));
    }

    [Fact]
    public void An_unknown_rail_is_refused()
    {
        Assert.Throws<ArgumentException>(() => fees.FeeFor("pigeon", 100m));
    }
}
