using PromoBirzha.Application.Common;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Api.IntegrationTests;

public sealed class MoneyDtoTests
{
    [Fact]
    public void Amount_is_serialized_as_integer_string_without_precision_loss()
    {
        // 2^53 + 1: в number JavaScript это число уже не представимо точно.
        var money = Money.Create(9_007_199_254_740_993, Currency.UZS);

        var dto = MoneyDto.From(money);

        Assert.Equal("9007199254740993", dto.Amount);
        Assert.Equal("UZS", dto.Currency);
    }

    [Fact]
    public void Round_trip_keeps_the_exact_value()
    {
        var money = Money.Create(150_000_000, Currency.UZS);

        var back = MoneyDto.From(money).ToMoney();

        Assert.True(back.IsSuccess);
        Assert.Equal(money, back.Value);
    }

    [Theory]
    [InlineData("12.50")]
    [InlineData("1e6")]
    [InlineData("")]
    [InlineData(" 100")]
    public void Fractional_or_malformed_amount_is_rejected(string amount)
    {
        var result = new MoneyDto(amount, "UZS").ToMoney();

        Assert.True(result.IsFailure);
        Assert.Equal("money.invalid_amount", result.Error.Code);
    }

    [Fact]
    public void Unsupported_currency_is_rejected()
    {
        var result = new MoneyDto("100", "USD").ToMoney();

        Assert.True(result.IsFailure);
        Assert.Equal("money.unsupported_currency", result.Error.Code);
    }
}
