using System.Security.Cryptography;
using System.Text;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Payments.Providers;

namespace PromoBirzha.UnitTests;

public sealed class ProviderPaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Attempt_is_performed_once_and_cancelled_only_from_its_state()
    {
        var payment = ProviderPayment.Create(PaymentProvider.Payme, "abc", null, Guid.CreateVersion7(), 100, Now, Now);
        Assert.False(payment.CancelAfterPerform(CancelReasons.Refund, Now));
        Assert.True(payment.Perform(Now));
        Assert.False(payment.Perform(Now));
        Assert.False(payment.Cancel(CancelReasons.Timeout, Now));
        Assert.True(payment.CancelAfterPerform(CancelReasons.Refund, Now));
        Assert.Equal(ProviderPaymentState.CancelledAfterPerform, payment.State);
        Assert.Equal(CancelReasons.Refund, payment.CancelReason);
    }

    [Fact]
    public void Payme_attempt_times_out_after_12_hours()
    {
        var payment = ProviderPayment.Create(PaymentProvider.Payme, "abc", null, Guid.CreateVersion7(), 100, Now, Now);
        Assert.False(payment.IsTimedOut(Now.AddHours(12)));
        Assert.True(payment.IsTimedOut(Now.AddHours(12).AddSeconds(1)));
    }

    [Fact]
    public void Registered_receipt_is_not_spoiled_by_a_late_failure()
    {
        var payment = ProviderPayment.Create(PaymentProvider.Click, "1", 2, Guid.CreateVersion7(), 100, null, Now);
        var receipt = FiscalReceipt.Create(payment, FiscalReceiptKind.Sale, Now);
        receipt.Register("https://ofd.soliq.uz/check?t=1", null, null, null, null, 0, Now);
        receipt.Fail(-1, "поздно", Now);
        Assert.Equal(FiscalReceiptStatus.Registered, receipt.Status);
    }

    [Theory]
    [InlineData("150000", 15_000_000L)]
    [InlineData("150000.0", 15_000_000L)]
    [InlineData("150000.50", 15_000_050L)]
    [InlineData("0.005", null)]
    [InlineData("-5", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void Click_amount_is_parsed_in_tiyin(string text, long? expected) =>
        Assert.Equal(expected, Checkout.ParseSums(text));

    [Fact]
    public void Checkout_urls_carry_the_top_up_and_amount()
    {
        var topUp = TopUp.Create(Guid.CreateVersion7(), 15_000_000, "UZS", "Payme", Now);
        var payme = new PaymeOptions { MerchantId = "65f0c0ffee0000000000beef", Key = "k", Test = true };
        var url = Checkout.PaymeUrl(payme, topUp, "https://promobirzha.uz/wallet/top-ups/1");
        Assert.StartsWith("https://test.paycom.uz/", url, StringComparison.Ordinal);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(url["https://test.paycom.uz/".Length..]));
        Assert.Equal($"m=65f0c0ffee0000000000beef;ac.top_up={topUp.Id};a=15000000;c=https://promobirzha.uz/wallet/top-ups/1;l=ru", decoded);

        var click = new ClickOptions { ServiceId = 41000, MerchantId = 27000 };
        var clickUrl = Checkout.ClickUrl(click, topUp, "https://promobirzha.uz/x");
        Assert.Contains("amount=150000.00", clickUrl, StringComparison.Ordinal);
        Assert.Contains($"transaction_param={topUp.Id}", clickUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void Payme_authorization_is_basic_paycom_and_key()
    {
        var header = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("Paycom:secret"));
        Assert.True(PaymeMerchantApi.IsAuthorized(header, "secret"));
        Assert.False(PaymeMerchantApi.IsAuthorized(header, "other"));
        Assert.False(PaymeMerchantApi.IsAuthorized("Basic !!!", "secret"));
        Assert.False(PaymeMerchantApi.IsAuthorized(null, "secret"));
        Assert.False(PaymeMerchantApi.IsAuthorized(header, string.Empty));
    }

    [Fact]
    public void Click_signature_follows_the_documented_order()
    {
        var prepare = new ClickRequest("11", "41000", "22", "order-1", null, "1000.00", "0", "0", null, "2026-12-06 15:00:00", null);
        var expected = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes("1141000secretorder-11000.0002026-12-06 15:00:00")));
        Assert.Equal(expected, ClickShopApi.Sign(prepare, "secret", prepare: true));
        Assert.True(ClickShopApi.SignatureMatches(prepare with { SignString = expected.ToUpperInvariant() }, "secret", prepare: true));
        Assert.False(ClickShopApi.SignatureMatches(prepare with { SignString = expected }, "other", prepare: true));

        var complete = prepare with { MerchantPrepareId = "7", Action = "1" };
        var completeExpected = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes("1141000secretorder-171000.0012026-12-06 15:00:00")));
        Assert.Equal(completeExpected, ClickShopApi.Sign(complete, "secret", prepare: false));
    }

    [Fact]
    public void Click_merchant_auth_header_is_user_sha1_and_timestamp()
    {
        var digest = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes("1765000000secret")));
        Assert.Equal($"51000:{digest}:1765000000", ClickMerchantApi.AuthHeader(51000, "secret", 1765000000));
    }

    [Theory]
    [InlineData(20_000_000L, 12, 2_142_857L)]
    [InlineData(11_200L, 12, 1_200L)]
    [InlineData(10_000L, 0, 0L)]
    public void Vat_is_included_in_the_amount(long amount, int percent, long vat) =>
        Assert.Equal(vat, ClickFiscalizer.VatOf(amount, percent));

    [Fact]
    public void Reconciliation_runs_next_at_the_configured_tashkent_hour()
    {
        // 10:00 UTC = 15:00 в Ташкенте → до 04:00 завтра 13 часов.
        Assert.Equal(TimeSpan.FromHours(13), PaymentReconciliationWorker.DelayUntilNext(Now, 4));
        Assert.Equal(TimeSpan.FromHours(1), PaymentReconciliationWorker.DelayUntilNext(Now, 16));
    }

    [Fact]
    public void Payment_methods_default_to_sandbox()
    {
        Assert.Equal(new[] { PromoBirzha.Application.Payments.PaymentMethod.Sandbox }, new PaymentsOptions().EnabledMethods);
        var options = new PaymentsOptions { Methods = [PromoBirzha.Application.Payments.PaymentMethod.Payme, PromoBirzha.Application.Payments.PaymentMethod.Payme] };
        Assert.Single(options.EnabledMethods);
        Assert.False(options.SandboxEnabled);
    }
}
