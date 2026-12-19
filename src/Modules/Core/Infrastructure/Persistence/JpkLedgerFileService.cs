using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-088: pliki JPK_PKPIR, JPK_EWP i JPK_ST — składa dane z bazy firmy, pokazuje podgląd z uwagami i wytwarza plik zapisany w tabeli deklaracji
// (DeclarationService.AddGenerated). Budowa XML i kontrola XSD — JpkLedgerWriters (Core.Application). Podgląd niczego nie zapisuje.
public sealed class JpkLedgerFileService(CompanyDbContext db, CompanyFileStorage files, TaxRuleBook book, TimeProvider clock)
{
    public const int MaxRemarks = 1000;
    public const int MaxChanges = 500;
    private static readonly string[] Submitted = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];

    private sealed record Scope(string Kind, JpkLedgerForm Form, bool OnDemand, DateOnly From, DateOnly To, Func<int, string?> TaxFormFor, string? TaxForm)
    {
        public int Year => To.Year;
        public int First => TablePeriods.Of(From);
        public int Last => TablePeriods.Of(To);
        private bool WholeFirst => From.Day == 1;
        private bool WholeLast => To == TablePeriods.Next(Last).AddDays(-1);
        public bool WholeMonths => WholeFirst && WholeLast;

        // Wpis należy do pliku według miesiąca księgi; w niepełnym miesiącu na początku albo końcu okresu decyduje data zdarzenia.
        public bool Covers(int period, DateOnly date) =>
            period >= First && period <= Last && (WholeFirst || period != First || date >= From) && (WholeLast || period != Last || date <= To);

        // Ten sam warunek od początku roku — do obliczenia dochodu (ADR-088 §4.1).
        public bool UpToEnd(int period, DateOnly date) => period / 100 == Year && period <= Last && (WholeLast || period != Last || date <= To);

        public bool Fits(string? form) => Kind switch
        {
            JpkLedgerKinds.Kpir => IncomeTaxForms.KeepsKpir(form),
            JpkLedgerKinds.Revenue => RevenueRecordRules.KeepsRecords(form),
            _ => IncomeTaxForms.KeepsKpir(form) || RevenueRecordRules.KeepsRecords(form)
        };
    }

    // Dane jednego rodzaju pliku: zbudowany plik i liczby do podglądu.
    private sealed record Part(JpkLedgerBuild File, int Rows, decimal Total, decimal? YearWriteOffs = null, JpkLedgerIncome? Income = null, int Placeholders = 0);

    private sealed record Built(Scope Scope, byte Purpose, JpkLedgerInput Input, Part Part, Declaration? Corrects, JpkLedgerChange[] Changes, int[] Unsent, JpkLedgerRemark[] Remarks,
        string? Fingerprint);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);
    private static DeclarationException Invalid(string message) => Error(400, "validation_failed", message);
    private static JpkLedgerRemark Block(string text) => new(JpkLedgerRemarkKinds.Blocking, text);
    private static JpkLedgerRemark Remind(string text) => new(JpkLedgerRemarkKinds.Reminder, text);

    // --- Okres, wzór i forma opodatkowania ---

    private async Task<Scope> Resolve(JpkLedgerRequest? request, CancellationToken ct)
    {
        if (request is null || !JpkLedgerKinds.All.Contains(request.Kind)) throw Invalid("Wybierz rodzaj pliku: księga, ewidencja przychodów albo środki trwałe.");
        var kind = request.Kind!;
        var today = PolishTime.Today(clock);
        var taxFormFor = (await new KpirEntryService(db, clock).Context(ct)).IncomeTaxFormFor;
        DateOnly from, to;
        if (request.OnDemand)
        {
            if (request.From is not { } start || request.To is not { } end) throw Invalid("Podaj okres z wezwania urzędu: datę od i datę do.");
            (from, to) = (start, end);
            if (from > to) throw Invalid("Początek okresu jest późniejszy niż koniec.");
            if (from.Year != to.Year) throw Invalid("Okres pliku musi mieścić się w jednym roku. Gdy wezwanie dotyczy kilku lat, wytwórz osobny plik na każdy rok.");
            if (to > today) throw Invalid("Koniec okresu jest w przyszłości.");
        }
        else
        {
            if ((request.To ?? request.From)?.Year is not { } year) throw Invalid("Podaj rok pliku.");
            if (year >= today.Year) throw Invalid($"Rok {year} jeszcze się nie skończył. Plik roczny powstaje po jego zakończeniu; za część roku wybierz „Na żądanie urzędu”.");
            if (year < JpkLedgerKinds.FirstAnnualYear)
                throw Invalid($"Pliki roczne składa się za okresy od {JpkLedgerKinds.FirstAnnualYear} r. Za wcześniejsze lata wybierz „Na żądanie urzędu”.");
            if (kind == JpkLedgerKinds.Assets && year < JpkLedgerKinds.FirstAnnualAssetsYear)
                throw Invalid($"JPK_ST składa się co roku dopiero od {JpkLedgerKinds.FirstAnnualAssetsYear} r. Na żądanie urzędu można go wytworzyć od razu.");
            // Bez podanych dat: miesiące tej formy opodatkowania, przy jednej formie — cały rok (ADR-088 §3).
            var probe = new Scope(kind, JpkLedgerForms.For(kind, year)!, false, default, default, taxFormFor, null);
            var months = Enumerable.Range(1, 12).Select(x => year * 100 + x).Where(x => probe.Fits(taxFormFor(x))).ToArray();
            from = request.From ?? (months.Length == 0 ? new(year, 1, 1) : TablePeriods.First(months[0]));
            to = request.From is not null && request.To is { } given ? given : months.Length == 0 ? new(year, 12, 31) : TablePeriods.Next(months[^1]).AddDays(-1);
            if (from > to || from.Year != to.Year) throw Invalid("Okres pliku musi mieścić się w jednym roku, a początek nie może być późniejszy niż koniec.");
        }
        if (from.Year is < 2000 or > 9998) throw Invalid("Podaj rok RRRR.");
        var form = JpkLedgerForms.For(kind, to.Year) ?? throw Error(400, "jpk_ledger_no_schema",
            $"Za {to.Year} r. Ministerstwo Finansów nie ma struktury JPK dla środków trwałych. Urzędowi przekaż wydruk ewidencji" +
            (to.Year >= 2022 ? " (przy ryczałcie wykaz środków jest w pliku ewidencji przychodów)." : "."));
        return new(kind, form, request.OnDemand, from, to, taxFormFor, taxFormFor(TablePeriods.Of(to)));
    }

    private static void FormRemarks(Scope scope, List<JpkLedgerRemark> remarks)
    {
        var months = Enumerable.Range(scope.First, scope.Last - scope.First + 1).Select(x => (Period: x, Form: scope.TaxFormFor(x))).ToArray();
        if (months.Where(x => x.Form is null).Select(x => x.Period).ToArray() is { Length: > 0 } unknown)
            remarks.Add(Block($"Nie ma formy opodatkowania za {ClosedPeriodAreas.Month(unknown[0])} — uzupełnij ją w Ustawieniach firmy → Podatki."));
        else if (!months.Any(x => scope.Fits(x.Form)))
            remarks.Add(Block($"Forma opodatkowania w tym okresie to „{IncomeTaxForms.Label(scope.TaxForm)}” — ten plik jej nie dotyczy."));
        else if (scope.Kind == JpkLedgerKinds.Assets && months.Any(x => IncomeTaxForms.KeepsKpir(x.Form)) && months.Any(x => RevenueRecordRules.KeepsRecords(x.Form)))
            remarks.Add(Block("W tym okresie zmieniła się forma opodatkowania. Wzór środków trwałych jest inny przy księdze i przy ryczałcie — wytwórz osobny plik dla miesięcy każdej formy."));
    }

    // Wpis w miesiącu, w którym firma nie prowadzi tej ewidencji, nie może trafić do pliku po cichu.
    private static void FormRemark(Scope scope, List<JpkLedgerRemark> remarks, int period, int lp, string? proof, int entryId, int? documentId)
    {
        if (scope.TaxFormFor(period) is not { } form || scope.Fits(form)) return;
        remarks.Add(new(JpkLedgerRemarkKinds.Blocking, $"Wpis jest w {ClosedPeriodAreas.Month(period)}, a forma opodatkowania to wtedy „{IncomeTaxForms.Label(form)}”.",
            JpkLedgerXml.Subject(lp, proof), entryId, documentId));
    }

    // --- Dane pliku ---

    // Podpowiedzi z poprzedniego pliku tego rodzaju: metoda kasowa i adres potrzebny tylko wzorom sprzed 2026 r.
    private async Task<JpkLedgerInput> Suggested(Scope scope, CancellationToken ct)
    {
        var region = scope.Form.OnDemandOnly ? (await Address(scope.To, ct))?.Region : null;
        var last = await db.Declarations.AsNoTracking().Where(x => x.FormCode == scope.Kind && x.FileSha256 != null).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (await Stored(last, ct) is not { Root: { } root }) return new(Region: region);
        string? Text(string name) =>
            root.Elements().FirstOrDefault(x => x.Name.LocalName == "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value;
        return new(CashMethod: Text("Kasowy_PIT") == "1", Region: region ?? Text("Wojewodztwo"), District: Text("Powiat"), Commune: Text("Gmina"), PostOffice: Text("Poczta"));
    }

    private async Task<ContractorAddress?> Address(DateOnly day, CancellationToken ct) =>
        ContractorHistory.AddressOn(await db.ContractorAddresses.AsNoTracking().Where(x => x.ContractorId == 0 && x.AddressTypeId == 1).ToListAsync(ct), 1, day);

    private async Task<XDocument?> Stored(Declaration? row, CancellationToken ct)
    {
        if (row?.FileSha256 is null || row.FileStoreYear is not { } year) return null;
        try { return await files.Get(year, row.FileSha256, ct) is { } stored ? JpkV7Compare.Load(stored.Content) : null; }
        catch (FileStoreUnavailableException) { return null; }
        catch (FileStorePendingException) { return null; }
    }

    private static void Check(JpkLedgerInput input)
    {
        static bool Money(decimal? x) => x is null || (x is >= 0 and <= 9_999_999_999_999m && decimal.Round(x.Value, 2) == x);
        if (!Money(input.InKindWages) || !Money(input.Opening) || !Money(input.Closing))
            throw Invalid("Wartości spisów i wynagrodzeń w naturze: kwota od zera, najwyżej dwa miejsca po przecinku.");
        if (new[] { input.Region, input.District, input.Commune, input.PostOffice }.Any(x => x?.Trim().Length > 60))
            throw Invalid("Województwo, powiat, gmina i poczta: najwyżej 60 znaków.");
    }

    private async Task<Built> Compose(Scope scope, JpkLedgerInput input, string? caseNumber, CancellationToken ct)
    {
        Check(input);
        if (caseNumber is { Length: > 100 }) throw Invalid("Znak sprawy: najwyżej 100 znaków.");
        var remarks = new List<JpkLedgerRemark>();
        FormRemarks(scope, remarks);
        var corrects = scope.OnDemand ? null : await db.Declarations.AsNoTracking()
            .Where(x => x.FormCode == scope.Kind && !x.IsOnDemand && x.Period / 100 == scope.Year && Submitted.Contains(x.Status)).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var purpose = scope.OnDemand ? (byte)(scope.Form.OnDemandOnly ? 1 : 0) : corrects is null ? (byte)1 : (byte)2;
        JpkCompanyAddress? address = null;
        if (scope.Form.OnDemandOnly)
        {
            var a = await Address(scope.To, ct);
            address = new(a?.CountryCode, input.Region ?? a?.Region, input.District, input.Commune, a?.Street, a?.BuildingNo, a?.ApartmentNo, a?.City, a?.PostalCode, input.PostOffice);
        }
        var head = new JpkLedgerHead(scope.Form, purpose, scope.From, scope.To, await db.CompanyProfiles.AsNoTracking().Select(x => x.IncomeTaxOfficeCode).SingleAsync(ct),
            clock.GetUtcNow(), await JpkSubjectReader.Read(db, scope.To, ct), input.CashMethod, address);
        var part = scope.Kind switch
        {
            JpkLedgerKinds.Kpir => await Kpir(scope, head, input, remarks, ct),
            JpkLedgerKinds.Revenue => await Revenue(scope, head, remarks, ct),
            _ => await Assets(scope, head, remarks, ct)
        };
        remarks.AddRange(part.File.Remarks);

        JpkLedgerChange[] changes = [];
        if (corrects is not null && part.File.Document is { } document)
        {
            if (await Stored(corrects, ct) is not { } before) remarks.Add(Remind($"Nie ma treści złożonego pliku {corrects.DocumentNumber}, więc program nie pokaże różnic."));
            else if ((changes = JpkLedgerCompare.Changes(before, document)).Length == 0)
                remarks.Add(Block($"Dane nie różnią się od złożonego pliku {corrects.DocumentNumber} — korekta nie jest potrzebna."));
        }
        var unsent = db.Declarations.AsNoTracking().Where(x => x.FormCode == scope.Kind && x.Status == DeclarationStatus.Created && x.IsOnDemand == scope.OnDemand);
        unsent = scope.OnDemand ? unsent.Where(x => x.PeriodFrom == scope.From && x.PeriodTo == scope.To && x.CaseNumber == caseNumber) : unsent.Where(x => x.Period / 100 == scope.Year);
        var fingerprint = part.File.Document is { } ready && !remarks.Any(x => x.IsBlocking) ? JpkLedgerCompare.Fingerprint(ready) : null;
        return new(scope, purpose, input, part, corrects, changes, await unsent.Select(x => x.Id).ToArrayAsync(ct), [.. remarks], fingerprint);
    }

    // Lp. pliku: jak w księdze, także dawne numery ze starego VATowca. Wzór wymaga Lp. w każdym wierszu, więc gdy stary program którejś nie nadał, wiersze pliku liczymy po kolei.
    private static Dictionary<int, int> Numbers(IEnumerable<(int Id, KpirPosition Position)> entries, List<JpkLedgerRemark> remarks)
    {
        var rows = entries.ToArray();
        if (rows.Any(x => x.Position.Number == 0))
        {
            remarks.Add(Remind("Część wpisów ze starego VATowca nie ma Lp., więc wiersze pliku są ponumerowane po kolei. Lp. na ekranie i wydruku się nie zmieniają."));
            return rows.Select((x, i) => (x.Id, Number: i + 1)).ToDictionary(x => x.Id, x => x.Number);
        }
        if (rows.DistinctBy(x => x.Position.Number).Count() < rows.Length)
            remarks.Add(Remind("Wpisy ze starego VATowca mają Lp. liczone od nowa w każdym miesiącu, więc w pliku numery się powtarzają."));
        return rows.ToDictionary(x => x.Id, x => x.Position.Number);
    }

    private async Task<Part> Kpir(Scope scope, JpkLedgerHead head, JpkLedgerInput input, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        var all = await db.KpirEntries.AsNoTracking().Where(x => x.Period / 100 == scope.Year).ToListAsync(ct);
        var lp = KpirOrder.Positions(all.Select(x => new KpirOrderRow(x.Id, x.Period, x.EventDate, x.LegacyNumber)));
        var entries = all.Where(x => scope.Covers(x.Period, x.EventDate)).OrderBy(x => lp[x.Id].Order).ToArray();
        var numbers = Numbers(entries.Select(x => (x.Id, lp[x.Id])), remarks);
        JpkKpirRow Row(KpirEntry x) => new(x.Id, x.DocumentId, numbers.GetValueOrDefault(x.Id), x.EventDate, x.ProofNumber, x.KsefNumber, x.CounterpartyCountryCode, x.CounterpartyTaxId, x.CounterpartyName,
            x.CounterpartyAddress, x.Description, x.SalesRevenue, x.OtherRevenue, x.PurchaseGoods, x.IncidentalCosts, x.Salaries, x.OtherExpenses, x.FreeAmount, x.ResearchDescription,
            x.ResearchAmount, x.Notes);
        foreach (var x in entries) FormRemark(scope, remarks, x.Period, numbers[x.Id], x.ProofNumber, x.Id, x.DocumentId);
        if (entries.Count(x => !string.IsNullOrWhiteSpace(x.FreeText)) is > 0 and var free)
            remarks.Add(Remind($"Wpisy z tekstem w kolumnie „Wolna”: {free}. Wzór MF przyjmuje w niej tylko kwotę, więc tekst do pliku nie trafi."));

        // Początek księgi w roku: w pliku rocznym data „od”, na żądanie — pierwszy miesiąc formy z księgą.
        var start = !scope.OnDemand ? scope.From
            : Enumerable.Range(1, 12).Select(x => scope.Year * 100 + x).Where(x => scope.Fits(scope.TaxFormFor(x))).Select(x => (DateOnly?)TablePeriods.First(x)).FirstOrDefault()
                ?? new(scope.Year, 1, 1);
        var inventories = await new KpirInventoryService(db, clock).List(scope.Year, scope.Year, ct);
        var opening = start == new DateOnly(scope.Year, 1, 1) ? KpirInventoryRules.Opening(scope.Year, inventories)
            : inventories.LastOrDefault(x => x.Date == start) ?? inventories.LastOrDefault(x => x.Date == start.AddDays(-1));
        var closing = scope.To == new DateOnly(scope.Year, 12, 31) ? KpirInventoryRules.Closing(scope.Year, inventories)
            : inventories.LastOrDefault(x => x.Date == scope.To && x.Id != opening?.Id);
        (decimal Value, string? Source) Inventory(KpirInventorySummary? found, decimal? typed, string when, DateOnly day)
        {
            if (found is not null) return (found.Total, $"spis z {found.Date:dd.MM.yyyy}");
            if (typed is { } value) return (value, "kwota wpisana w danych pliku");
            remarks.Add(Block($"Brak spisu z natury {when} ({day:dd.MM.yyyy}). Dodaj spis w księdze albo wpisz jego wartość w danych pliku — 0,00, gdy towarów i materiałów nie było."));
            return (0, null);
        }
        var (openingValue, openingSource) = Inventory(opening, input.Opening, "na początek", start);
        var (closingValue, closingSource) = Inventory(closing, input.Closing, "na koniec okresu", scope.To);
        var counted = all.Where(x => scope.UpToEnd(x.Period, x.EventDate)).Select(Row).ToArray();
        if (input.InKindWages is null && counted.Any(x => x.Salaries is not null))
            remarks.Add(Remind("Wynagrodzenia w naturze ujęte też w innych kolumnach: przyjęto 0,00. Jeżeli były, wpisz ich kwotę w danych pliku."));
        var advances = await Advances(scope.Last, ct);
        var income = KpirYearIncome.Calculate(counted, openingValue, closingValue, input.InKindWages ?? 0, openingSource, closingSource)
            with
        { Advances = advances, AdvancesPeriod = advances is null ? null : scope.Last };
        var others = inventories.Where(x => x.Date >= scope.From && x.Date <= scope.To && x.Id != opening?.Id && x.Id != closing?.Id).Select(x => (x.Date, x.Total)).ToArray();
        var rows = entries.Select(Row).ToArray();
        return new(JpkKpirWriter.Build(new(head, income, others, rows, input.AcceptPlaceholders)), rows.Length, rows.Sum(x => x.Revenue), null,
            openingSource is null || closingSource is null ? null : income, rows.Count(x => x.HasNoCounterparty));
    }

    // Dochód z zapisanych zaliczek ostatniego miesiąca: suma części wspólników, tylko gdy zapisano je dla wszystkich.
    private async Task<decimal?> Advances(int period, CancellationToken ct)
    {
        var owners = await db.ContractorContacts.AsNoTracking().CountAsync(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct);
        var latest = (await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.Period == period).Select(x => new { x.ContactId, x.Version, x.Income }).ToListAsync(ct))
            .GroupBy(x => x.ContactId).Select(x => x.OrderByDescending(v => v.Version).First()).ToArray();
        return owners > 0 && latest.Length == owners ? latest.Sum(x => x.Income) : null;
    }

    private async Task<Part> Revenue(Scope scope, JpkLedgerHead head, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        var all = await db.RevenueEntries.AsNoTracking().Where(x => x.Period / 100 == scope.Year).ToListAsync(ct);
        var lp = RevenueOrder.Positions(all.Select(x => new KpirOrderRow(x.Id, x.Period, x.RevenueDate, x.LegacyNumber)));
        var entries = all.Where(x => scope.Covers(x.Period, x.RevenueDate)).OrderBy(x => lp[x.Id].Order).ToArray();
        var numbers = Numbers(entries.Select(x => (x.Id, lp[x.Id])), remarks);
        foreach (var x in entries) FormRemark(scope, remarks, x.Period, numbers[x.Id], x.ProofNumber, x.Id, x.DocumentId);
        var rows = entries.Select(x => new JpkRevenueRow(x.Id, x.DocumentId, numbers[x.Id], x.EntryDate, x.RevenueDate, x.ProofNumber, x.KsefNumber, x.CounterpartyCountryCode,
            x.CounterpartyTaxId, [.. x.Amounts.Select(a => new LumpSumAmount(a.Rate, a.Amount))], x.Notes)).ToArray();
        var assets = scope.Form.HasAssetList ? await AssetRows(scope, remarks, ct) : [];
        if (await db.PrivateRentRevenues.AnyAsync(x => x.ReceivedOn >= scope.From && x.ReceivedOn <= scope.To, ct))
            remarks.Add(Remind("Najem prywatny właścicieli nie jest częścią ewidencji firmy i do pliku nie wchodzi."));
        return new(JpkRevenueWriter.Build(new(head, rows, assets)), rows.Length, rows.Sum(x => x.Amounts.Sum(a => a.Amount)));
    }

    private async Task<JpkAssetRow[]> AssetRows(Scope scope, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        var assets = await new AssetService(db, clock, book).ReadAll(ct);
        var ids = assets.SelectMany(x => x.Events).Select(x => x.Event.DocumentId).OfType<int>().Distinct().ToArray();
        var numbers = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.KsefNumber, ct);
        var (rows, notes) = JpkAssetRows.Build(assets, scope.From, scope.To, book, id => numbers.GetValueOrDefault(id));
        remarks.AddRange(notes);
        return rows;
    }

    private async Task<Part> Assets(Scope scope, JpkLedgerHead head, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        if (!scope.WholeMonths) remarks.Add(Remind("Odpisy amortyzacyjne są miesięczne — plik obejmuje odpisy całych miesięcy okresu."));
        var rows = await AssetRows(scope, remarks, ct);
        if (rows.Length == 0) remarks.Add(Remind("W tym okresie ewidencja środków trwałych jest pusta — plik będzie bez wierszy."));
        return new(JpkAssetWriter.Build(new(head, RevenueRecordRules.KeepsRecords(scope.TaxForm), rows)), rows.Length, rows.Sum(x => x.UpdatedValue ?? x.InitialValue), rows.Sum(x => x.YearWriteOffs));
    }

    // Uwagi, które nie wstrzymują pliku: niezamknięte miesiące, dokumenty nieujęte, zaliczka za ostatni miesiąc, obowiązek i sposób przekazania.
    private async Task<List<JpkLedgerRemark>> Reminders(Scope scope, CancellationToken ct)
    {
        var remarks = new List<JpkLedgerRemark>();
        var closed = await db.ClosedPeriods.AsNoTracking().CountAsync(x => x.Area == ClosedPeriodAreas.Pit && x.Period >= scope.First && x.Period <= scope.Last, ct);
        if (scope.Last - scope.First + 1 - closed is > 0 and var open) remarks.Add(Remind($"Niezamknięte miesiące podatku dochodowego w okresie pliku: {open}. Dane mogą się jeszcze zmienić."));
        if (!scope.WholeMonths && scope.Kind != JpkLedgerKinds.Assets)
            remarks.Add(Remind("Okres nie obejmuje pełnych miesięcy — w niepełnym miesiącu o wejściu wpisu do pliku decyduje jego data."));
        var pending = scope.Kind switch
        {
            JpkLedgerKinds.Kpir => (await new KpirEntryService(db, clock).Pending(scope.First, scope.Last, ct)).Length,
            JpkLedgerKinds.Revenue when scope.Last >= RevenueRecordRules.FirstPeriod => (await new RevenueEntryService(db, clock, book).Pending(scope.First, scope.Last, ct)).Length,
            _ => 0
        };
        if (pending > 0) remarks.Add(Remind($"Dokumenty z tego okresu jeszcze nieujęte w {(scope.Kind == JpkLedgerKinds.Kpir ? "księdze" : "ewidencji przychodów")}: {pending}."));
        if (scope.OnDemand)
        {
            remarks.Add(Remind("Plik na żądanie wyślij przez bramkę MF albo przekaż na nośniku. Nie wolno wysłać go pocztą elektroniczną."));
            return remarks;
        }
        var saved = scope.Kind switch
        {
            JpkLedgerKinds.Kpir => await db.IncomeTaxCalculations.AnyAsync(x => x.Period == scope.Last, ct),
            JpkLedgerKinds.Revenue => await db.LumpSumCalculations.AnyAsync(x => x.Period == scope.Last, ct),
            _ => true
        };
        if (!saved) remarks.Add(Remind($"Nie zapisano obliczenia podatku za {ClosedPeriodAreas.Month(scope.Last)}."));
        remarks.Add(Remind($"Termin złożenia: 30 kwietnia {scope.Year + 1} r. O obowiązku decyduje rozliczanie VAT (JPK_V7M) na dzień założenia ksiąg — sprawdź, czy dotyczy firmy."));
        return remarks;
    }

    private static string? CaseNumber(JpkLedgerRequest request) => request.OnDemand && !string.IsNullOrWhiteSpace(request.CaseNumber) ? request.CaseNumber.Trim() : null;

    public async Task<JpkLedgerPreview> Preview(JpkLedgerRequest? request, CancellationToken ct)
    {
        var scope = await Resolve(request, ct);
        var built = await Compose(scope, request!.Input ?? await Suggested(scope, ct), CaseNumber(request), ct);
        var remarks = built.Remarks.Concat(await Reminders(scope, ct)).Distinct().OrderBy(x => x.IsBlocking ? 0 : 1).ToArray();
        if (remarks.Length > MaxRemarks)
            remarks = [Remind($"Uwag jest {remarks.Length}. Lista pokazuje pierwsze {MaxRemarks} — popraw je i przelicz plik ponownie."), .. remarks.Take(MaxRemarks)];
        var part = built.Part;
        return new(scope.Kind, scope.Form.SystemCode, scope.OnDemand, scope.From, scope.To, built.Purpose, scope.TaxForm, part.Rows, part.Total, part.YearWriteOffs, part.Income,
            part.Placeholders, scope.Form.OnDemandOnly, built.Input, built.Corrects?.Id, built.Corrects?.DocumentNumber, [.. built.Changes.Take(MaxChanges)], built.Changes.Length,
            built.Unsent.Length, remarks, built.Fingerprint);
    }

    // Plik powstaje z tych samych danych, które użytkownik widział w podglądzie (odcisk); odczyt pod blokadą księgi firmy.
    public async Task<(JpkLedgerGenerated Result, bool Replay)> Generate(JpkLedgerRequest? request, DeclarationActor actor, CancellationToken ct)
    {
        if (request?.OperationId is not { } operationId || operationId == Guid.Empty) throw Error(400, "operation_key_missing", "Brak klucza operacji.");
        var declarations = new DeclarationService(db, files, clock);
        var hash = TaxItemStore.Hash(new { Operation = "GenerateJpkLedger", Request = request with { OperationId = null } });
        if (await Replayed(declarations, operationId, hash, actor, ct) is { } done) return (done, true);
        if (request.Input is not { } input || string.IsNullOrEmpty(request.Fingerprint)) throw Error(409, "jpk_ledger_preview_required", "Najpierw przelicz plik i sprawdź podgląd.");
        var caseNumber = CaseNumber(request);
        Built built;
        await using (await db.Database.BeginTransactionAsync(ct))
        {
            await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
            built = await Compose(await Resolve(request, ct), input, caseNumber, ct);
        }
        if (built.Fingerprint is null || built.Part.File.Content is not { } content)
            throw Error(409, "jpk_ledger_blocked", "Plik nie powstanie: " +
                string.Join(" ", built.Remarks.Where(x => x.IsBlocking).Take(3).Select(x => x.Subject is null ? x.Text : $"{x.Subject}: {x.Text}")));
        if (built.Fingerprint != request.Fingerprint) throw Error(409, "jpk_ledger_changed", "Dane zmieniły się od ostatniego podglądu. Przelicz plik i sprawdź go jeszcze raz.");
        var scope = built.Scope;
        if (built.Unsent.Length > 0 && !request.ReplaceUnsent)
        {
            // Równoległe żądanie mogło zakończyć zapis w czasie budowy pliku.
            if (await Replayed(declarations, operationId, hash, actor, ct) is { } concurrent) return (concurrent, true);
            throw Error(409, "jpk_ledger_unsent_exists", $"W tabeli deklaracji jest niewysłany plik {scope.Kind} za ten okres ({built.Unsent.Length}). Zastąpić go nowym?");
        }
        var what = scope.OnDemand ? "na-zadanie" : built.Purpose == 1 ? "zlozenie" : "korekta";
        var fileName = $"{scope.Kind}_{scope.From:yyyyMMdd}-{scope.To:yyyyMMdd}_{what}_{PolishTime.Local(clock.GetUtcNow()):yyyyMMdd-HHmmss}.xml";
        var (result, replayed) = await declarations.AddGenerated(operationId, hash, content, fileName, request.ComputerName, built.Corrects?.Id, [],
            request.ReplaceUnsent ? built.Unsent : [], actor, ct, caseNumber);
        if (replayed) return (await FromStored(declarations, result, ct), true);
        return (new(result, fileName, Convert.ToBase64String(content), [.. built.Remarks.Where(x => !x.IsBlocking).Take(MaxRemarks)]), false);
    }

    private static async Task<JpkLedgerGenerated?> Replayed(DeclarationService declarations, Guid operationId, string hash, DeclarationActor actor, CancellationToken ct) =>
        await declarations.Previous(operationId, actor, ct) is { } previous ? await FromStored(declarations, DeclarationService.Replay(previous, hash).Item1, ct) : null;

    private static async Task<JpkLedgerGenerated> FromStored(DeclarationService declarations, DeclarationResponse stored, CancellationToken ct)
    {
        var file = await declarations.File(stored.Id, DeclarationFileKinds.Xml, ct);
        return new(await declarations.Get(stored.Id, ct), file.FileName, file.ContentBase64, []);
    }
}
