using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

public sealed class MoneyTests
{
    private static Money Sum(long minorUnits) => Money.Create(minorUnits, Currency.UZS);

    [Fact]
    public void Adds_amounts_in_the_same_currency()
    {
        var result = Sum(150_000).Add(Sum(50_000));

        Assert.True(result.IsSuccess);
        Assert.Equal(Sum(200_000), result.Value);
    }

    [Fact]
    public void Subtracts_and_can_go_negative()
    {
        var result = Sum(100).Subtract(Sum(250));

        Assert.True(result.IsSuccess);
        Assert.Equal(-150, result.Value.MinorUnits);
        Assert.True(result.Value.IsNegative);
    }

    [Fact]
    public void Overflow_is_a_failure_not_a_silent_wraparound()
    {
        var result = Sum(long.MaxValue).Add(Sum(1));

        Assert.True(result.IsFailure);
        Assert.Equal(MoneyErrors.Overflow, result.Error);
    }

    [Fact]
    public void Negating_min_value_is_a_failure()
    {
        var result = Sum(long.MinValue).Negate();

        Assert.True(result.IsFailure);
        Assert.Equal("money.overflow", result.Error.Code);
    }

    [Fact]
    public void Money_without_currency_cannot_be_created()
    {
        Assert.Throws<ArgumentException>(() => Money.Create(100, default));
    }

    [Fact]
    public void Only_supported_currencies_are_accepted()
    {
        Assert.True(Currency.FromCode("UZS").IsSuccess);

        var usd = Currency.FromCode("USD");
        Assert.True(usd.IsFailure);
        Assert.Equal("money.unsupported_currency", usd.Error.Code);
        Assert.True(Currency.FromCode(null).IsFailure);
    }

    [Fact]
    public void Uzs_has_two_minor_digits_by_iso_4217()
    {
        Assert.Equal(2, Currency.UZS.MinorUnitDigits);
    }

    [Fact]
    public void Reading_value_of_failed_result_throws()
    {
        var failed = Result.Failure<Money>(MoneyErrors.Overflow);

        Assert.Throws<InvalidOperationException>(() => failed.Value);
    }

    [Fact]
    public void Money_is_compared_by_value()
    {
        Assert.Equal(Sum(1_000), Sum(1_000));
        Assert.NotEqual(Sum(1_000), Sum(1_001));
    }
}
