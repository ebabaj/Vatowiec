using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// Zrzuty ekranu do README (docs/images): prawdziwy program i serwer na nowej, osobnej instalacji z wymyśloną firmą.
// Numery NIP kontrahentów mają drugą i trzecią cyfrę 0 — takich nie nadaje się nikomu. Uruchamiane jawnie: VATOWIEC_README_SCREENS=1.
[Collection("LocalSql")]
[SupportedOSPlatform("windows")]
public sealed class ReadmeScreensUiTests
{
    private const string Company = "Stolarnia Przykładowa";

    [ReadmeScreensFact]
    public Task Program_OnFictionalCompany_SavesScreensForReadme() => PersonalFullProgramTests.Isolated(async root =>
    {
        var output = Path.Combine(Path.GetDirectoryName(PersonalLocalPaths.VerificationDirectory)!, "README");
        Directory.CreateDirectory(output);
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        using var backend = new PersonalBackend(root);
        var input = PersonalSetupTests.Input("a", Company); input.UserName = "demo"; input.Nip = "1234563218";
        var created = await backend.Send(input); Assert.True(created.Success, created.Message);
        var ready = await backend.Send(new() { Operation = "serve" }); Assert.True(ready.Success, ready.Message);
        async Task<int> FillCompany()
        {
            using var api = backend.Connect(ready.ApiAddress!);
            await api.Login("demo", "a");
            var wood = await Fill(api, Assert.Single(await api.Companies()).CompanyId);
            await api.Logout();
            return wood;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    using var model = new MainViewModel(backend.Connect, apiAddressOverride: ready.ApiAddress) { UserName = "demo" };
                    var window = new MainWindow(model) { Width = 1440, Height = 860 }; lifetime.MainWindow = window;
                    try
                    {
                        window.Show(); await Settle(model);
                        await model.Login("a"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Settle(model);
                        await FirstSteps(window, model, output);
                        var seller = await Task.Run(FillCompany);
                        await Screens(window, model, output, seller);
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, output, "blad"); completion.TrySetException(ex); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(3));
        thread.Join(TimeSpan.FromSeconds(10));
        Assert.True(await backend.ShutdownAsync());
    });

    // ADR-092 §11.20: pusta firma — pulpit mówi, od czego zacząć, a przyciski prowadzą do właściwych ekranów i z powrotem.
    private static async Task FirstSteps(MainWindow window, MainViewModel model, string output)
    {
        async Task Shot(string name) { await Settle(model); Save(window, output, name); }
        async Task Press(string id)
        {
            var button = window.GetVisualDescendants().OfType<Button>().Single(x => x.IsEffectivelyVisible && AutomationProperties.GetAutomationId(x) == id);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); await Settle(model);
        }
        Assert.True(model.CompanyStart!.IsVisible); await Shot("pierwsze-kroki");
        await Press("StartOwnCompany"); Assert.True(model.IsEditing); await Shot("pierwsze-kroki-firma");
        model.CancelEditor(); await Settle(model); Assert.True(model.IsDashboard);
        await Press("StartTaxForm"); Assert.True(model.IsDataPortSettings); await Shot("pierwsze-kroki-podatek");
        model.CloseDataPortSettings(); await Settle(model); Assert.True(model.IsDashboard);
        await Press("StartKsef"); await Shot("pierwsze-kroki-ksef");
        model.CloseDataPortSettings(); await Settle(model);
        await Press("StartAddDocument"); Assert.Single(model.Documents!.Rows); await Shot("pierwsze-kroki-dokument");
        await model.Documents.Remove(); await Settle(model); Assert.Empty(model.Documents.Rows);
    }

    private static async Task Screens(MainWindow window, MainViewModel model, string output, int seller)
    {
        async Task Shot(string name) { await Settle(model); Save(window, output, name); }

        await model.OpenDocuments(); await Settle(model);
        var documents = model.Documents!;
        await documents.Period.Previous(); await Settle(model); // grudzień → listopad
        documents.Selected = documents.Rows.First(x => x.Number == "FV/2026/11/02");
        await Shot("dokumenty");
        await documents.Open(); await Shot("dokument"); documents.Close(); await Settle(model);
        await documents.Period.Next(); await Settle(model);
        await documents.AddRow(); await Settle(model); await Shot("nowy-wiersz-pusty");
        await FillRow(model, documents, seller); await Shot("nowy-wiersz");
        documents.New(); await Settle(model);
        await FillNew(model, documents, seller); await Shot("nowy-dokument");
        documents.Close(); if (model.HasUnsavedChanges) model.ConfirmDiscard(); await Settle(model);

        await model.OpenVatRegisters(); await Shot("rejestry-vat");
        await model.OpenKpir(); await Shot("ksiega");
        await model.OpenJpkVat(); await Shot("jpk");
        await model.OpenIncomeTax(); await Settle(model);
        model.IncomeTax!.Current = model.IncomeTax.Rows[10]; await Shot("zaliczki"); // listopad
        await model.OpenAssets(); await Shot("srodki-trwale");
        await model.NavigateContractors(); await Shot("kontrahenci");
    }

    // ADR-092 §11.19: dokument wpisany w komórkach nowego wiersza, bez formularza.
    private static async Task FillRow(MainViewModel model, DocumentsViewModel documents, int seller)
    {
        var id = documents.Selected!.Id;
        async Task Type(string column, string? text, string? value = null)
        {
            var row = documents.Rows.Single(x => x.Id == id);
            await documents.WriteCell(row, column, value ?? text, value is null ? null : new CellChoice(value, text!)); await Settle(model);
        }
        string Choice(string column, string label) => documents.CellEditor(documents.Rows.Single(x => x.Id == id), new(column, "", "Text", 0))!.Choices!.First(x => x.Label.StartsWith(label, StringComparison.Ordinal)).Value!;
        // Nowy wiersz jest sprzedażą (§11.23) — zakup zaczyna się od zmiany rodzaju.
        await Type(DocumentFields.Kind, "FZ", Choice(DocumentFields.Kind, "FZ"));
        await Type(DocumentFields.Number, "D/12/1239"); await Type(DocumentFields.IssueDate, "2026-12-21");
        await Type(DocumentFields.Counterparty, "Hurtownia Drewna Fikcja sp. z o.o.", seller.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Type(DocumentFields.NetTotal, "3300"); await Type(DocumentFields.VatRate, "23%", Choice(DocumentFields.VatRate, "23%"));
        await Type(DocumentFields.VatCategory, "KR", Choice(DocumentFields.VatCategory, "KR"));
        await Type(DocumentFields.VatRegister, "Zakup", Choice(DocumentFields.VatRegister, "Zakup"));
        await Type(DocumentFields.AccountingCategory, "Towary", Choice(DocumentFields.AccountingCategory, "KPIR-TOWARY"));
        var done = documents.Rows.Single(x => x.Id == id);
        Assert.Equal((3300m, 759m, 4059m, true, true), (done.NetTotal, done.VatTotal, done.TotalAmount, done.InVatRegister, done.InLedger));
    }

    private static async Task FillNew(MainViewModel model, DocumentsViewModel documents, int seller)
    {
        var editor = documents.Editor!; var choices = editor.Choices;
        editor.Kind = choices.Kinds.Single(x => x.Label == "FZ");
        editor.Number = "D/12/1240"; editor.IssueDate = new(2026, 12, 22); editor.SaleDate = new(2026, 12, 22);
        editor.Currency = choices.Currencies.Single(x => x.Code == "PLN");
        editor.HeaderMethod = choices.PaymentMethods.First(x => x.Label.Contains("rzelew", StringComparison.Ordinal)); editor.HeaderDueDate = new(2027, 1, 5);
        editor.Description = "Drewno na stoliki";
        editor.SetCounterparty(seller, "Hurtownia Drewna Fikcja sp. z o.o.");
        if (editor.Lines.Count < 2) editor.AddLine();
        foreach (var (line, name, net) in new[] { (editor.Lines[0], "Deska dębowa 40 mm", "3300,00"), (editor.Lines[1], "Olej do drewna", "420,00") })
        {
            line.Name = name; line.VatCategory = choices.VatCategories.Single(x => x.Label.StartsWith("KR", StringComparison.Ordinal));
            line.VatRate = choices.VatRates.Single(x => x.Label == "23%"); line.NetAmount = net; // VAT i brutto liczy program
            line.AccountingCategory = choices.AccountingCategories.Single(x => x.Label.StartsWith("KPIR-TOWARY", StringComparison.Ordinal));
        }
        editor.EntryRegister = editor.EntryRegisters.Single(x => x.Id == 2);
        await Settle(model);
    }

    // --- Dane przykładowe ---------------------------------------------------------------------------------------------

    private static async Task<int> Fill(IVatowiecApiClient api, Guid company)
    {
        var own = await api.Contractor(company, 0);
        var forms = await api.ContractorDictionary(company, ContractorDictionaries.LegalForms);
        await api.SaveContractor(company, new(0, "MY", own.Name, "PL", true, own.RowVersion, TaxId: own.TaxId,
            LegalFormId: forms.First(x => x.Name.StartsWith("Osoba fizyczna", StringComparison.Ordinal)).Id), false);
        await Address(api, company, 0, "Przykładowa", "7", "00-001", "Przykładowo");
        var positions = await api.ContractorDictionary(company, ContractorDictionaries.ContactPositions);
        await api.SaveDetail(company, 0, "contacts", new(0, new()
        {
            Name = "Wzorcowa",
            FirstName = "Hanna",
            BirthDate = new(1985, 5, 17),
            PositionId = positions.First(x => x.Name == "Właściciel").Id,
            TaxOfficeCode = "1210",
            OwnerTerms = [new(202601, 1, 1)]
        }, OperationId: Guid.NewGuid()), true);
        await api.SaveDetail(company, 0, "contacts", new(0, new()
        { Name = "Biuro", Email = "biuro@example.com", Phone = "+48221234567", PositionId = positions.First(x => x.Name == "Dla JPK").Id }, OperationId: Guid.NewGuid()), true);
        var tax = await api.TaxSettings(company);
        await api.SaveTaxSettings(company, new("1210", "1210", JpkVatForms.Monthly, tax.RowVersion));
        await api.SaveTaxYear(company, 2026, 1, new(IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, VatStatuses.Active, null));

        async Task<int> Contractor(string code, string name, string tail, string street, string no, string zip, string city)
        {
            var saved = await api.SaveContractor(company, new(0, code, name, "PL", true, OperationId: Guid.NewGuid(), TaxId: Nip(tail)), true);
            await Address(api, company, saved.Id, street, no, zip, city);
            return saved.Id;
        }
        var cafe = await Contractor("KAWIARNIA", "Kawiarnia Pod Przykładem", "10011122", "Zmyślona", "3", "00-002", "Przykładowo");
        var school = await Contractor("SZKOŁA", "Szkoła Modelowa", "20022233", "Szkolna", "12", "00-003", "Wzorcowo");
        var hotel = await Contractor("HOTEL", "Hotel Wymyślony sp. z o.o.", "30033344", "Bajkowa", "21", "00-004", "Fikcyjna Góra");
        var office = await Contractor("BIURO", "Biuro Testowe s.c.", "40044455", "Próbna", "5", "00-005", "Wzorcowo");
        var wood = await Contractor("DREWNO", "Hurtownia Drewna Fikcja sp. z o.o.", "50055566", "Tartaczna", "88", "00-006", "Fikcyjna Góra");
        var fuel = await Contractor("PALIWO", "Stacja Paliw Na Niby", "60066677", "Szosa Zmyślona", "1", "00-007", "Przykładowo");
        var power = await Contractor("PRĄD", "Energia Demo S.A.", "70077788", "Prądowa", "10", "00-008", "Wzorcowo");
        var phone = await Contractor("TELEFON", "Telefonia Próbna S.A.", "80088899", "Sygnałowa", "4", "00-009", "Przykładowo");
        var tools = await Contractor("NARZĘDZIA", "Narzędzia i Maszyny Wzór", "90099900", "Warsztatowa", "17", "00-010", "Fikcyjna Góra");

        var lookups = await api.DocumentLookups(company);
        int Kind(string symbol) => lookups.Kinds.Single(x => x.Symbol == symbol).Id;
        int Role(string code) => lookups.PartyRoles.Single(x => x.Code == code).Id;
        int Category(string code) => lookups.AccountingCategories.Single(x => x.Code == code).Id;
        var domestic = lookups.VatCategories.Single(x => x.Code == "KR").Id;
        var transfer = lookups.PaymentMethods.First(x => x.FaPaymentForm == 6).Code;

        // Rejestry startowe: 1 Sprzedaż, 2 Zakup, 3 Samochód (50%).
        async Task Document(bool sale, DateOnly date, string number, int contractor, string description, string category, int register,
            params (string Name, decimal Quantity, decimal Price, string Rate)[] items)
        {
            DocumentLineData[] lines = [.. items.Select((x, i) =>
            {
                var rate = lookups.VatRates.Single(r => r.Code == x.Rate); var net = Math.Round(x.Quantity * x.Price, 2);
                var vat = Math.Round(net * (rate.Rate ?? 0) / 100, 2, MidpointRounding.AwayFromZero);
                return new DocumentLineData(i + 1, Name: x.Name, Unit: "szt.", Quantity: x.Quantity, UnitPriceNet: x.Price, VatCategoryId: domestic, VatRateId: rate.Id,
                    AccountingCategoryId: Category(category), NetAmount: net, VatAmount: vat, GrossAmount: net + vat);
            })];
            DocumentVatSummaryData[] summary = [.. lines.GroupBy(x => x.VatRateId).Select(x => new DocumentVatSummaryData(domestic, x.Key, x.Sum(l => l.NetAmount), x.Sum(l => l.VatAmount)))];
            var data = new DocumentData(
                new(Kind(sale ? "FS" : "FZ"), CurrencyCode: "PLN", IssueDate: date, Number: number, SaleDate: date, ReceivedDate: sale ? null : date,
                    TotalAmount: lines.Sum(x => x.GrossAmount), Description: description),
                lines, summary, [new(Role(sale ? "Buyer" : "Seller"), contractor), new(Role(sale ? "Seller" : "Buyer"), 0)],
                Payments: [new("DUE", date.AddDays(14), PaymentMethodCode: transfer)]);
            await api.SaveDocument(company, null, new(data, OperationId: Guid.NewGuid(), Entry: new(register)));
        }
        foreach (var (month, factor) in new[] { (10, 0.8m), (11, 1m), (12, 0.6m) })
        {
            DateOnly Day(int day) => new(2026, month, day);
            await Document(true, Day(3), $"FV/2026/{month}/01", cafe, "Stoliki do kawiarni", "KPIR-SPRZEDAZ", 1, ("Stolik kawiarniany dębowy", 8 * factor * 5, 145m, "23"), ("Montaż na miejscu", 1, 600m, "23"));
            await Document(true, Day(6), $"FV/2026/{month}/02", hotel, "Meble do pokoi hotelowych", "KPIR-SPRZEDAZ", 1, ("Łóżko sosnowe 160 × 200", 10 * factor, 1250m, "23"), ("Szafka nocna", 20 * factor, 240m, "23"), ("Transport i wniesienie", 1, 850m, "23"));
            await Document(true, Day(13), $"FV/2026/{month}/03", school, "Regały do biblioteki", "KPIR-SPRZEDAZ", 1, ("Regał biblioteczny", 5, 980m * factor, "23"));
            await Document(true, Day(17), $"FV/2026/{month}/04", office, "Biurka na wymiar", "KPIR-SPRZEDAZ", 1, ("Biurko na wymiar", 4, 1100m * factor, "23"), ("Projekt zabudowy", 1, 700m, "23"));
            await Document(false, Day(4), $"D/{month}/1187", wood, "Drewno dębowe i sosnowe", "KPIR-TOWARY", 2, ("Deska dębowa 40 mm", 30 * factor, 165m, "23"), ("Listwa sosnowa", 100 * factor, 12.40m, "23"));
            await Document(false, Day(9), $"PAL/{month}/0457", fuel, "Paliwo do samochodu dostawczego", "KPIR-WYDATKI", 3, ("Olej napędowy", 60, 5.20m, "23"));
            await Document(false, Day(12), $"E/2026/{month}/33120", power, "Prąd w warsztacie", "KPIR-WYDATKI", 2, ("Energia elektryczna", 1, 742.50m * factor, "23"));
            await Document(false, Day(15), $"T/2026/{month}/909", phone, "Telefon i internet", "KPIR-WYDATKI", 2, ("Abonament firmowy", 1, 119m, "23"));
            await Document(false, Day(19), $"NM/{month}/250", tools, "Tarcze i wiertła", "KPIR-WYDATKI", 2, ("Tarcza do piły", 3, 189m, "23"), ("Komplet wierteł", 2, 96.50m, "23"));
        }

        async Task Asset(string number, string name, string symbol, decimal value, decimal rate, DateOnly date, string place) =>
            await api.SaveAsset(company, null, new(new(number, name, AssetStatuses.FixedAsset, symbol, null, date, date, date, AssetAcquisitions.Invoice, DocumentNumber: "NM/" + number, Place: place,
                IsNew: true, Items: [new("Cena zakupu", value)], Terms: [new(TablePeriods.Of(date.AddMonths(1)), DepreciationMethods.Linear, rate)]), OperationId: Guid.NewGuid(), AcceptWarnings: true));
        await Asset("ŚT/1", "Piła formatowa", "415", 18900m, 14m, new(2026, 2, 10), "Warsztat");
        await Asset("ŚT/2", "Samochód dostawczy", "741", 64000m, 20m, new(2026, 3, 18), "Warsztat");
        await Asset("ŚT/3", "Zestaw komputerowy do projektów", "487", 11200m, 30m, new(2026, 6, 8), "Biuro");
        return wood;
    }

    private static Task Address(IVatowiecApiClient api, Guid company, int contractor, string street, string no, string zip, string city) =>
        api.SaveDetail(company, contractor, "addresses", new(0, new()
        { AddressTypeId = 1, Street = street, BuildingNo = no, PostalCode = zip, City = city, CountryCode = "PL", IsDefault = true }, OperationId: Guid.NewGuid()), true);

    // „x00…” i poprawna cyfra kontrolna; przy reszcie 10 zmienia się przedostatnia cyfra.
    private static string Nip(string eight)
    {
        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        for (var last = 0; last < 10; last++)
        {
            var nine = eight + last; var sum = nine.Select((c, i) => (c - '0') * weights[i]).Sum() % 11;
            if (sum < 10) return nine + sum;
        }
        throw new InvalidOperationException();
    }

    private static async Task Settle(MainViewModel model)
    {
        await Task.Delay(400);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (model.IsBusy) { if (DateTime.UtcNow > deadline) throw new TimeoutException("Ekran się nie wczytał."); await Task.Delay(50); }
        await Task.Delay(500);
    }

    private static void Save(Window window, string output, string name)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

public sealed class ReadmeScreensFactAttribute : FactAttribute
{
    public ReadmeScreensFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("VATOWIEC_README_SCREENS") != "1")
            Skip = "Zrzuty do README: wymaga Windows, LocalDB 17 i VATOWIEC_README_SCREENS=1; tworzy wyłącznie nową, osobną instalację.";
    }
}
