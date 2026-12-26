using Clinic.Domain.Patients;

namespace Clinic.Tests.Patients;

public sealed class NhsNumberTests
{
    // All from the 999 range, which is reserved for testing.
    [Theory]
    [InlineData("999 000 1235", "9990001235")]
    [InlineData("9990000018", "9990000018")]
    [InlineData("9990000000", null)] // The check comes to 10, so no last digit is valid.
    [InlineData("999 000 1234", null)] // Wrong check digit.
    [InlineData("999 000 123", null)]
    [InlineData("999 000 12A5", null)]
    [InlineData("", null)]
    public void Accepts_only_ten_digits_with_a_correct_check_digit(string text, string? expected) =>
        Assert.Equal(expected, NhsNumber.Parse(text));
}
