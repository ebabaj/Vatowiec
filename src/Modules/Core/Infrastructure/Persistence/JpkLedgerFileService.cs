using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-088, ADR-089: pliki JPK składane według definicji — wczytuje tylko te dane firmy, z których definicja korzysta, pokazuje podgląd z uwagami i wytwarza
// plik zapisany w tabeli deklaracji (DeclarationService.AddGenerated). Plik buduje JpkDefinitionWriter, wzory sprzed 2026 r. — JpkLedgerWriters.
// Podgląd niczego nie zapisuje.
public sealed class JpkLedgerFileService(CompanyDbContext db, CompanyFileStorage files, TaxRuleBook book, TimeProvider clock, JpkDefinitionBook? definitions = null)
{
    private readonly JpkDefinitionBook _definitions = definitions ?? JpkDefinitionBook.BuiltIn;
    // Próbny plik (ADR-089 §3): szkic definicji zamiast obowiązującej, dla dowolnego okresu z danymi firmy i każdego sposobu składania.
    private readonly JpkBookEntry? _trial;
    public JpkLedgerFileService(CompanyDbContext db, CompanyFileStorage files, TaxRuleBook book, TimeProvider clock, JpkDefinitionBook definitions, JpkBookEntry trial)
        : this(db, files, book, clock, definitions) =>
        _trial = trial with { File = trial.File with { Definition = trial.Definition with { FromPeriod = 200001, ToPeriod = JpkDefinition.NoEnd, Modes = JpkModes.All, YearlyFrom = null } } };
    public const int MaxRemarks = 1000;
    public const int MaxChanges = 500;
    private static readonly string[] Submitted = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];

    // Old — wzór sprzed 2026 r., Entry — definicja pliku; zawsze jest dokładnie jedno z nich. Areas — potrzebne części danych (JpkDataAreas).
    private sealed record Scope(string Kind, JpkLedgerForm? Old, JpkBookEntry? Entry, HashSet<string> Areas, bool OnDemand, bool Monthly, DateOnly From, DateOnly To,
        Func<int, string?> TaxFormFor, string? TaxForm)
    {
        public string Name => JpkLedgerKinds.All.Contains(Kind) ? JpkLedgerKinds.Label(Kind) : Entry?.Definition.Name ?? Kind;
        public string SystemCode => Old?.SystemCode ?? Entry!.Definition.SystemCode;
        public bool Uses(string area) => Areas.Contains(area);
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

        // Plik zależny od formy opodatkowania: księga, ewidencja przychodów albo środki trwałe.
        public bool DependsOnTaxForm => Uses(JpkDataAreas.Kpir) || Uses(JpkDataAreas.Revenue) || Uses(JpkDataAreas.Assets);

        public bool Fits(string? form)
        {
            var (kpir, revenue) = (Uses(JpkDataAreas.Kpir), Uses(JpkDataAreas.Revenue));
            if (!kpir && !revenue) (kpir, revenue) = (true, true);
            return !DependsOnTaxForm || (kpir && IncomeTaxForms.KeepsKpir(form)) || (revenue && RevenueRecordRules.KeepsRecords(form));
        }
    }

    // Zbudowany plik i liczby do podglądu.
    private sealed record Part(JpkLedgerBuild File, int Rows, decimal Total, decimal? YearWriteOffs = null, JpkLedgerIncome? Income = null, int Placeholders = 0);
    private sealed record KpirData(JpkKpirRow[] Rows, JpkLedgerIncome Income, (DateOnly Date, decimal Value)[] Inventories);

    private sealed record Built(Scope Scope, byte Purpose, JpkLedgerInput Input, Part Part, Declaration? Corrects, JpkLedgerChange[] Changes, int[] Unsent, JpkLedgerRemark[] Remarks,
        string? Fingerprint);

    private static DeclarationException Error(int status, string code, string message) => new(status, code, message);
    private static DeclarationException Invalid(string message) => Error(400, "validation_failed", message);
    private static JpkLedgerRemark Block(string text) => new(JpkLedgerRemarkKinds.Blocking, text);
    private static JpkLedgerRemark Remind(string text) => new(JpkLedgerRemarkKinds.Reminder, text);

    // --- Okres, wzór i forma opodatkowania ---

    private async Task<Scope> Resolve(JpkLedgerRequest? request, CancellationToken ct)
    {
        if (request?.Kind is not { Length: > 0 and <= 30 } kind || (_trial is null ? !_definitions.Choices().Any(x => x.Kind == kind) : _trial.Definition.Kind != kind)) throw Invalid("Wybierz rodzaj pliku z listy.");
        var today = PolishTime.Today(clock);
        var taxFormFor = (await new KpirEntryService(db, clock).Context(ct)).IncomeTaxFormFor;
        Scope New(DateOnly start, DateOnly end)
        {
            var old = _trial is null ? JpkLedgerForms.For(kind, end.Year) : null;
            var entry = _trial ?? (old is null ? _definitions.For(kind, TablePeriods.Of(end)) : null);
            if (old is null && entry is null) throw NoSchema(kind, end);
            var areas = entry is not null ? JpkDefinitionAreas.Of(entry.Definition) : [kind == JpkLedgerKinds.Kpir ? JpkDataAreas.Kpir : JpkDataAreas.Revenue];
            if (entry is not null && entry.Definition.FromPeriod > TablePeriods.Of(start))
                throw Invalid($"Plik {entry.Definition.SystemCode} obowiązuje od {ClosedPeriodAreas.Month(entry.Definition.FromPeriod)}, a okres zaczyna się wcześniej. Wytwórz osobne pliki przed tym miesiącem i od niego.");
            return new(kind, old, entry, areas, request.OnDemand, !request.OnDemand && request.Monthly, start, end, taxFormFor, taxFormFor(TablePeriods.Of(end)));
        }
        void Requires(Scope scope, string mode)
        {
            if (scope.Entry is { } x && !x.Definition.Modes.Contains(mode)) throw Invalid($"Pliku {scope.SystemCode} nie składa się {JpkModes.Label(mode)}.");
        }
        if (request.OnDemand)
        {
            if (request.From is not { } start || request.To is not { } end) throw Invalid("Podaj okres z wezwania urzędu: datę od i datę do.");
            if (start > end) throw Invalid("Początek okresu jest późniejszy niż koniec.");
            if (start.Year != end.Year) throw Invalid("Okres pliku musi mieścić się w jednym roku. Gdy wezwanie dotyczy kilku lat, wytwórz osobny plik na każdy rok.");
            if (end > today) throw Invalid("Koniec okresu jest w przyszłości.");
            if (start.Year < 2000) throw Invalid("Podaj rok RRRR.");
            var demanded = New(start, end);
            Requires(demanded, JpkModes.OnDemand);
            return demanded;
        }
        if ((request.To ?? request.From) is not { Year: >= 2000 and <= 9998 } day) throw Invalid("Podaj rok pliku.");
        if (request.Monthly)
        {
            var month = TablePeriods.Of(day);
            if (TablePeriods.Next(month) > today) throw Invalid($"Miesiąc {ClosedPeriodAreas.Month(month)} jeszcze się nie skończył.");
            var monthly = New(TablePeriods.First(month), TablePeriods.Next(month).AddDays(-1));
            Requires(monthly, JpkModes.Monthly);
            return monthly;
        }
        var year = day.Year;
        if (year >= today.Year) throw Invalid($"Rok {year} jeszcze się nie skończył. Plik roczny powstaje po jego zakończeniu; za część roku wybierz „Na żądanie urzędu”.");
        if (_trial is null && JpkLedgerKinds.All.Contains(kind) && year < JpkLedgerKinds.FirstAnnualYear)
            throw Invalid($"Pliki roczne składa się za okresy od {JpkLedgerKinds.FirstAnnualYear} r. Za wcześniejsze lata wybierz „Na żądanie urzędu”.");
        // Bez podanych dat: miesiące tej formy opodatkowania, przy jednej formie — cały rok (ADR-088 §3).
        var whole = New(new(year, 12, 1), new(year, 12, 31));
        Requires(whole, JpkModes.Yearly);
        if (whole.Entry?.Definition.YearlyFrom is { } first && year < first) throw Invalid($"{kind} składa się co roku dopiero od {first} r. Na żądanie urzędu można go wytworzyć od razu.");
        var months = Enumerable.Range(1, 12).Select(x => year * 100 + x).Where(x => whole.Fits(taxFormFor(x))).ToArray();
        var from = request.From ?? (months.Length == 0 ? new(year, 1, 1) : TablePeriods.First(months[0]));
        var to = request.From is not null && request.To is { } given ? given : months.Length == 0 ? new(year, 12, 31) : TablePeriods.Next(months[^1]).AddDays(-1);
        if (from > to || from.Year != to.Year) throw Invalid("Okres pliku musi mieścić się w jednym roku, a początek nie może być późniejszy niż koniec.");
        return New(from, to);
    }

    private static DeclarationException NoSchema(string kind, DateOnly to) => Error(400, "jpk_ledger_no_schema",
        kind == JpkLedgerKinds.Assets && to.Year < JpkLedgerKinds.FirstAnnualYear
            ? $"Za {to.Year} r. Ministerstwo Finansów nie ma struktury JPK dla środków trwałych. Urzędowi przekaż wydruk ewidencji" +
                (to.Year >= 2022 ? " (przy ryczałcie wykaz środków jest w pliku ewidencji przychodów)." : ".")
            : $"Program nie ma definicji pliku {kind} za {ClosedPeriodAreas.Month(TablePeriods.Of(to))}. Dodaje ją administrator: Ustawienia instalacji → Pliki JPK.");

    private static void FormRemarks(Scope scope, List<JpkLedgerRemark> remarks)
    {
        if (!scope.DependsOnTaxForm) return;
        var months = Enumerable.Range(scope.First, scope.Last - scope.First + 1).Select(x => (Period: x, Form: scope.TaxFormFor(x))).ToArray();
        if (months.Where(x => x.Form is null).Select(x => x.Period).ToArray() is { Length: > 0 } unknown)
            remarks.Add(Block($"Nie ma formy opodatkowania za {ClosedPeriodAreas.Month(unknown[0])} — uzupełnij ją w Ustawieniach firmy → Podatki."));
        else if (!months.Any(x => scope.Fits(x.Form)))
            remarks.Add(Block($"Forma opodatkowania w tym okresie to „{IncomeTaxForms.Label(scope.TaxForm)}” — ten plik jej nie dotyczy."));
        else if (scope.Uses(JpkDataAreas.Assets) && months.Any(x => IncomeTaxForms.KeepsKpir(x.Form)) && months.Any(x => RevenueRecordRules.KeepsRecords(x.Form)))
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
        var region = scope.Old is not null ? (await Address(scope.To, ct))?.Region : null;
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
        if (input.Own is { Length: > 200 } || input.Own?.Any(x => x.Text is { Length: > 2000 }) == true) throw Invalid("Pola własne pliku: najwyżej 2000 znaków w polu.");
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
            .Where(x => x.FormCode == scope.Kind && !x.IsOnDemand && (scope.Monthly ? x.Period == scope.Last : x.Period / 100 == scope.Year) && Submitted.Contains(x.Status)).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var purpose = scope.OnDemand ? (byte)(scope.Old is null ? 0 : 1) : corrects is null ? (byte)1 : (byte)2;
        if (purpose == 2 && scope.Entry is { Definition.Corrections: false })
            remarks.Add(Block($"Plik za ten okres jest już złożony ({corrects!.DocumentNumber}), a według definicji tego pliku się nie koryguje."));
        var kpir = scope.Uses(JpkDataAreas.Kpir) ? await Kpir(scope, input, remarks, ct) : null;
        var revenue = scope.Uses(JpkDataAreas.Revenue) ? await Revenue(scope, remarks, ct) : null;
        var assets = scope.Uses(JpkDataAreas.Assets) || scope.Old?.HasAssetList == true ? await Assets(scope, remarks, ct) : null;
        var office = await db.CompanyProfiles.AsNoTracking().Select(x => new { x.IncomeTaxOfficeCode, x.VatTaxOfficeCode }).SingleAsync(ct);
        var subject = await JpkSubjectReader.Read(db, scope.To, ct);
        var a = await Address(scope.To, ct);
        var address = new JpkCompanyAddress(a?.CountryCode, input.Region ?? a?.Region, input.District, input.Commune, a?.Street, a?.BuildingNo, a?.ApartmentNo, a?.City, a?.PostalCode, input.PostOffice);
        JpkLedgerBuild file;
        var vatRows = 0;
        if (scope.Old is { } old)
        {
            var head = new JpkLedgerHead(old, purpose, scope.From, scope.To, office.IncomeTaxOfficeCode, clock.GetUtcNow(), subject, address);
            file = kpir is not null ? JpkKpirWriter.Build(new(head, kpir.Income, kpir.Inventories, kpir.Rows, input.AcceptPlaceholders)) : JpkRevenueWriter.Build(new(head, revenue!, assets ?? []));
        }
        else
        {
            var entry = scope.Entry!;
            var data = JpkLedgerData.Create(JpkLedgerData.Common(subject, purpose, scope.From, scope.To, clock.GetUtcNow(), office.IncomeTaxOfficeCode, office.VatTaxOfficeCode, scope.OnDemand,
                RevenueRecordRules.KeepsRecords(scope.TaxForm), input.CashMethod, input.AcceptPlaceholders, JpkVatFileService.SystemName(), address));
            var own = new OwnFieldValues(db, _definitions.OwnFields, entry.Definition);
            data = data.With(own.File(input.Own));
            if (kpir is not null)
                data = data.With(JpkLedgerData.Year(kpir.Income)).With("spisy", JpkLedgerData.Inventories(kpir.Inventories))
                    .With("ksiega", JpkLedgerData.Kpir(kpir.Rows, await own.Entries(OwnFieldPlaces.Kpir, [.. kpir.Rows.Select(x => (x.EntryId, x.DocumentId))], ct)));
            if (revenue is not null) data = data.With("przychody", JpkLedgerData.Revenue(revenue, await own.Entries(OwnFieldPlaces.Revenue, [.. revenue.Select(x => (x.EntryId, x.DocumentId))], ct)));
            if (assets is not null) data = data.With("srodki", JpkLedgerData.Assets(assets, await own.Assets([.. assets.Select(x => x.AssetId)], ct)));
            if (scope.Uses(JpkDataAreas.Vat))
            {
                var (sales, purchases) = await new JpkVatFileService(db, files, clock, _definitions).Rows(scope.First, scope.Last, ct);
                foreach (var error in sales.Errors.Concat(purchases.Errors)) remarks.Add(Block(error));
                if (!scope.WholeMonths) remarks.Add(Block("Ewidencja VAT jest miesięczna — podaj okres pełnych miesięcy."));
                vatRows = sales.Rows.Count + purchases.Rows.Count;
                data = JpkVatData.Add(data, sales.Rows, purchases.Rows, await own.Contractors([.. sales.Rows.Concat(purchases.Rows).Select(x => x.ContractorId).OfType<int>()], ct));
            }
            file = entry.File.Build(data, _definitions.OwnFields);
        }
        var income = kpir?.Income is { OpeningSource: not null, ClosingSource: not null } full ? full : null;
        var part = new Part(file, (kpir?.Rows.Length ?? 0) + (revenue?.Length ?? 0) + (scope.Uses(JpkDataAreas.Assets) ? assets!.Length : 0) + vatRows,
            kpir?.Rows.Sum(x => x.Revenue) ?? revenue?.Sum(x => x.Amounts.Sum(v => v.Amount)) ?? assets?.Sum(x => x.UpdatedValue ?? x.InitialValue) ?? 0,
            scope.Uses(JpkDataAreas.Assets) ? assets!.Sum(x => x.YearWriteOffs) : null, income, kpir?.Rows.Count(x => x.HasNoCounterparty) ?? 0);
        remarks.AddRange(part.File.Remarks);

        JpkLedgerChange[] changes = [];
        if (corrects is not null && part.File.Document is { } document)
        {
            if (await Stored(corrects, ct) is not { } before) remarks.Add(Remind($"Nie ma treści złożonego pliku {corrects.DocumentNumber}, więc program nie pokaże różnic."));
            else if ((changes = JpkFileCompare.Changes(scope.Entry!.Definition, before, document)).Length == 0)
                remarks.Add(Block($"Dane nie różnią się od złożonego pliku {corrects.DocumentNumber} — korekta nie jest potrzebna."));
        }
        var unsent = db.Declarations.AsNoTracking().Where(x => x.FormCode == scope.Kind && x.Status == DeclarationStatus.Created && x.IsOnDemand == scope.OnDemand);
        unsent = scope.OnDemand ? unsent.Where(x => x.PeriodFrom == scope.From && x.PeriodTo == scope.To && x.CaseNumber == caseNumber) : unsent.Where(x => scope.Monthly ? x.Period == scope.Last : x.Period / 100 == scope.Year);
        var fingerprint = part.File.Document is { } ready && !remarks.Any(x => x.IsBlocking) ? JpkFileCompare.Fingerprint(ready) : null;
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

    private async Task<KpirData> Kpir(Scope scope, JpkLedgerInput input, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        var all = await db.KpirEntries.AsNoTracking().Where(x => x.Period / 100 == scope.Year).ToListAsync(ct);
        var lp = KpirOrder.Positions(all.Select(x => new KpirOrderRow(x.Id, x.Period, x.EventDate, x.LegacyNumber)));
        var entries = all.Where(x => scope.Covers(x.Period, x.EventDate)).OrderBy(x => lp[x.Id].Order).ToArray();
        var numbers = Numbers(entries.Select(x => (x.Id, lp[x.Id])), remarks);
        JpkKpirRow Row(KpirEntry x) => new(x.Id, x.DocumentId, numbers.GetValueOrDefault(x.Id), x.EventDate, x.ProofNumber, x.KsefNumber, x.CounterpartyCountryCode, x.CounterpartyTaxId, x.CounterpartyName,
            x.CounterpartyAddress, x.Description, x.SalesRevenue, x.OtherRevenue, x.PurchaseGoods, x.IncidentalCosts, x.Salaries, x.OtherExpenses, x.FreeAmount, x.ResearchDescription,
            x.ResearchAmount, x.Notes, x.FreeText);
        foreach (var x in entries) FormRemark(scope, remarks, x.Period, numbers[x.Id], x.ProofNumber, x.Id, x.DocumentId);
        if (scope.Old is not null && entries.Count(x => !string.IsNullOrWhiteSpace(x.FreeText)) is > 0 and var free)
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
            if (found is not null)
            {
                if (KpirInventoryRules.UnpricedText(found) is { } unpriced) remarks.Add(Remind(unpriced));
                return (found.Total, $"spis z {found.Date:dd.MM.yyyy}");
            }
            if (typed is { } value) return (value, "kwota wpisana w danych pliku");
            remarks.Add(Block($"Brak spisu z natury {when} ({day:dd.MM.yyyy}). Dodaj spis w księdze albo wpisz jego wartość w danych pliku — 0,00, gdy towarów i materiałów nie było."));
            return (0, null);
        }
        var (openingValue, openingSource) = Inventory(opening, input.Opening, "na początek", start);
        var (closingValue, closingSource) = Inventory(closing, input.Closing, "na koniec okresu", scope.To);
        // Dochód roku tylko z miesięcy, w których firma prowadziła księgę — wpisy z miesięcy ryczałtu do niego nie wchodzą.
        bool Kept(int period) => !scope.DependsOnTaxForm || scope.TaxFormFor(period) is not { } form || IncomeTaxForms.KeepsKpir(form);
        var year = all.Where(x => scope.UpToEnd(x.Period, x.EventDate)).ToArray();
        if (year.Where(x => !Kept(x.Period)).Select(x => x.Period).Distinct().Order().ToArray() is { Length: > 0 } skipped)
            remarks.Add(Remind($"Dochód w pliku nie obejmuje wpisów księgi z miesięcy, w których firma jej nie prowadziła ({string.Join(", ", skipped.Select(ClosedPeriodAreas.Month))}). Sprawdź te wpisy albo formę opodatkowania."));
        var counted = year.Where(x => Kept(x.Period)).Select(Row).ToArray();
        if (input.InKindWages is null && counted.Any(x => x.Salaries is not null))
            remarks.Add(Remind("Wynagrodzenia w naturze ujęte też w innych kolumnach: przyjęto 0,00. Jeżeli były, wpisz ich kwotę w danych pliku."));
        var advances = await Advances(scope.Last, ct);
        var income = KpirYearIncome.Calculate(counted, openingValue, closingValue, input.InKindWages ?? 0, openingSource, closingSource)
            with
        { Advances = advances, AdvancesPeriod = advances is null ? null : scope.Last };
        var others = inventories.Where(x => x.Date >= scope.From && x.Date <= scope.To && x.Id != opening?.Id && x.Id != closing?.Id).Select(x => (x.Date, x.Total)).ToArray();
        return new([.. entries.Select(Row)], income, others);
    }

    // Dochód z zapisanych zaliczek ostatniego miesiąca: suma części wspólników, tylko gdy zapisano je dla wszystkich.
    private async Task<decimal?> Advances(int period, CancellationToken ct)
    {
        var owners = await db.ContractorContacts.AsNoTracking().CountAsync(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct);
        var latest = (await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.Period == period).Select(x => new { x.ContactId, x.Version, x.Income }).ToListAsync(ct))
            .GroupBy(x => x.ContactId).Select(x => x.OrderByDescending(v => v.Version).First()).ToArray();
        return owners > 0 && latest.Length == owners ? latest.Sum(x => x.Income) : null;
    }

    private async Task<JpkRevenueRow[]> Revenue(Scope scope, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        var all = await db.RevenueEntries.AsNoTracking().Where(x => x.Period / 100 == scope.Year).ToListAsync(ct);
        var lp = RevenueOrder.Positions(all.Select(x => new KpirOrderRow(x.Id, x.Period, x.RevenueDate, x.LegacyNumber)));
        var entries = all.Where(x => scope.Covers(x.Period, x.RevenueDate)).OrderBy(x => lp[x.Id].Order).ToArray();
        var numbers = Numbers(entries.Select(x => (x.Id, lp[x.Id])), remarks);
        foreach (var x in entries) FormRemark(scope, remarks, x.Period, numbers[x.Id], x.ProofNumber, x.Id, x.DocumentId);
        var rows = entries.Select(x => new JpkRevenueRow(x.Id, x.DocumentId, numbers[x.Id], x.EntryDate, x.RevenueDate, x.ProofNumber, x.KsefNumber, x.CounterpartyCountryCode,
            x.CounterpartyTaxId, [.. x.Amounts.Select(a => new LumpSumAmount(a.Rate, a.Amount))], x.Notes)).ToArray();
        if (await db.PrivateRentRevenues.AnyAsync(x => x.ReceivedOn >= scope.From && x.ReceivedOn <= scope.To, ct))
            remarks.Add(Remind("Najem prywatny właścicieli nie jest częścią ewidencji firmy i do pliku nie wchodzi."));
        return rows;
    }

    private async Task<JpkAssetRow[]> Assets(Scope scope, List<JpkLedgerRemark> remarks, CancellationToken ct)
    {
        if (!scope.WholeMonths && scope.Old is null) remarks.Add(Remind("Odpisy amortyzacyjne są miesięczne — plik obejmuje odpisy całych miesięcy okresu."));
        var assets = await new AssetService(db, clock, book).ReadAll(ct);
        var ids = assets.SelectMany(x => x.Events).Select(x => x.Event.DocumentId).OfType<int>().Distinct().ToArray();
        var numbers = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.KsefNumber, ct);
        var (rows, notes) = JpkAssetRows.Build(assets, scope.From, scope.To, book, id => numbers.GetValueOrDefault(id),
            scope.Entry is not { } entry || JpkDefinitionAreas.Words(entry.Definition).Any(x => x.StartsWith("srodek.odpisy", StringComparison.Ordinal)));
        remarks.AddRange(notes);
        if (rows.Length == 0 && scope.Old is null) remarks.Add(Remind("W tym okresie ewidencja środków trwałych jest pusta — plik będzie bez wierszy."));
        return rows;
    }

    // Uwagi, które nie wstrzymują pliku: niezamknięte miesiące, dokumenty nieujęte, zaliczka za ostatni miesiąc, obowiązek i sposób przekazania.
    private async Task<List<JpkLedgerRemark>> Reminders(Scope scope, CancellationToken ct)
    {
        var remarks = new List<JpkLedgerRemark>();
        var (inKpir, inRevenue) = (scope.Uses(JpkDataAreas.Kpir), scope.Uses(JpkDataAreas.Revenue));
        var closed = await db.ClosedPeriods.AsNoTracking().CountAsync(x => x.Area == ClosedPeriodAreas.Pit && x.Period >= scope.First && x.Period <= scope.Last, ct);
        if (scope.DependsOnTaxForm && scope.Last - scope.First + 1 - closed is > 0 and var open) remarks.Add(Remind($"Niezamknięte miesiące podatku dochodowego w okresie pliku: {open}. Dane mogą się jeszcze zmienić."));
        if (!scope.WholeMonths && (inKpir || inRevenue))
            remarks.Add(Remind("Okres nie obejmuje pełnych miesięcy — w niepełnym miesiącu o wejściu wpisu do pliku decyduje jego data."));
        void Pending(int count, string where) { if (count > 0) remarks.Add(Remind($"Dokumenty z tego okresu jeszcze nieujęte w {where}: {count}.")); }
        if (inKpir) Pending((await new KpirEntryService(db, clock).Pending(scope.First, scope.Last, ct)).Length, "księdze");
        if (inRevenue && scope.Last >= RevenueRecordRules.FirstPeriod) Pending((await new RevenueEntryService(db, clock, book).Pending(scope.First, scope.Last, ct)).Length, "ewidencji przychodów");
        if (scope.OnDemand)
        {
            remarks.Add(Remind("Plik na żądanie wyślij przez bramkę MF albo przekaż na nośniku. Nie wolno wysłać go pocztą elektroniczną."));
            return remarks;
        }
        var saved = (!inKpir || await db.IncomeTaxCalculations.AnyAsync(x => x.Period == scope.Last, ct)) && (!inRevenue || await db.LumpSumCalculations.AnyAsync(x => x.Period == scope.Last, ct));
        if (!saved) remarks.Add(Remind($"Nie zapisano obliczenia podatku za {ClosedPeriodAreas.Month(scope.Last)}."));
        // Termin i obowiązek zna program tylko dla plików opisanych w ADR-088.
        if (JpkLedgerKinds.All.Contains(scope.Kind) && !scope.Monthly)
            remarks.Add(Remind($"Termin złożenia: 30 kwietnia {scope.Year + 1} r. O obowiązku decyduje rozliczanie VAT (JPK_V7M) na dzień założenia ksiąg — sprawdź, czy dotyczy firmy."));
        return remarks;
    }

    // Plik według szkicu — bez zapisu, uwagi budowy pliku razem z uwagami do danych firmy.
    public async Task<(XDocument? Document, byte[]? Content, JpkLedgerRemark[] Remarks, int Rows)> Trial(JpkLedgerRequest? request, CancellationToken ct)
    {
        var scope = await Resolve(request, ct);
        var built = await Compose(scope, request!.Input ?? new(), null, ct);
        return (built.Part.File.Document, built.Part.File.Content, [.. built.Remarks.Distinct().OrderBy(x => x.IsBlocking ? 0 : 1).Take(MaxRemarks)], built.Part.Rows);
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
        return new(scope.Kind, scope.SystemCode, scope.OnDemand, scope.From, scope.To, built.Purpose, scope.TaxForm, part.Rows, part.Total, part.YearWriteOffs, part.Income,
            part.Placeholders, scope.Old is not null, built.Input, built.Corrects?.Id, built.Corrects?.DocumentNumber, [.. built.Changes.Take(MaxChanges)], built.Changes.Length,
            built.Unsent.Length, remarks, built.Fingerprint, scope.Name, scope.Entry?.Origin, [.. scope.Areas],
            scope.Entry is { } entry ? OwnFieldValues.Used(entry.Definition, _definitions.OwnFields, OwnFieldPlaces.File) : []);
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
            request.ReplaceUnsent ? built.Unsent : [], actor, ct, caseNumber, scope.Entry);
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
