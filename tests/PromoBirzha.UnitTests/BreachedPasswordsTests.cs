using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.UnitTests;

public sealed class BreachedPasswordsTests
{
    private const string Body = "0018A45C4D1DEF81644B54AB7F969B88D65:1\r\n00D4F6E8FA6EECAD2A3AA415EEC418D38EC:2\r\n011053FD0102E94D6AE2F8B83D76FAF94F6:0\r\n";

    [Theory]
    [InlineData("00D4F6E8FA6EECAD2A3AA415EEC418D38EC", true)]
    [InlineData("0018a45c4d1def81644b54ab7f969b88d65", true)]
    [InlineData("011053FD0102E94D6AE2F8B83D76FAF94F6", false)] // строка-заглушка от Add-Padding
    [InlineData("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", false)]
    public void Suffix_counts_only_with_a_positive_count(string suffix, bool expected) =>
        Assert.Equal(expected, PwnedPasswords.Contains(Body, suffix));
}
