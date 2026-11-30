using LoanTrail.Domain;

namespace LoanTrail.Domain.Tests;

public sealed class NationalIdTests
{
    [Theory]
    [InlineData("10000000146")]
    [InlineData("12345678950")]
    [InlineData("34567890170")]
    public void Numbers_with_correct_check_digits_are_valid(string value) => Assert.True(NationalId.IsValid(value));

    [Theory]
    [InlineData("10000000145")]
    [InlineData("12345678940")]
    [InlineData("02345678950")]
    [InlineData("1234567895")]
    [InlineData("123456789501")]
    [InlineData("1234567895a")]
    [InlineData("")]
    public void Wrong_check_digits_length_leading_zero_or_letters_are_invalid(string value) =>
        Assert.False(NationalId.IsValid(value));
}
