using System.Globalization;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-099 §1: ostatni dzień ważności tokenu KSeF, odczytany z samego tokenu. Jedyne miejsce tej reguły.
// Nowy token ma datę końca w treści: „20270115-EC-…|nip-…|exp-20270414|…” (openapi KSeF, POST /tokens/rev2). Dawny jej nie ma, ale zaczyna się
// od daty utworzenia, a utworzony na produkcji przed 1 stycznia 2027 jest ważny do 30 listopada 2027 (Dz.U. 2026 poz. 1771, § 13 ust. 3).
// Pozostałe tokeny bez daty: null — program nie zgaduje. Data służy tylko do ostrzeżenia; o ważności rozstrzyga KSeF.
public static class KsefTokenValidity
{
    private static readonly DateOnly NewRules = new(2027, 1, 1), OldTokensEnd = new(2027, 11, 30);

    public static DateOnly? ValidTo(string token, string environment)
    {
        var parts = token.Trim().Split('|');
        var ends = parts.Skip(1).Where(x => x.StartsWith("exp-", StringComparison.Ordinal)).ToList();
        if (ends.Count > 0) return ends.Count == 1 ? Day(ends[0][4..]) : null;
        return environment == KsefEnvironments.Production && parts[0].Split('-') is [var created, "EC", ..] && Day(created) < NewRules ? OldTokensEnd : null;
    }

    private static DateOnly? Day(string text) =>
        DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
