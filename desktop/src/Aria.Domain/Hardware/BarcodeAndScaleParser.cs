using System.Globalization;
using System.Text.RegularExpressions;
using Aria.Domain.Primitives;

namespace Aria.Domain.Hardware;

public sealed record ParsedBarcode(string ItemCode, decimal? WeightKg, bool IsWeighted);

public static class BarcodeAndScaleParser
{
    /// <summary>
    /// Parses standard EAN/Code128 barcodes and Iranian/EAN-13 weighted scale barcodes (prefix 20..29, 13 digits: 2X CCCCC WWWWW C).
    /// </summary>
    public static ParsedBarcode ParseBarcode(string raw)
    {
        var clean = PersianNumberNormalizer.ToLatinDigits(raw).Trim();
        if (clean.Length == 13 && clean.All(char.IsDigit) && clean[0] == '2')
        {
            var itemCode = clean.Substring(2, 5);
            var gramsStr = clean.Substring(7, 5);
            if (int.TryParse(gramsStr, NumberStyles.None, CultureInfo.InvariantCulture, out var grams) && grams > 0)
            {
                return new ParsedBarcode(itemCode, grams / 1000m, true);
            }
        }

        return new ParsedBarcode(clean, null, false);
    }

    /// <summary>
    /// Extracts weight in kilograms from common Iranian digital scale RS-232 serial frames (e.g. "ST,GS,+  1.250kg", "W:0.450").
    /// </summary>
    public static decimal? ParseScaleWeightKg(string frame, string? customRegex = null)
    {
        if (string.IsNullOrWhiteSpace(frame))
            return null;

        var pattern = string.IsNullOrWhiteSpace(customRegex) ? @"(?<w>\d+(?:\.\d+)?)" : customRegex;
        var match = Regex.Match(PersianNumberNormalizer.ToLatinDigits(frame), pattern);
        if (!match.Success)
            return null;

        var rawVal = match.Groups["w"].Success ? match.Groups["w"].Value : match.Value;
        if (!decimal.TryParse(rawVal, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;

        // If frame explicitly mentions grams ("g" without "kg"), convert to kg
        var lower = frame.ToLowerInvariant();
        if (lower.Contains('g') && !lower.Contains("kg"))
            return value / 1000m;

        return value;
    }
}
