using System.Globalization;
using System.Text;

namespace Vatowiec.Desktop.Services;

public sealed record IcsEvent(string Uid, DateOnly Date, string Summary, string Description);

// ADR-100 §6: plik iCalendar (RFC 5545) ze zdarzeniami całodniowymi — dla kalendarza Windows, Outlooka, Google i telefonu. Bez stref czasowych:
// termin to dzień, nie godzina. Stały UID sprawia, że ponowne wczytanie pliku zmienia te same wpisy, a nie dokłada drugich.
public static class IcsCalendar
{
    public static string Build(string name, IEnumerable<IcsEvent> events, DateTimeOffset now)
    {
        var text = new StringBuilder();
        void Line(string value)
        {
            // Wiersz ma najwyżej 75 bajtów UTF-8; dalszy ciąg zaczyna się od spacji. Znaku nie wolno przeciąć.
            var used = 0;
            foreach (var rune in value.EnumerateRunes())
            {
                if (used + rune.Utf8SequenceLength > 75) { text.Append("\r\n "); used = 1; }
                text.Append(rune.ToString());
                used += rune.Utf8SequenceLength;
            }
            text.Append("\r\n");
        }
        var stamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        Line("BEGIN:VCALENDAR"); Line("VERSION:2.0"); Line("PRODID:-//VATowiec//Terminy podatkowe//PL"); Line("CALSCALE:GREGORIAN"); Line("METHOD:PUBLISH");
        Line("X-WR-CALNAME:" + Escape(name));
        foreach (var item in events)
        {
            Line("BEGIN:VEVENT"); Line("UID:" + item.Uid); Line("DTSTAMP:" + stamp);
            Line("DTSTART;VALUE=DATE:" + Day(item.Date)); Line("DTEND;VALUE=DATE:" + Day(item.Date.AddDays(1)));
            Line("SUMMARY:" + Escape(item.Summary));
            if (item.Description.Length > 0) Line("DESCRIPTION:" + Escape(item.Description));
            Line("TRANSP:TRANSPARENT");
            // Przypomnienie poprzedniego dnia o 9:00 (zdarzenie całodniowe zaczyna się o północy).
            Line("BEGIN:VALARM"); Line("ACTION:DISPLAY"); Line("DESCRIPTION:" + Escape(item.Summary)); Line("TRIGGER:-PT15H"); Line("END:VALARM");
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return text.ToString();
    }

    private static string Day(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\n", StringComparison.Ordinal);
}
