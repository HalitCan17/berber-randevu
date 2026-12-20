namespace Berber.Api.Common;

/// <summary>
/// Turkish phone numbers in one canonical form (+90XXXXXXXXXX), so that "0532 123 45 67",
/// "+90 532 1234567" and "5321234567" are recognized as the same customer.
/// </summary>
public static class PhoneNumber
{
    private const string AllowedSeparators = " -().";

    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        var hasPlus = trimmed.StartsWith('+');
        var digits = new System.Text.StringBuilder(trimmed.Length);
        foreach (var c in hasPlus ? trimmed[1..] : trimmed)
        {
            if (char.IsAsciiDigit(c))
            {
                digits.Append(c);
            }
            else if (!AllowedSeparators.Contains(c))
            {
                return false;
            }
        }

        var d = digits.ToString();
        string national; // 10 digits without the country code or trunk 0
        if (hasPlus)
        {
            if (!d.StartsWith("90") || d.Length != 12) return false;
            national = d[2..];
        }
        else if (d.StartsWith("0090") && d.Length == 14) national = d[4..];
        else if (d.StartsWith("90") && d.Length == 12) national = d[2..];
        else if (d.StartsWith('0') && d.Length == 11) national = d[1..];
        else if (d.Length == 10) national = d;
        else return false;

        // Turkish subscriber numbers start with 2-4 (landline), 5 (mobile) or 8 (e.g. 0850).
        if (national[0] is not ('2' or '3' or '4' or '5' or '8'))
        {
            return false;
        }

        normalized = "+90" + national;
        return true;
    }
}
