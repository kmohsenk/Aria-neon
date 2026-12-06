using System.Globalization;
using System.Text;

namespace Aria.Domain.Primitives;

public static class PersianNumberNormalizer
{
    private static readonly char[] PersianDigits = ['۰', '۱', '۲', '۳', '۴', '۵', '۶', '۷', '۸', '۹'];

    public static string ToLatinDigits(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch >= '۰' && ch <= '۹')
                sb.Append((char)('0' + (ch - '۰')));
            else if (ch >= '٠' && ch <= '٩')
                sb.Append((char)('0' + (ch - '٠')));
            else if (ch == '٬' || ch == ',')
                continue;
            else if (ch == '٫')
                sb.Append('.');
            else
                sb.Append(ch);
        }

        return sb.ToString();
    }

    public static string ToPersianDigits(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch >= '0' && ch <= '9')
                sb.Append(PersianDigits[ch - '0']);
            else
                sb.Append(ch);
        }

        return sb.ToString();
    }

    public static string FormatMoney(long amountRial, bool displayAsToman = true, bool includeUnit = true)
    {
        var value = displayAsToman ? amountRial / 10 : amountRial;
        var formatted = value.ToString("#,0", CultureInfo.InvariantCulture);
        var persian = ToPersianDigits(formatted);
        if (!includeUnit)
            return persian;

        return displayAsToman ? $"{persian} تومان" : $"{persian} ریال";
    }

    public static string NormalizeIranianPhone(string? input)
    {
        var digits = new string(ToLatinDigits(input).Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0098") && digits.Length == 14)
            digits = "0" + digits[4..];
        else if (digits.StartsWith("98") && digits.Length == 12)
            digits = "0" + digits[2..];
        else if (digits.StartsWith('9') && digits.Length == 10)
            digits = "0" + digits;

        return digits;
    }
}
