using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz tabeli „Status VAT dostawców”: dostawca okresu i ostatnie sprawdzenie (z historii albo właśnie wykonane).
public sealed class VatSupplierRow(VatSupplierItem supplier) : INotifyPropertyChanged, ITableRowValues
{
    private VerificationResponse? check = supplier.LastCheck;
    private string? progress;
    public event PropertyChangedEventHandler? PropertyChanged;

    public VatSupplierItem Supplier { get; private set; } = supplier;
    public int Id => Supplier.ContractorId;
    public VerificationResponse? Check => check;
    public bool CanCheck => Supplier.Operation is not null;

    // Postęp pojedynczego sprawdzenia albo jego błąd (np. kontrahent zmienił się w międzyczasie) — w kolumnie „Uwaga”.
    public string? Progress { get => progress; set { progress = value; Changed(); } }

    public void Apply(VerificationResponse value)
    {
        check = value;
        progress = null;
        Changed(string.Empty);
    }

    public void Replace(VatSupplierItem value)
    {
        Supplier = value;
        check = value.LastCheck;
        Changed(string.Empty);
    }

    // Czy ostatnie sprawdzenie dotyczy tego dnia stanu i dało odpowiedź rejestru (VIES nie zna dnia stanu — tylko dzisiejsze).
    public bool CheckedOn(DateOnly date) => check is { ServiceStatus: "Completed" } x &&
        (x.Operation == VatSupplierCheckViewModel.Vies ? DateOnly.FromDateTime(x.CompletedAtUtc.ToLocalTime().Date) == date : x.StateDate == date);

    public string Registry => Supplier.Operation switch
    {
        VatSupplierCheckViewModel.MfStatus => "Wykaz VAT MF",
        VatSupplierCheckViewModel.Vies => "VIES",
        _ => "—"
    };

    public string Status => check switch
    {
        null => CanCheck ? "nie sprawdzono" : "nie można sprawdzić",
        { ServiceStatus: not "Completed" } => "brak odpowiedzi",
        { Operation: VatSupplierCheckViewModel.Vies, Outcome: "Positive" } => "VAT UE ważny",
        { Operation: VatSupplierCheckViewModel.Vies } => "VAT UE nieważny",
        { Data.VatStatus: { Length: > 0 } status } => status,
        _ => "nie znaleziono w wykazie"
    };

    // Uwaga do zauważenia przed JPK: status inny niż „Czynny”, nieważny VAT UE, brak odpowiedzi, sprawdzenie na TEST.
    public string? Warning => progress ?? (check switch
    {
        null => CanCheck ? null : Supplier.Note,
        { ServiceStatus: not "Completed" } => "Rejestr nie odpowiedział — to nie jest wynik negatywny; sprawdź ponownie.",
        { Environment: not "Production" } => $"Sprawdzono w środowisku {check.Environment} — nie jest to potwierdzenie urzędowe.",
        { Operation: VatSupplierCheckViewModel.Vies, Outcome: not "Positive" } => "Numer VAT UE nieważny w VIES.",
        { Operation: VatSupplierCheckViewModel.MfStatus } x when x.Data.VatStatus != "Czynny" => "Dostawca nie jest czynnym podatnikiem VAT.",
        _ => null
    });

    public object? Cell(string column) => column switch
    {
        "Name" => Supplier.Name,
        "Code" => Supplier.Code,
        "CountryCode" => Supplier.CountryCode,
        "Number" => Supplier.CountryCode == "PL" ? Supplier.TaxId : Supplier.VatEuId ?? Supplier.TaxId,
        "Entries" => Supplier.Entries,
        "Registry" => Registry,
        "Status" => Status,
        "Warning" => Warning,
        "StateDate" => check?.StateDate,
        "CheckedAt" => check?.CompletedAtUtc,
        "Environment" => check?.Environment,
        "Message" => check?.Message ?? Supplier.Note,
        "Reference" => check?.OfficeReference,
        "Id" => Supplier.ContractorId,
        _ => null
    };

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// Uwaga właściciela 2026-12-13: „przed sporządzeniem JPK, lub w jego trakcie, chciałbym odpytać MF o status VAT wszystkich
// dostawców”. Lista dostawców okresu (sprzedawcy z wierszy rejestru zakupu) i sprawdzenie każdego zwykłym zapisem sprawdzenia
// kontrahenta (historia audit.ExternalVerifications jak w karcie). Serwer przyjmuje najwyżej 20 sprawdzeń na minutę jednego
// użytkownika (limit „registries”), więc program odpytuje co Spacing; przekroczenie limitu (429) — czeka minutę i ponawia.
// Program nie zmienia na tej podstawie ani kartoteki, ani ewidencji — wynik ocenia użytkownik.
public sealed class VatSupplierCheckViewModel(IVatowiecApiClient api, Guid companyId, Action<string> report) : INotifyPropertyChanged
{
    public const string MfStatus = "MfStatus", Vies = "Vies";
    public static TimeSpan Spacing { get; set; } = TimeSpan.FromSeconds(3.1);
    public static TimeSpan RateLimitPause { get; set; } = TimeSpan.FromSeconds(61);

    private (int From, int To)? period;
    private bool loading, checking, skipChecked = true;
    private string? progress;
    private CancellationTokenSource? cancel;
    private Func<TableSort[]> sort = () => [];
    private Func<TableFilter[]> filters = () => [];
    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<VatSupplierRow> Rows { get; } = [];
    public VatSupplierRow[] TableRows => LocalTable.Apply(Rows, TableCatalog.VatSuppliers, sort(), filters(), (row, column) => row.Cell(column));
    public VatSupplierRow? Selected { get; set; }
    public bool IsVisible => period is not null;
    public bool IsChecking => checking;
    public bool CanCheck => !checking && !loading && Rows.Any(x => x.CanCheck);
    // CalendarDatePicker wiąże DateTime? (nie DateTimeOffset?).
    public DateTime? StateDate { get; set; } = DateTime.Today;
    public bool SkipChecked { get => skipChecked; set { skipChecked = value; Changed(); } }
    public string Header => period is not { } p ? "" :
        $"Dostawcy z rejestru zakupu — {VatRegisterText.Period(p.From)}" + (p.To != p.From ? $" – {VatRegisterText.Period(p.To)}" : "");
    public string Summary
    {
        get
        {
            if (progress is not null) return progress;
            if (loading) return "Wczytywanie dostawców…";
            if (period is null) return "";
            if (Rows.Count == 0) return "Brak dostawców — w miesiącach pliku nie ma wierszy rejestru zakupu ze sprzedawcą.";
            var warnings = Rows.Count(x => x.Warning is not null);
            return $"Dostawcy: {Rows.Count}, sprawdzeni: {Rows.Count(x => x.Check is not null)}" + (warnings > 0 ? $", z uwagą: {warnings}" : "") + ".";
        }
    }

    public void UseTable(Func<TableSort[]> sortOf, Func<TableFilter[]> filtersOf) => (sort, filters) = (sortOf, filtersOf);
    public void Arrange() => Changed(nameof(TableRows));
    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(Rows, TableCatalog.VatSuppliers, column, others, search, (row, id) => row.Cell(id));

    public async Task Load(int from, int to)
    {
        if (checking) return;
        loading = true; period = (from, to); progress = null; ChangedAll();
        try
        {
            var items = await api.VatSuppliers(companyId, from, to);
            Rows.Clear();
            foreach (var item in items) Rows.Add(new VatSupplierRow(item));
        }
        finally { loading = false; ChangedAll(); }
    }

    public void Hide()
    {
        cancel?.Cancel();
        period = null; Rows.Clear(); progress = null; ChangedAll();
    }

    public void Stop() => cancel?.Cancel();

    public async Task CheckAll()
    {
        if (!CanCheck) return;
        if (StateDate is not { } chosen) { report("Wybierz dzień, na który sprawdzić status VAT (wykaz MF)."); return; }
        var date = DateOnly.FromDateTime(chosen.Date);
        if (date > DateOnly.FromDateTime(DateTime.Today)) { report("Nie sprawdzamy przyszłego stanu rejestru."); return; }
        var queue = Rows.Where(x => x.CanCheck && !(SkipChecked && x.CheckedOn(date))).ToList();
        if (queue.Count == 0) { report("Wszyscy dostawcy są już sprawdzeni na ten dzień."); return; }
        using var source = new CancellationTokenSource();
        cancel = source; checking = true; ChangedAll();
        var done = 0;
        try
        {
            foreach (var row in queue)
            {
                if (source.IsCancellationRequested) break;
                progress = $"Sprawdzanie {done + 1} z {queue.Count}: {row.Supplier.Name}… (najwyżej 20 zapytań na minutę)";
                Changed(nameof(Summary));
                row.Progress = "sprawdzanie…";
                await Check(row, date, source.Token);
                done++;
                Changed(nameof(TableRows));
                if (done < queue.Count) await Task.Delay(Spacing, source.Token);
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        finally
        {
            foreach (var row in queue.Where(x => x.Progress == "sprawdzanie…")) row.Progress = null;
            checking = false; cancel = null; progress = null;
            ChangedAll();
        }
        var warnings = queue.Count(x => x.Warning is not null);
        report(source.IsCancellationRequested
            ? $"Przerwano po {done} z {queue.Count} sprawdzeń."
            : $"Sprawdzono dostawców: {done}." + (warnings > 0 ? $" Z uwagą: {warnings} — zobacz kolumnę „Uwaga”." : " Bez uwag."));
    }

    private async Task Check(VatSupplierRow row, DateOnly date, CancellationToken ct)
    {
        var operation = Guid.NewGuid();
        var request = new VerificationRequest(operation, row.Supplier.Operation!, row.Supplier.RowVersion,
            StateDate: row.Supplier.Operation == MfStatus ? date : null);
        for (var attempt = 1; ; attempt++)
        {
            try { row.Apply(await api.Verify(companyId, row.Id, request)); return; }
            catch (ApiException error) when (error.StatusCode == 429 && attempt < 3)
            {
                row.Progress = "limit zapytań — czekam minutę…";
                await Task.Delay(RateLimitPause, ct);
            }
            catch (ApiException error) when (error.Code == "verification_stale" && attempt < 3)
            {
                // Kontrahent zmienił się po wczytaniu listy (np. ktoś poprawił kartę) — sprawdzamy jego aktualne dane.
                if (await Fresh(row) is not { } fresh) { row.Progress = error.Message; return; }
                row.Replace(fresh);
                if (fresh.Operation is null) { row.Progress = null; return; }
                request = new VerificationRequest(Guid.NewGuid(), fresh.Operation, fresh.RowVersion, StateDate: fresh.Operation == MfStatus ? date : null);
            }
            catch (ApiException error) when (error.StatusCode is not (401 or 403))
            {
                // Błąd jednego dostawcy nie przerywa pozostałych — zostaje przy wierszu.
                row.Progress = error.Message;
                return;
            }
        }
    }

    private async Task<VatSupplierItem?> Fresh(VatSupplierRow row) => period is { } p
        ? (await api.VatSuppliers(companyId, p.From, p.To)).FirstOrDefault(x => x.ContractorId == row.Id)
        : null;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
