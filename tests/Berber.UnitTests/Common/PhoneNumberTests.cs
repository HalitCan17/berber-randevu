using Berber.Api.Common;

namespace Berber.UnitTests.Common;

public sealed class PhoneNumberTests
{
    [Theory]
    [InlineData("0532 123 45 67")]
    [InlineData("05321234567")]
    [InlineData("+90 532 123 4567")]
    [InlineData("+905321234567")]
    [InlineData("905321234567")]
    [InlineData("5321234567")]
    [InlineData("(0532) 123-45-67")]
    [InlineData("0090 532 123 45 67")]
    public void PhoneNumber_normalizes_turkish_formats(string input)
    {
        Assert.True(PhoneNumber.TryNormalize(input, out var normalized));
        Assert.Equal("+905321234567", normalized);
    }

    [Fact]
    public void Landline_numbers_are_accepted()
    {
        Assert.True(PhoneNumber.TryNormalize("0212 555 12 34", out var normalized));
        Assert.Equal("+902125551234", normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("0532 123 45 6")]      // one digit short
    [InlineData("0532 123 45 678")]    // one digit too many
    [InlineData("0132 123 45 67")]     // Turkish numbers never start with 1 after the trunk 0
    [InlineData("abc0532123456x")]
    [InlineData("+1 415 555 0100")]    // not a Turkish number
    public void Invalid_numbers_are_rejected(string? input)
    {
        Assert.False(PhoneNumber.TryNormalize(input, out _));
    }
}
