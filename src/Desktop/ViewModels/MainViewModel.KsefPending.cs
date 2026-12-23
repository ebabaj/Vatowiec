using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.10: żółta liczba przy „Faktury z KSeF” — faktury ze skrzynki (wypełnia ją usługa Operations), których nie ma w dokumentach,
// czyli to samo, co liczby przy miesiącach na ekranie KSeF. Odczyt po otwarciu firmy, po każdym odświeżeniu ekranu KSeF i co 5 minut;
// żądanie jest bierne (nie przedłuża sesji), a błąd zostawia poprzednią liczbę bez komunikatu — jak Latarnia KSeF (ADR-068).
public sealed partial class MainViewModel
{
    public static readonly TimeSpan KsefPendingRefresh = TimeSpan.FromMinutes(5);
    private KsefPending? ksefPending;
    private (Guid Company, DateTimeOffset At)? ksefPendingFetched;

    public string? KsefBadge => ksefPending is not { Missing: > 0 and var count } || profile is null ? null : count > 999 ? "999+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string? KsefBadgeHint => KsefBadge is null ? null : $"Faktury z KSeF, których nie ma w dokumentach: {ksefPending!.Missing}" +
        (ksefPending.Known > 0 ? $", w tym bez powiązania z istniejącym dokumentem: {ksefPending.Known}" : "");

    public async Task KsefPendingTick()
    {
        if (api is not { } client || session is null || profile is not { } company || !CanViewDocuments) return;
        var now = clock.GetUtcNow();
        if (ksefPendingFetched is { } last && last.Company == company.CompanyId && now - last.At < KsefPendingRefresh) return;
        ksefPendingFetched = (company.CompanyId, now);
        try
        {
            var value = await client.KsefPending(company.CompanyId);
            if (ReferenceEquals(client, api) && profile?.CompanyId == company.CompanyId) SetKsefPending(value);
        }
        catch (Exception ex) when (IsExpected(ex) || ex is NotSupportedException) { /* Następna próba przy kolejnym odczycie. */ }
    }

    private void SetKsefPending(KsefPending? value)
    {
        if (value is not null && profile is { } company) ksefPendingFetched = (company.CompanyId, clock.GetUtcNow());
        else ksefPendingFetched = null;
        if (ksefPending == value) return;
        ksefPending = value;
        Changed(nameof(KsefBadge)); Changed(nameof(KsefBadgeHint));
    }
}
