namespace Clinic.Domain.Patients;

public static class NhsNumber
{
    /// <summary>Digits only, or null if it is not 10 digits with a correct check digit (modulus 11).</summary>
    public static string? Parse(string text)
    {
        var digits = text.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (digits.Length != 10 || !digits.All(char.IsAsciiDigit)) return null;
        var check = 11 - (Enumerable.Range(0, 9).Sum(i => (digits[i] - '0') * (10 - i)) % 11);
        return (check == 11 ? 0 : check) == digits[9] - '0' ? digits : null;
    }
}
