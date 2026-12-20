using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Przypisanie pozycji zapisane w wierszu ewidencji (kopia z chwili wpisu) do dopasowania z bieżącym dokumentem.
public sealed record VatStoredLine(int Ordinal, int? LineNumber, string? LineUid, decimal? Net, decimal? Vat, int? CategoryId, int? RateId);

// Wiersz ewidencji do liczenia kompletności (§7.1).
public sealed record VatCoverageEntry(string Register, string EventKind, bool Manual, IReadOnlyList<VatEntryBaseItem> Bases);

// ADR-069 §7.1, §9 pkt 8: kontrola wiersza przed zapisem, dopasowanie pozycji i kompletność dokumentu.
public static class VatEntryRules
{
    public static Dictionary<string, string[]> Validate(VatEntryDraft? draft, VatRegisterSetup? register, string prefix = "")
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string key, string message) => errors[prefix + key] = errors.TryGetValue(prefix + key, out var old) ? [.. old, message] : [message];
        if (draft is null) { Add("Entry", "Brak wiersza."); return errors; }
        var sale = draft.Register == VatRegisterKind.Sale;
        if (!sale && draft.Register != VatRegisterKind.Purchase) Add("Register", "Strona: Sale albo Purchase.");
        if (!ValidPeriod(draft.Period)) Add("Period", "Miesiąc w postaci RRRRMM.");
        if (register is null) Add("VatRegisterId", "Nie ma takiego rejestru VAT.");
        else if (register.Kind != draft.Register) Add("VatRegisterId", sale ? "Wybierz rejestr sprzedaży." : "Wybierz rejestr zakupu.");
        CheckAmounts(draft.Amounts, sale, draft.Period, Add);
        CheckMarkers(draft.Markers, sale, draft.Period, Add);
        if (sale && (draft.Markers ?? []).Contains(JpkV7Fields.BasisCorrection) !=
            (draft.EventKind is VatEntryEventKind.BadDebt or VatEntryEventKind.BadDebtPaid))
            Add("Markers", "Oznaczenie KorektaPodstawyOpodt musi odpowiadać rodzajowi korekty wierzyciela.");
        if (sale && JpkV7Writer.ReliefError((draft.Markers ?? []).Contains(JpkV7Fields.BasisCorrection),
            draft.PaymentDueDate, draft.PaidDate, (draft.Amounts ?? []).Select(x => x.Amount)) is { } problem)
            Add("Amounts", problem);
        CheckExclusion(draft.ExportToJpk, draft.ExclusionReason, Add);
        if (draft.DeductionPercent is < 0 or > 100) Add("DeductionPercent", "Procent 0–100.");
        if (draft.ProportionPercent is < 0 or > 100) Add("ProportionPercent", "Współczynnik 0–100.");
        if (draft.Notes?.Length > 2000) Add("Notes", "Najwyżej 2000 znaków.");
        // Zwykły wpis, faktura korygująca i korekty z ulgi na złe długi (§7.11); import ma własną ścieżkę.
        if (draft.EventKind is not (null or VatEntryEventKind.Regular or VatEntryEventKind.Correction) && !VatBadDebtCalculator.Kinds.Contains(draft.EventKind))
            Add("EventKind", "Rodzaj zdarzenia: zwykły wiersz, korekta albo korekta z ulgi na złe długi.");
        if (draft.EventKind is { } kind && VatBadDebtCalculator.Kinds.Contains(kind))
        {
            var saleKind = kind is VatEntryEventKind.BadDebt or VatEntryEventKind.BadDebtPaid;
            if (saleKind != sale) Add("Register", saleKind ? "Ulga na złe długi — wiersz sprzedaży." : "Korekta dłużnika — wiersz zakupu.");
            if ((draft.Bases ?? []).Length > 0 || (draft.Lines ?? []).Length > 0) Add("Bases", "Korekta z ulgi na złe długi nie obejmuje części stopki ani pozycji.");
            if (kind is VatEntryEventKind.BadDebt or VatEntryEventKind.DebtorCorr)
            {
                if (kind == VatEntryEventKind.BadDebt && draft.PaymentDueDate is null) Add("PaymentDueDate", "Podaj termin płatności.");
                if (draft.PaidDate is not null) Add("PaidDate", "Zmniejszenie nie może mieć daty zapłaty.");
                if (draft.RelatedEntryId is not null) Add("RelatedEntryId", "Zmniejszenie nie wskazuje innego wiersza.");
            }
            else
            {
                if (draft.PaymentDueDate is not null) Add("PaymentDueDate", "Zwiększenie nie może mieć terminu płatności.");
                if (draft.PaidDate is null) Add("PaidDate", "Podaj datę zapłaty.");
                if (draft.RelatedEntryId is null) Add("RelatedEntryId", "Wskaż wiersz zmniejszenia, którego dotyczy zapłata.");
            }
        }
        else if (draft.RelatedEntryId is not null || draft.PaidDate is not null)
            Add("RelatedEntryId", "Powiązanie z wierszem i data zapłaty — tylko przy korektach z ulgi na złe długi.");
        if (draft.MarginNote?.Length > 500) Add("MarginNote", "Najwyżej 500 znaków.");
        if (draft.MarginPurchaseValue is < 0 or > 9_999_999_999_999_999.99m) Add("MarginPurchaseValue", "Wartość nabycia nie może być ujemna.");
        if ((draft.Bases ?? []).GroupBy(x => (x.VatCategoryId, x.VatRateId)).Any(x => x.Count() > 1)) Add("Bases", "Grupa stopki powtórzona.");
        if ((draft.Lines ?? []).GroupBy(x => x.Ordinal).Any(x => x.Count() > 1)) Add("Lines", "Pozycja powtórzona w wierszu.");
        return errors;
    }

    public static Dictionary<string, string[]> ValidateUpdate(VatEntryUpdateRequest? value, string side, VatRegisterSetup? register)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string key, string message) => errors[key] = errors.TryGetValue(key, out var old) ? [.. old, message] : [message];
        if (value is null) { Add("Entry", "Brak danych."); return errors; }
        var sale = side == VatRegisterKind.Sale;
        if (!ValidPeriod(value.Period)) Add("Period", "Miesiąc w postaci RRRRMM.");
        if (register is null) Add("VatRegisterId", "Nie ma takiego rejestru VAT.");
        else if (register.Kind != side) Add("VatRegisterId", "Rejestru nie można zmienić na rejestr drugiej strony (sprzedaż/zakup).");
        CheckAmounts(value.Amounts, sale, value.Period, Add);
        CheckMarkers(value.Markers, sale, value.Period, Add);
        CheckExclusion(value.ExportToJpk, value.ExclusionReason, Add);
        if (value.Notes?.Length > 2000) Add("Notes", "Najwyżej 2000 znaków.");
        if ((value.Bases ?? []).GroupBy(x => (x.VatCategoryId, x.VatRateId)).Any(x => x.Count() > 1)) Add("Bases", "Grupa stopki powtórzona.");
        return errors;
    }

    public static bool ValidPeriod(int period) => period / 100 is >= 2000 and <= 9998 && period % 100 is >= 1 and <= 12;

    private static void CheckAmounts(VatRegisterAmountItem[]? amounts, bool sale, int period, Action<string, string> add)
    {
        var allowed = sale ? JpkV7Fields.SaleAmounts : JpkV7Fields.PurchaseAmounts;
        foreach (var amount in amounts ?? [])
        {
            if (JpkV7Fields.MissingField(amount.Field, period) is { } missing) add("Amounts", missing);
            if (!allowed.Contains(amount.Field)) add("Amounts", $"Pole {amount.Field} nie należy do ewidencji {(sale ? "sprzedaży" : "zakupu")}.");
            if (decimal.Round(amount.Amount, 2) != amount.Amount || Math.Abs(amount.Amount) >= 1_000_000_000_000m)
                add("Amounts", $"Kwota pola {amount.Field}: najwyżej dwa miejsca po przecinku.");
        }
        if ((amounts ?? []).GroupBy(x => x.Field).Any(x => x.Count() > 1)) add("Amounts", "Pole kwoty powtórzone.");
    }

    private static void CheckMarkers(string[]? markers, bool sale, int period, Action<string, string> add)
    {
        var allowed = sale ? JpkV7Fields.SaleMarkers : JpkV7Fields.PurchaseMarkers;
        foreach (var marker in markers ?? [])
            if (JpkV7Fields.MissingMarker(marker, period) is { } missing) add("Markers", missing);
        foreach (var marker in markers ?? [])
            if (!allowed.Contains(marker) && !JpkV7Fields.KsefMarkers.Contains(marker))
                add("Markers", $"Oznaczenie {marker} nie należy do wiersza {(sale ? "sprzedaży" : "zakupu")}.");
        var proofs = (markers ?? []).Where(JpkV7Fields.DocumentTypes.Contains).Distinct().Count();
        if (proofs > 1) add("Markers", "Najwyżej jedno oznaczenie dowodu (TypDokumentu / DokumentZakupu).");
        if ((markers ?? []).Count(JpkV7Fields.KsefMarkers.Contains) > 1) add("Markers", "Najwyżej jedno oznaczenie OFF / BFK / DI.");
    }

    private static void CheckExclusion(bool export, string? reason, Action<string, string> add)
    {
        if (export ? reason is not null : reason is null || !VatEntryExclusion.All.Contains(reason))
            add("ExclusionReason", "Wiersz poza JPK wymaga przyczyny (NoDeduction, OutsideJpk, Manual); wiersz w JPK — bez przyczyny.");
    }

    // §9 pkt 8: pozycję dopasowuje kolejno LineUid, LineNumber, Ordinal — każdy klucz tylko, gdy jest jednoznaczny w obu
    // wersjach, i tylko przy zgodnej kopii (kategoria, stawka, kwoty). Zwraca Ordinal bieżącej pozycji albo null („nie dopasowano”).
    public static int?[] Match(IReadOnlyList<VatStoredLine> stored, IReadOnlyList<VatSourceLine> current)
    {
        var result = new int?[stored.Count];
        bool Same(VatStoredLine s, VatSourceLine c) =>
            s.CategoryId == c.CategoryId && s.RateId == c.RateId && s.Net == c.Net && s.Vat == c.Vat;
        int? ByKey<T>(VatStoredLine s, Func<VatStoredLine, T?> storedKey, Func<VatSourceLine, T?> currentKey)
        {
            var key = storedKey(s);
            if (key is null || stored.Count(x => Equals(storedKey(x), key)) != 1) return null;
            var found = current.Where(x => Equals(currentKey(x), key)).ToList();
            return found.Count == 1 && Same(s, found[0]) ? found[0].Ordinal : null;
        }
        for (var i = 0; i < stored.Count; i++)
        {
            var s = stored[i];
            result[i] = ByKey(s, x => x.LineUid, x => x.LineUid) ?? ByKey(s, x => x.LineNumber, x => x.LineNumber) ?? ByKey(s, x => (int?)x.Ordinal, x => (int?)x.Ordinal);
        }
        return result;
    }

    // §7.1: grupy stopki do objęcia po danej stronie — sprzedaż dokumentu sprzedaży bez kategorii poza JPK, zakup wszystkie,
    // sprzedaż dokumentu zakupu (VAT należny) tylko grupy z polami nabywcy w mapie.
    public static VatDocumentCoverage Coverage(string side, VatEntrySource doc, IReadOnlyList<VatMapRow> map, IReadOnlyList<VatCoverageEntry> entries,
        string? reviewNote, string? reviewVersion)
    {
        VatMapRow? Map(int category, int? rate) =>
            map.FirstOrDefault(x => x.CategoryId == category && x.RateId == rate && rate is not null) ?? map.FirstOrDefault(x => x.CategoryId == category && x.RateId is null);
        var summaries = doc.Summaries.Count > 0 ? doc.Summaries
            : doc.Lines.Where(x => x.CategoryId is not null).GroupBy(x => (x.CategoryId!.Value, x.RateId))
                .Select(x => new VatSourceSummary(x.Key.Value, x.Key.RateId, x.Sum(l => (l.IsBeforeCorrection ? -1 : 1) * (l.Net ?? 0)),
                    x.Sum(l => (l.IsBeforeCorrection ? -1 : 1) * (l.Vat ?? 0)), null)).ToList();
        var buyerSide = side == VatRegisterKind.Sale && doc.Direction == DocumentDirection.Purchase;
        var relevant = summaries.Where(x => side == VatRegisterKind.Purchase ? true
            : buyerSide ? Map(x.CategoryId, x.RateId)?.BuyerNetField is not null
            : Map(x.CategoryId, x.RateId)?.OutsideJpk != true).ToList();
        var own = entries.Where(x => x.Register == side).ToList();
        // Wiersz faktury korygującej (§7.12) ujmuje sam dokument korygujący — liczy się do jego kompletności jak zwykły.
        var regular = own.Where(x => x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction).ToList();
        var groups = relevant.GroupBy(x => (x.CategoryId, x.RateId)).Select(group =>
        {
            var g = group.First();
            return g with { Net = group.Sum(x => x.Net), Vat = group.Sum(x => x.Vat) };
        }).Select(g =>
        {
            var covered = regular.SelectMany(x => x.Bases).Where(b => b.VatCategoryId == g.CategoryId && b.VatRateId == g.RateId).ToList();
            return new VatCoverageGroup(g.CategoryId, g.RateId, g.Net ?? 0, g.Vat ?? 0, covered.Sum(x => x.NetAmount), covered.Sum(x => x.VatAmount));
        }).ToArray();
        var baseless = own.Any(x => x.Bases.Count == 0 && x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction or VatEntryEventKind.Imported);
        string state;
        if (reviewVersion is not null) state = VatCoverageStates.Reviewed;
        // ADR-055 §10: dokument wymagający uwagi (np. bez stopki VAT, której nie dało się odczytać) nie może zniknąć z listy do ujęcia
        // ani wyglądać na ujęty w całości, dopóki użytkownik go nie wyjaśni.
        else if (doc.Attention is not null && relevant.Count == 0 && own.Count == 0 &&
            doc.Direction == (side == VatRegisterKind.Sale ? DocumentDirection.Sale : DocumentDirection.Purchase)) state = VatCoverageStates.None;
        else if (relevant.Count == 0 && own.Count == 0) state = VatCoverageStates.NotApplicable;
        else if (own.Count == 0) state = VatCoverageStates.None;
        else if (regular.Any(x => x.Manual)) state = VatCoverageStates.Check;
        else if ((groups.Length > 0 || !baseless) && groups.All(x => x.CoveredNet == x.NetAmount && x.CoveredVat == x.VatAmount))
            state = doc.Attention is null ? VatCoverageStates.Full : VatCoverageStates.Check;
        else if (baseless) state = VatCoverageStates.Unknown;
        else state = VatCoverageStates.Partial;
        return new(side, state, groups, reviewNote, reviewVersion);
    }
}
