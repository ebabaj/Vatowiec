using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record TaxCalendarSetting(int FromPeriod, string Form, string? AdvancePayments, string? VatStatus);

// LumpSumModes — sposób wpłat ryczałtu wybrany przez właściciela na rok (ADR-085); brak roku — jak w ustawieniach firmy.
public sealed record TaxCalendarOwner(int ContactId, string Name, OwnerTaxTerms[] Terms, IReadOnlyDictionary<int, string?>? LumpSumModes = null, TaxPayer? Payer = null);

// Obliczenie zaliczki albo ryczałtu za okres: Problem — pierwsza uwaga, która je wstrzymuje.
public sealed record TaxCalendarAdvance(int ContactId, int Period, bool IsLumpSum, decimal? ToPay, decimal Paid, bool MaySkipPayment, string? Problem);

// Najnowszy plik formularza za okres: IsSubmitted — wysłany, przetwarzany albo przyjęty; HasChanged — ewidencja zmieniła się po wysłaniu.
// TaxId — podatnik zeznania rocznego (ADR-103): każdy wspólnik składa własne.
public sealed record TaxCalendarFile(string FormCode, int Period, bool IsSubmitted, decimal? TaxDue = null, bool HasChanged = false, string? TaxId = null);

public sealed record TaxCalendarContribution(int Period, int? ContactId, decimal Amount);

public sealed record TaxCalendarMark(string Kind, int Period, int? ContactId, string By);

// Company — firma jako podatnik VAT; Unnamed — podatnik PIT, gdy firma nie ma kontaktu „Właściciel”.
public sealed record TaxCalendarSource(DateOnly Today, TaxCalendarSetting[] Settings, string? JpkVatForm, TaxCalendarOwner[] Owners, TaxCalendarAdvance[] Advances,
    TaxCalendarFile[] Files, int[] EuMonths, TaxCalendarContribution[] Contributions, DateOnly[] Inventories, TaxCalendarMark[] Marks, TaxPayer? Company = null, TaxPayer? Unnamed = null);

// ADR-100 §3: terminy firmy z jej ustawień i danych. Dni i podstawy prawne terminów, których nie mają zestawy reguł (ADR-086), są wyłącznie tutaj;
// terminy wpłat zaliczek i ryczałtu podaje zestaw reguł. Program nie zgaduje obowiązku: bez formy opodatkowania albo rodzaju JPK_VAT mówi, czego brakuje.
public static class TaxCalendar
{
    private const string ZusSource = "art. 47 ust. 1 pkt 4 ustawy o systemie ubezpieczeń społecznych (Dz.U. 2026 poz. 1474)";
    private const string ZusAnnualSource = "art. 81 ust. 2k ustawy o świadczeniach opieki zdrowotnej (Dz.U. 2025 poz. 1461)";
    private const string VatSource = "art. 99 ust. 1 i art. 103 ust. 1 ustawy o VAT (Dz.U. 2026 poz. 1263)";
    private const string VatQuarterSource = "art. 99 ust. 2–3, art. 103 ust. 2 i art. 109 ust. 3c ustawy o VAT (Dz.U. 2026 poz. 1263)";
    private const string EuSource = "art. 100 ust. 3 ustawy o VAT (Dz.U. 2026 poz. 1263)";
    private const string ReturnSource = "art. 45 ust. 1 i 4 ustawy o PIT (Dz.U. 2026 poz. 592)";
    private const string LumpSumReturnSource = "art. 21 ust. 2 ustawy o ryczałcie";
    private const string LedgerSource = "art. 24a ust. 1e ustawy o PIT, art. 15 ust. 12 ustawy o ryczałcie; Dz.U. 2021 poz. 2105 art. 66";
    private const string InventorySource = "rozporządzenie o prowadzeniu KPiR (Dz.U. 2025 poz. 1299)";

    private const string PeselNote = "Właściciel niezarejestrowany do VAT może mieć w urzędzie identyfikator PESEL. Wpłatę na rachunek z NIP urząd też zaksięguje.";

    public static (TaxDeadline[] Deadlines, string[] Remarks) Build(TaxCalendarSource source, TaxRuleBook book, DateOnly from, DateOnly to)
    {
        var all = new List<TaxDeadline>();
        TaxCalendarSetting? Setting(int period) => TaxYearSettingRules.EffectiveFor(source.Settings, x => x.FromPeriod, period);
        void Add(string kind, int period, int? contact, DateOnly statutory, string title, string name, string law, string? person = null, decimal? amount = null,
            bool done = false, string? note = null, bool correction = false, bool moves = true, TaxPayment? payment = null)
        {
            var date = moves ? PolishHolidays.NextWorkingDay(statutory) : statutory;
            if (date < from || date > to) return;
            var mark = source.Marks.FirstOrDefault(x => x.Kind == kind && x.Period == period && x.ContactId == contact);
            var state = correction ? TaxDeadlineStates.Correction : done ? TaxDeadlineStates.Done : mark is not null ? TaxDeadlineStates.Marked
                : date < source.Today ? TaxDeadlineStates.Overdue : TaxDeadlineStates.Open;
            all.Add(new(kind, period, contact, date, statutory, title, name, person, amount, state, note, law, state == TaxDeadlineStates.Marked ? mark!.By : null,
                state == TaxDeadlineStates.Done || amount == 0 ? null : payment));
        }

        // Okres poprzedza termin najwyżej o kilkanaście miesięcy (zeznanie za rok do 30 kwietnia).
        for (var month = new DateOnly(from.Year - 1, 1, 1); month <= to; month = month.AddMonths(1))
        {
            var period = month.Year * 100 + month.Month;
            var next = month.AddMonths(1);
            var setting = Setting(period);
            var name = ClosedPeriodAreas.Month(period);
            Vat(period, next, setting, name);
            if (source.EuMonths.Contains(period))
                Add(TaxDeadlineKinds.EuSummary, period, null, Day(next, 25), "Informacja podsumowująca VAT-UE", name, EuSource,
                    done: File(EuSummaryForms.Summary, period) is { IsSubmitted: true });
            if (setting is null) continue;
            if (setting.Form is IncomeTaxForms.Scale or IncomeTaxForms.Linear or IncomeTaxForms.LumpSum or IncomeTaxForms.TaxCard) Social(period, next, name);
            if (IncomeTaxForms.KeepsKpir(setting.Form) || setting.Form == IncomeTaxForms.LumpSum) Advances(period, setting);
            if (month.Month == 12) Year(month.Year);
        }
        return ([.. all.OrderBy(x => x.Date).ThenBy(x => Array.IndexOf(TaxDeadlineKinds.All, x.Kind)).ThenBy(x => x.Period).ThenBy(x => x.ContactId)], [.. Remarks(source, Setting)]);

        TaxCalendarOwner[] Owners() => source.Owners.Length > 0 ? source.Owners : [new(0, "", [], Payer: source.Unnamed)];
        // Osoba niezarejestrowana do VAT (firma zwolniona, wspólnik spółki) ma według MF identyfikator PESEL, ale wpłatę na rachunek z NIP urząd też księguje.
        TaxPayment? Payment(TaxCalendarOwner owner, TaxCalendarSetting setting, string symbol, string period) => owner.Payer is not { } payer ? null
            : TaxPayments.Create(payer, symbol, period, payer.Account is not null && (setting.VatStatus == VatStatuses.Exempt || source.Owners.Length > 1) ? PeselNote : null);
        static DateOnly Day(DateOnly month, int day) => new(month.Year, month.Month, day);
        TaxCalendarFile? File(string form, int period) => source.Files.FirstOrDefault(x => x.FormCode == form && x.Period == period);

        void Vat(int period, DateOnly next, TaxCalendarSetting? setting, string name)
        {
            var sent = File(JpkV7Forms.Monthly, period) ?? File(JpkV7Forms.Quarterly, period);
            // Rodzaj pliku firma ma jeden, bez historii — wysłany plik miesiąca mówi, jak rozliczono ten miesiąc.
            var form = sent?.FormCode ?? source.JpkVatForm switch { JpkVatForms.Monthly => JpkV7Forms.Monthly, JpkVatForms.Quarterly => JpkV7Forms.Quarterly, _ => null };
            if (form is null || setting is null && sent is null || setting?.VatStatus == VatStatuses.Exempt && sent is null) return;
            var quarterly = form == JpkV7Forms.Quarterly;
            var settles = !quarterly || period % 100 % 3 == 0;
            var (law, due) = (quarterly ? VatQuarterSource : VatSource, Day(next, 25));
            Add(TaxDeadlineKinds.JpkVat, period, null, due, !quarterly ? "Plik JPK_V7M" : settles ? "Plik JPK_V7K z deklaracją za kwartał" : "Plik JPK_V7K — sama ewidencja miesiąca",
                name, law, done: sent is { IsSubmitted: true }, correction: sent is { IsSubmitted: true, HasChanged: true },
                note: sent switch
                {
                    { IsSubmitted: true, HasChanged: true } => "Ewidencja VAT tego miesiąca zmieniła się po wysłaniu pliku. Sprawdź, czy trzeba złożyć korektę.",
                    { IsSubmitted: true } => "Plik jest wysłany.",
                    { } => "Plik jest wytworzony, ale nie ma informacji o wysłaniu.",
                    _ => null
                });
            if (!settles) return;
            Add(TaxDeadlineKinds.VatPayment, period, null, due, "Wpłata VAT", quarterly ? Quarter(period) : name, law, amount: sent?.TaxDue, done: sent?.TaxDue == 0,
                note: sent?.TaxDue == 0 ? "Z deklaracji nie wynika wpłata." : sent?.TaxDue is null ? "Kwota będzie znana po wytworzeniu pliku JPK_VAT z deklaracją." : null,
                payment: source.Company is null ? null : quarterly ? TaxPayments.Create(source.Company, TaxPayments.VatQuarterly, TaxPayments.Quarter(period))
                    : TaxPayments.Create(source.Company, TaxPayments.VatMonthly, TaxPayments.Month(period)));
        }

        void Social(int period, DateOnly next, string name)
        {
            var paid = source.Contributions.Where(x => x.Period == period).ToArray();
            var owners = source.Owners.Count(x => OwnerTaxRules.ShareFor(x.Terms, source.Owners.Length, period).Numerator > 0);
            var known = paid.Where(x => x.ContactId is not null).Select(x => x.ContactId).Distinct().Count();
            var done = paid.Length > 0 && (owners <= 1 || known >= owners);
            Add(TaxDeadlineKinds.Social, period, null, Day(next, ZusContributions.DueDay), "Składki ZUS i deklaracja DRA", name, ZusSource, amount: paid.Length > 0 ? paid.Sum(x => x.Amount) : null, done: done,
                note: done ? "Zapłacone składki są wpisane w DOKUMENTY → Składki ZUS."
                    : paid.Length > 0 ? $"Składki wpisano dla {known} z {owners} właścicieli." : null);
        }

        void Advances(int period, TaxCalendarSetting setting)
        {
            // Bez kontaktu „Właściciel” termin jest znany, a podatnik i kwota — nie.
            foreach (var owner in Owners())
            {
                if (source.Owners.Length > 0 && OwnerTaxRules.ShareFor(owner.Terms, source.Owners.Length, period).Numerator == 0) continue;
                var form = OwnerForm(owner, setting, period);
                var lump = form == IncomeTaxForms.LumpSum;
                var mode = lump ? owner.LumpSumModes?.GetValueOrDefault(period / 100) ?? setting.AdvancePayments
                    : OwnerTaxRules.EffectiveFor(owner.Terms, period)?.AdvancePayments ?? setting.AdvancePayments;
                if (mode is null || mode == AdvancePaymentModes.Quarterly && period % 100 % 3 != 0 || book.For(form, period) is not { } rules) continue;
                int? contact = owner.ContactId == 0 ? null : owner.ContactId;
                // Okres, który jeszcze trwa, nie ma ostatecznej kwoty.
                var row = period >= source.Today.Year * 100 + source.Today.Month ? null
                    : source.Advances.FirstOrDefault(x => x.ContactId == contact && x.Period == period && x.IsLumpSum == lump);
                var none = row is { Problem: null, ToPay: 0 };
                var paid = row is { Problem: null, ToPay: > 0 } && row.Paid >= row.ToPay;
                Add(lump ? TaxDeadlineKinds.LumpSum : TaxDeadlineKinds.IncomeTax, period, contact, rules.StatutoryDate(period),
                    lump ? "Ryczałt od przychodów ewidencjonowanych" : form == IncomeTaxForms.Linear ? "Zaliczka na podatek dochodowy (liniowy)" : "Zaliczka na podatek dochodowy (skala)",
                    mode == AdvancePaymentModes.Quarterly ? Quarter(period) : ClosedPeriodAreas.Month(period), rules.Source, Person(owner),
                    row is { Problem: null } ? row.ToPay is > 0 && !paid ? row.ToPay - row.Paid : row.ToPay : null, none || paid,
                    row switch
                    {
                        { Problem: { } problem } => "Obliczenie jest wstrzymane: " + problem,
                        _ when none => "Z obliczenia nie wynika wpłata.",
                        _ when paid => "Wpłata jest wpisana.",
                        { MaySkipPayment: true } => "Tak małej kwoty nie trzeba wpłacać — przechodzi na następny okres.",
                        { Paid: > 0 } => "Wpisana wpłata nie pokrywa całej kwoty; kwota obok to reszta.",
                        _ => null
                    },
                    payment: Payment(owner, setting, lump ? TaxPayments.LumpSum : form == IncomeTaxForms.Linear ? TaxPayments.Linear : TaxPayments.Scale,
                        mode == AdvancePaymentModes.Quarterly ? TaxPayments.Quarter(period) : TaxPayments.Month(period)));
            }
        }

        // Obowiązki po zakończeniu roku.
        void Year(int year)
        {
            var (last, label) = (year * 100 + 12, $"{year} r.");
            var april = new DateOnly(year + 1, 4, 30);
            var forms = Enumerable.Range(1, 12).Select(x => (Period: year * 100 + x, Setting: Setting(year * 100 + x))).Where(x => x.Setting is not null).ToArray();
            foreach (var owner in Owners())
                foreach (var form in forms.Where(x => source.Owners.Length == 0 || OwnerTaxRules.ShareFor(owner.Terms, source.Owners.Length, x.Period).Numerator > 0)
                    .Select(x => OwnerForm(owner, x.Setting!, x.Period)).Distinct())
                {
                    var (kind, code) = ReturnOf(form);
                    if (code.Length == 0) continue;
                    var filed = owner.Payer?.TaxId is { } taxId ? source.Files.FirstOrDefault(x => x.FormCode == code && x.Period == last && x.TaxId == taxId) : null;
                    // O zapłacie program nie wie: po wysłaniu zeznania z podatkiem do zapłaty termin zostaje, aż użytkownik go oznaczy.
                    var due = filed?.TaxDue is > 0;
                    Add(kind, last, owner.ContactId == 0 ? null : owner.ContactId, april, $"Zeznanie {code} i wpłata podatku", label,
                        form == IncomeTaxForms.LumpSum ? LumpSumReturnSource : ReturnSource, Person(owner), amount: due ? filed!.TaxDue : filed is null ? null : 0, done: filed is { IsSubmitted: true } && !due,
                        note: filed switch
                        {
                            { IsSubmitted: true } when due => "Zeznanie jest wysłane. Zostaje wpłata podatku — po zapłaceniu oznacz termin jako zrobiony.",
                            { IsSubmitted: true } => "Zeznanie jest wysłane i nie wynika z niego wpłata.",
                            { } => "Plik zeznania jest wytworzony, ale nie ma informacji o wysłaniu.",
                            _ => "Zeznanie składa się od 15 lutego."
                        },
                        payment: Payment(owner, forms[^1].Setting!, code, TaxPayments.Year(year)));
                }
            var (kpir, revenue) = (forms.Any(x => IncomeTaxForms.KeepsKpir(x.Setting!.Form)), forms.Any(x => x.Setting!.Form == IncomeTaxForms.LumpSum));
            // Za 2026 r. pliki roczne składają firmy z JPK_V7M, pozostałe pierwszy raz za 2027 r. (ADR-088 §1).
            if (year > JpkLedgerKinds.FirstAnnualYear || year == JpkLedgerKinds.FirstAnnualYear && source.JpkVatForm == JpkVatForms.Monthly && forms.Any(x => x.Setting!.VatStatus != VatStatuses.Exempt))
            {
                if (kpir) Ledger(TaxDeadlineKinds.JpkKpir, JpkLedgerKinds.Kpir, "Plik JPK_PKPIR — księga przychodów i rozchodów");
                if (revenue) Ledger(TaxDeadlineKinds.JpkRevenue, JpkLedgerKinds.Revenue, "Plik JPK_EWP — ewidencja przychodów");
                if ((kpir || revenue) && year >= JpkLedgerKinds.FirstAnnualAssetsYear) Ledger(TaxDeadlineKinds.JpkAssets, JpkLedgerKinds.Assets, "Plik JPK_ST — środki trwałe");
            }
            if (kpir || revenue)
                Add(TaxDeadlineKinds.SocialAnnual, last, null, new(year + 1, 5, 20), "Roczne rozliczenie składki zdrowotnej (DRA za kwiecień)", label, ZusAnnualSource);
            if (Setting(last) is { } december && IncomeTaxForms.KeepsKpir(december.Form))
                Add(TaxDeadlineKinds.Inventory, last, null, new(year, 12, 31), "Spis z natury na koniec roku", label, InventorySource, moves: false,
                    done: source.Inventories.Contains(new(year, 12, 31)) || source.Inventories.Contains(new(year + 1, 1, 1)), note: "Wycena spisu — najpóźniej 14 dni od jego zakończenia.");

            void Ledger(string kind, string code, string title) => Add(kind, last, null, april, title, label, LedgerSource,
                done: source.Files.Any(x => x.FormCode == code && x.Period / 100 == year && x.IsSubmitted));
        }
    }

    private static string OwnerForm(TaxCalendarOwner owner, TaxCalendarSetting setting, int period) =>
        IncomeTaxForms.KeepsKpir(setting.Form) ? OwnerTaxRules.EffectiveFor(owner.Terms, period)?.IncomeTaxForm ?? setting.Form : setting.Form;

    private static (string Kind, string Code) ReturnOf(string form) => form switch
    {
        IncomeTaxForms.Scale => (TaxDeadlineKinds.ReturnScale, TaxReturnForms.Scale),
        IncomeTaxForms.Linear => (TaxDeadlineKinds.ReturnLinear, TaxReturnForms.Linear),
        IncomeTaxForms.LumpSum => (TaxDeadlineKinds.ReturnLumpSum, TaxReturnForms.LumpSum),
        _ => ("", "")
    };

    private static string? Person(TaxCalendarOwner owner) => owner.ContactId == 0 ? null : owner.Name;

    private static string Quarter(int period) => $"{(period % 100 + 2) / 3}. kwartał {period / 100}";

    private static IEnumerable<string> Remarks(TaxCalendarSource source, Func<int, TaxCalendarSetting?> setting)
    {
        const string where = " (Ustawienia firmy → Podatki).";
        var now = setting(source.Today.Year * 100 + source.Today.Month);
        if (now is null) yield return "Nie podano formy opodatkowania, więc nie ma terminów podatku dochodowego, ZUS i VAT" + where;
        else
        {
            if (now.VatStatus != VatStatuses.Exempt && source.JpkVatForm is null) yield return "Nie wybrano rodzaju pliku JPK_VAT, więc nie ma terminów VAT" + where;
            if ((IncomeTaxForms.KeepsKpir(now.Form) || now.Form == IncomeTaxForms.LumpSum) && now.AdvancePayments is null && source.Owners.All(x => OwnerTaxRules.EffectiveFor(x.Terms, source.Today.Year * 100 + source.Today.Month)?.AdvancePayments is null))
                yield return "Nie ustalono, czy podatek wpłaca się co miesiąc, czy co kwartał, więc nie ma terminów wpłat" + where;
            if (now.Form == IncomeTaxForms.TaxCard) yield return "Terminów karty podatkowej (wpłata do 7. dnia miesiąca, PIT-16A) kalendarz nie pokazuje.";
            if (now.Form == IncomeTaxForms.Accounts) yield return "Terminów CIT, ZUS i sprawozdania spółki z księgami rachunkowymi kalendarz nie pokazuje.";
        }
    }
}
