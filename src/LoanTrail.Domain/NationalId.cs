namespace LoanTrail.Domain;

public static class NationalId
{
    public static bool IsValid(string? value)
    {
        if (value is null || value.Length != 11 || !value.All(char.IsAsciiDigit) || value[0] == '0')
        {
            return false;
        }

        var digits = value.Select(c => c - '0').ToArray();
        var oddPlaces = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
        var evenPlaces = digits[1] + digits[3] + digits[5] + digits[7];
        var tenth = ((oddPlaces * 7 - evenPlaces) % 10 + 10) % 10;
        var eleventh = digits.Take(10).Sum() % 10;
        return digits[9] == tenth && digits[10] == eleventh;
    }
}
