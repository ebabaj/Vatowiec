using System.Globalization;
using System.Text.RegularExpressions;

namespace Vatowiec.Core.Application;

// ADR-049 pkt 3.2a: numer ewidencyjny ze wzoru serii. Znaczniki: {NR}, {NR:n} (zera do n
// cyfr), {RRRR}, {RR}, {MM}, {SYMBOL}. Pusty wzór oznacza sam kolejny numer.
public static partial class DocumentNumbering
{
    public static int PeriodKey(string? resetPeriod, DateOnly date) => resetPeriod switch
    {
        "Year" => date.Year,
        "Month" => date.Year * 100 + date.Month,
        _ => 0
    };

    public static string Format(string? pattern, int number, DateOnly date, string kindSymbol)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return number.ToString(CultureInfo.InvariantCulture);
        return Token().Replace(pattern, match => match.Groups["name"].Value switch
        {
            "NR" when match.Groups["width"].Success =>
                number.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Min(int.Parse(match.Groups["width"].Value, CultureInfo.InvariantCulture), 18), '0'),
            "NR" => number.ToString(CultureInfo.InvariantCulture),
            "RRRR" => date.Year.ToString("0000", CultureInfo.InvariantCulture),
            "RR" => (date.Year % 100).ToString("00", CultureInfo.InvariantCulture),
            "MM" => date.Month.ToString("00", CultureInfo.InvariantCulture),
            "SYMBOL" => kindSymbol,
            _ => match.Value
        });
    }

    [GeneratedRegex(@"\{(?<name>NR|RRRR|RR|MM|SYMBOL)(:(?<width>\d{1,2}))?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
