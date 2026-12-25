using Vatowiec.Core.Application;

namespace Vatowiec.Tests;

// Kursy do testów zamiast bazy systemowej: numery i daty tabel według API NBP (ADR-095 §6), wartości kursów wymyślone.
internal sealed class FakeRates(DateOnly? checkedThrough = null) : IExchangeRateReader
{
    public static readonly PublishedRate[] All =
    [
        Rate("EUR", "A", "248/A/NBP/2025", new(2025, 12, 23), 4.21m), Rate("EUR", "A", "251/A/NBP/2025", new(2025, 12, 31), 4.22m),
        Rate("EUR", "A", "081/A/NBP/2026", new(2026, 4, 28), 4.24m), Rate("EUR", "A", "083/A/NBP/2026", new(2026, 4, 30), 4.25m),
        Rate("EUR", "A", "219/A/NBP/2026", new(2026, 11, 10), 4.26m), Rate("EUR", "A", "221/A/NBP/2026", new(2026, 11, 13), 4.27m),
        Rate("VND", "B", "050/B/NBP/2026", new(2026, 12, 16), 0.00013871m)
    ];

    private static PublishedRate Rate(string code, string table, string number, DateOnly date, decimal mid) => new(0, code, "NBP", table, number, date, null, mid, null, null);

    public Task<PublishedRate?> OnDate(string code, string table, DateOnly date, CancellationToken cancellationToken = default) =>
        Task.FromResult(All.FirstOrDefault(x => x.CurrencyCode == code && x.TableType == table && x.EffectiveDate == date));
    public Task<PublishedRate?> Before(string code, string table, DateOnly date, CancellationToken cancellationToken = default) =>
        Task.FromResult(All.Where(x => x.CurrencyCode == code && x.TableType == table && x.EffectiveDate < date).MaxBy(x => x.EffectiveDate));
    public Task<(DateOnly? A, DateOnly? B)> CheckedThrough(CancellationToken cancellationToken = default)
    {
        DateOnly? day = checkedThrough ?? new(2026, 12, 24);
        return Task.FromResult((day, day));
    }
}
