using System.Text;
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

// ADR-079 (etap 4.1–4.2): trzy ekrany pilotażowe — Kontrahenci, Dokumenty, Kursy NBP — w prawdziwym oknie Avalonia.
// Sprawdza wspólny szablon (jedna kolumna operacji po prawej, przyciski równej szerokości, „Zamknij” ostatni, powiększenie
// w pasku stanu, komunikat pod tabelą) przy 1280×720, 1440×900 i 1920×1080, kilku powiększeniach tabel i skalach ekranu,
// okno kolumn (kilka zmian bez zamykania, odtworzenie po ponownym uruchomieniu) oraz edycję komórek z klawiatury
// (natywne naciśnięcia klawiszy). Zrzuty: %LOCALAPPDATA%\Vatowiec\Verification\Etap-4. Wyłącznie dane fikcyjne.
[Collection("LocalSql")]
public sealed class PilotScreensUiTests
{
    private const byte F2 = 0x71, Enter = 0x0D, Tab = 0x09, Escape = 0x1B, Space = 0x20, LetterZ = 0x5A;

    // Rozdzielczość w pikselach, powiększenie tabel (%) i skala ekranu (okno ma rozmiar logiczny piksele/skala,
    // zrzut renderuje się z DPI 96×skala — tak wygląda okno na monitorze o tej rozdzielczości i skali Windows).
    private static readonly (int Width, int Height, int Zoom, double Scale)[] Variants =
    [
        (1280, 720, 100, 1), (1440, 900, 100, 1), (1920, 1080, 100, 1),
        (1280, 720, 125, 1), (1920, 1080, 80, 1), (1440, 900, 100, 1.25), (1920, 1080, 100, 1.5)
    ];

    [RealSecurityUiFact]
    public async Task Pilots_SharedScreenTemplate_ColumnWindow_AndKeyboardCellEditing()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "Etap-4");
                    Directory.CreateDirectory(output);
                    var log = new StringBuilder();
                    var api = Fixture();
                    var preferences = new MemoryLoginPreferencesStore();
                    var model = new MainViewModel(_ => api, preferencesStore: preferences) { UserName = "fixture" };
                    var window = Open(model, lifetime);
                    try
                    {
                        await Start(window, model);
                        log.AppendLine($"Skala systemu Windows podczas testu: {window.RenderScaling:0.##}");
                        await Layouts(window, model, output, log);
                        await DocumentToolbar(window, model, api, output);
                        await DocumentCells(window, model, api);
                        await DocumentDetails(window, model, api, output);
                        await LinkedDetails(window, model, api, output);
                        await DocumentLinks(window, model, api, output);
                        await FormUnderList(window, model, api, output);
                        await ContractorCells(window, model, api, output);
                        await RatesReadOnly(window, model);
                        await ColumnWindow(window, model, api, output);
                        // Ponowne uruchomienie programu: nowy model i okno, ten sam serwer (widoki tabel) i te same
                        // ustawienia lokalne (powiększenie) — układ wraca.
                        model.TableZoom = 115;
                        window.Close(); model.Dispose();
                        model = new MainViewModel(_ => api, preferencesStore: preferences) { UserName = "fixture" };
                        window = Open(model, lifetime);
                        await Start(window, model);
                        await Restored(window, model, output);
                        File.WriteAllText(Path.Combine(output, "pilot-screens.txt"), log.ToString());
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, Path.Combine(output, "pilot-failure.png"), 1); completion.TrySetException(ex); }
                    finally { window.Close(); model.Dispose(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        })
        { IsBackground = true, Name = "Network pilot screens" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(240)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private static WorkspaceTestApi Fixture()
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments", "ManageCurrencies"],
            VatState = new([], []),
            LegalForms = [new(1, "OF", "Osoba fizyczna", true, "AAAAAAAAAAE="), new(2, null, "Sp. z o.o.", true, "AAAAAAAAAAE=")],
            DocumentList =
            [
                new(7, 1, "FS", "Sale", "FV 1/2026", "S/1", new(2026, 11, 2), null, "PLN", 123m, null, "Usługa", 1, "Dane fikcyjne", "AAAAAAAAAAE="),
                new(8, 1, "FS", "Sale", "FV 2/2026", "S/2", new(2026, 11, 3), null, "PLN", 246m, "5555555555-20261103-0123456789AB-01", "Z KSeF", 1, "Dane fikcyjne", "AAAAAAAAAAE=")
            ]
        };
        api.OpenedDocument = Document("FV 1/2026");
        api.PendingSearch = Task.FromResult(new[]
        {
            new ContractorResponse(1, WorkspaceTestApi.A, "FIXTURE", "Dane fikcyjne", "PL", RowVersion: "AAAAAAAAAAE="),
            new ContractorResponse(2, WorkspaceTestApi.A, "INNY", "Inny fikcyjny kontrahent", "DE", RowVersion: "AAAAAAAAAAE=")
        });
        api.FieldWrite = r => new(new ContractorResponse(1, WorkspaceTestApi.A, "FIXTURE", "Dane fikcyjne", "PL", RowVersion: "AAAAAAAAAAI=")
        { IsActive = r.Field != "IsActive" || r.Value == "true", LegalFormName = r.Field == "LegalForm" ? r.Value : null }, null);
        return api;
    }

    private static DocumentResponse Document(string number) => new(7, WorkspaceTestApi.A,
        new DocumentData(new DocumentHeaderData(1, Number: number, IssueDate: new(2026, 11, 2), Description: "Usługa", InternalNumber: "S/1"),
            Lines: [new(1, Name: "Usługa", NetAmount: 100m)], Parties: [new(2, 1)]),
        "S/1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=");

    private static Window Open(MainViewModel model, IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var window = new MainWindow(model) { Width = 1280, Height = 720 };
        lifetime.MainWindow = window;
        return window;
    }

    private static async Task Start(Window window, MainViewModel model)
    {
        // Monitor 1920×1080 nie zmieści okna z ramką i paskiem tytułu o obszarze roboczym 1920×1080 — do zrzutów okno
        // jest bez ramki w lewym górnym rogu, więc obszar roboczy ma dokładnie zadany rozmiar.
        window.WindowDecorations = Avalonia.Controls.WindowDecorations.None; window.Position = new PixelPoint(0, 0);
        window.Show(); window.Activate(); window.Topmost = true; await Task.Delay(200);
        // Okno programu ogranicza się do obszaru roboczego ekranu; zrzuty w większych rozdzielczościach wymagają zdjęcia limitu.
        window.MaxWidth = double.PositiveInfinity; window.MaxHeight = double.PositiveInfinity;
        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
    }

    private static async Task Resize(Window window, double width, double height)
    {
        window.Width = width; window.Height = height;
        try { await Until(() => Math.Abs(window.Bounds.Width - width) < 2 && Math.Abs(window.Bounds.Height - height) < 2); }
        catch (TimeoutException) { throw new TimeoutException($"Okno nie przyjęło rozmiaru {width}×{height}: ma {window.Bounds.Width}×{window.Bounds.Height}."); }
        await Task.Delay(120);
    }

    // --- Wspólny szablon ekranu -------------------------------------------------------------------------------------

    private static async Task Layouts(Window window, MainViewModel model, string output, StringBuilder log)
    {
        foreach (var (width, height, zoom, scale) in Variants)
        {
            await Resize(window, width / scale, height / scale);
            model.TableZoom = zoom;
            var tag = $"{width}x{height}-zoom{zoom}-scale{scale * 100:0}";
            await model.NavigateContractors(); await Task.Delay(150);
            log.AppendLine($"{tag} kontrahenci: " + CheckScreen(window, model, "Contractors", "Kontrahenci:"));
            Save(window, Path.Combine(output, $"contractors-{tag}.png"), scale);
            await model.OpenDocuments(); await Task.Delay(200);
            log.AppendLine($"{tag} dokumenty: " + CheckScreen(window, model, "DocumentRows", "Dokumenty:"));
            Save(window, Path.Combine(output, $"documents-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenCurrencies(); await Task.Delay(200);
            log.AppendLine($"{tag} kursy NBP: " + CheckScreen(window, model, "RateList", "Kursy:"));
            Save(window, Path.Combine(output, $"rates-{tag}.png"), scale);
            model.CloseCurrencies(); await Task.Delay(100);
            // ADR-079 §10: pozostałe ekrany z tabelą na szablonie ekranu Dokumenty.
            await model.OpenKsef(); await Task.Delay(200);
            log.AppendLine($"{tag} faktury z KSeF: " + CheckScreen(window, model, "KsefRows", "Faktury:"));
            Save(window, Path.Combine(output, $"ksef-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenVatImport(); await Task.Delay(200);
            log.AppendLine($"{tag} import JPK: " + CheckScreen(window, model, "VatImports", "Importy:"));
            Save(window, Path.Combine(output, $"vat-import-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenDocumentDictionaries(); await Task.Delay(200);
            log.AppendLine($"{tag} słowniki: " + CheckScreen(window, model, "DictionaryRows", "Wpisy:"));
            Save(window, Path.Combine(output, $"dictionaries-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenVatRegisters(); await Task.Delay(200);
            log.AppendLine($"{tag} rejestry VAT: " + CheckScreen(window, model, "VatRegisterRows", "Wiersze ewidencji:"));
            Save(window, Path.Combine(output, $"vat-registers-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenDeclarations(); await Task.Delay(200);
            log.AppendLine($"{tag} deklaracje: " + CheckScreen(window, model, "Declarations", "Deklaracje:"));
            Save(window, Path.Combine(output, $"declarations-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
        }
        model.TableZoom = 100;
        await Resize(window, 1440, 900);
    }

    private static string CheckScreen(Window window, MainViewModel model, string listId, string countPrefix)
    {
        // Jedna widoczna kolumna operacji (te same przyciski nie mogą występować dwa razy).
        var column = Assert.Single(window.GetVisualDescendants().OfType<OperationColumn>(), x => x.IsEffectivelyVisible);
        var buttons = column.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("operation") && b.IsEffectivelyVisible).ToArray();
        Assert.True(buttons.Length >= 2, $"{listId}: za mało przycisków operacji");
        Assert.All(buttons, b => Assert.Equal(WorkScreenMetrics.OperationColumnWidth, b.Bounds.Width, 1));
        Assert.Equal(buttons.Length, buttons.Select(b => AutomationProperties.GetAutomationId(b)).Distinct().Count());
        Assert.True(buttons[^1].DataContext is WorkspaceOperation { IsClose: true }, $"{listId}: „Zamknij” nie jest ostatni");
        Assert.All(buttons[..^1], b => Assert.False(b.DataContext is WorkspaceOperation { IsClose: true }));
        // Kolumna operacji jest po prawej i mieści się w oknie (nic nie wychodzi poza krawędź ani na tabelę).
        var table = TableUi.Table(window, listId);
        var tableRight = table.TranslatePoint(new Point(table.Bounds.Width, 0), window)!.Value.X;
        var columnLeft = column.TranslatePoint(default, window)!.Value.X;
        Assert.True(columnLeft >= tableRight, $"{listId}: kolumna operacji nachodzi na tabelę ({columnLeft} < {tableRight})");
        foreach (var button in buttons)
        {
            var corner = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
            Assert.True(corner.X <= window.Bounds.Width + 0.5 && corner.Y <= window.Bounds.Height + 0.5,
                $"{listId}: przycisk {AutomationProperties.GetAutomationId(button)} poza oknem ({corner})");
        }
        // Powiększenie tabel w pasku stanu, jedno dla programu.
        var zoom = Find<TableZoomBar>(window, "StatusZoom");
        Assert.True(zoom.IsEffectivelyVisible); Assert.Equal(model.TableZoom, zoom.Zoom);
        Assert.Equal(model.TableZoom, table.Zoom, 3);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TableZoomBar>(), x => x != zoom && x.IsEffectivelyVisible);
        // ADR-079 §9–§10: liczba wierszy jest na pasku stanu okna (wszystkie ekrany) — pod tabelą tylko „brak wyników” i stany.
        var count = Find<TextBlock>(window, "StatusCount");
        Assert.True(count.IsEffectivelyVisible, $"{listId}: brak liczby wierszy na pasku stanu");
        Assert.StartsWith(countPrefix, count.Text);
        return string.Join(" | ", buttons.Select(b => ((WorkspaceOperation)b.DataContext!).Label)) + $" — pasek stanu „{count.Text}”";
    }

    // --- Pasek filtrów Dokumentów: jedna linia, filtry od razu, zakres z dwóch kalendarzy ---------------------------------

    private static async Task DocumentToolbar(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        await Resize(window, 1280, 720);
        await model.OpenDocuments(); await Task.Delay(200);
        // Uwaga właściciela 2026-12-12: pasek filtrów w jednej linii (przy 1280×720).
        static double Middle(Window w, Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), w)!.Value.Y;
        var search = Find<TextBox>(window, "DocumentSearch");
        var line = Middle(window, search);
        foreach (var id in new[] { "DocumentDirection", "DocumentKindFilter", "DocumentPeriodKind" })
            Assert.Equal(line, Middle(window, Find<ComboBox>(window, id)), 3.0);
        // ADR-092 §3.4: okres wybiera się zakładkami miesięcy pod listą, w jednej linii także przy 1280×720.
        var bar = window.GetVisualDescendants().OfType<MonthTabs>().Single(x => x.IsEffectivelyVisible);
        Assert.Equal("Zakres…", Find<Button>(window, "DocumentPeriodFrom").Content);
        Assert.All(bar.Months, x => Assert.Equal(Middle(window, bar.Months[0]), Middle(window, x), 1.0));
        var end = Find<Button>(window, "DocumentPeriodFrom");
        Assert.True(end.TranslatePoint(new Point(end.Bounds.Width, 0), window)!.Value.X <= bar.TranslatePoint(new Point(bar.Bounds.Width, 0), window)!.Value.X + 1);
        Assert.True(Middle(window, end) > line);
        // Kierunek zawęża listę od razu, bez osobnego „Szukaj”.
        var searches = api.DocumentSearches.Count;
        Find<ComboBox>(window, "DocumentDirection").SelectedItem = DocumentsViewModel.Directions.Single(x => x.Code == "Purchase");
        await Until(() => api.DocumentSearches.Count == searches + 1 && !model.IsBusy);
        Assert.Equal("Purchase", api.DocumentSearches[^1].Direction);
        // Liczba dokumentów — na pasku stanu okna (pasujące z wszystkich w okresie), nie pod tabelą.
        api.DocumentCount = new TableCountResponse(1, 5);
        Find<ComboBox>(window, "DocumentDirection").SelectedItem = DocumentsViewModel.Directions[0];
        await Until(() => api.DocumentSearches.Count == searches + 2 && !model.IsBusy);
        await Until(() => Find<TextBlock>(window, "StatusCount").Text == "Dokumenty: 1 z 5");
        Assert.True(Find<TextBlock>(window, "StatusCount").IsEffectivelyVisible);
        Assert.Equal("", Find<TextBlock>(window, "DocumentStatus").Text);
        api.DocumentCount = null;
        // Zakres: kliknięcie okresu otwiera dwa kalendarze miesięcy; wybór od–do i „Zastosuj”.
        Click(window, "DocumentPeriodFrom");
        await Until(() => bar.RangePicker.IsEffectivelyVisible && TopLevel.GetTopLevel(bar.RangePicker) is not null);
        await Task.Delay(150);
        Control Picker(string id) => bar.RangePicker.GetVisualDescendants().OfType<Control>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        var year = model.Documents!.Period.From / 100;
        Picker("DocumentPeriodStart01").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Picker("DocumentPeriodEnd03").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        var popup = TopLevel.GetTopLevel(bar.RangePicker)!;
        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)popup.Bounds.Width, (int)popup.Bounds.Height)))
        { bitmap.Render(popup); bitmap.Save(Path.Combine(output, "documents-period-range-picker.png"), PngBitmapEncoderOptions.Default); }
        Picker("DocumentPeriodApply").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => api.DocumentSearches[^1].Period is { } p && p.From == year * 100 + 1 && p.To == year * 100 + 3 && !model.IsBusy);
        Assert.Equal($"01–03.{year}", model.Documents.Period.ShortLabel);
        Assert.Equal($"Zakres: 01–03.{year}", Find<Button>(window, "DocumentPeriodFrom").Content);
        Assert.Equal(3, bar.Months.Count(x => x.Classes.Contains("selected")));
        await Task.Delay(150);
        Save(window, Path.Combine(output, "documents-toolbar-1280x720.png"), 1);
        await model.Documents.Period.SetRange(model.Documents.Period.From, model.Documents.Period.From);
        model.CloseDocumentArea(); await Task.Delay(100);
        await Resize(window, 1440, 900);
    }

    // --- Edycja komórek: Dokumenty -----------------------------------------------------------------------------------

    private static async Task DocumentCells(Window window, MainViewModel model, WorkspaceTestApi api)
    {
        await model.OpenDocuments(); await Task.Delay(200);
        var documents = model.Documents!;
        var table = TableUi.Table(window, "DocumentRows");
        TableCells Row(int index) => Cells(window, "DocumentRows", index);
        string StateOf(string column) => documents.CellStates.TryGetValue(DocumentCellWriter.Key(documents.Rows[0], column), out var s) ? s.Kind : "";

        // Pierwszy wpisany znak zaczyna edycję aktywnej komórki (zastępuje wartość); Enter zapisuje przez API.
        await SelectRow(window, "DocumentRows", 0, table, "Description");
        await TableUi.Press(LetterZ);
        await Until(() => Row(0).Editor is TextBox { IsFocused: true });
        var editor = (TextBox)Row(0).Editor!;
        Assert.Equal("z", editor.Text, ignoreCase: true);
        editor.Text = "zmieniony opis";
        await TableUi.Press(Enter);
        await Until(() => api.DocumentPatches.Count == 1 && documents.Rows[0].Description == "zmieniony opis");
        // ADR-092 §4.1: wysyłane jest tylko zmienione pole, razem z wartością widzianą przez użytkownika.
        Assert.Equal(new DocumentFieldChange(DocumentFields.Description, "zmieniony opis", "Usługa"), Assert.Single(api.DocumentPatches[0].Changes));
        Assert.Empty(api.SavedDocuments);

        // F2 na numerze, Tab bez zmiany — brak zapisu i przejście do następnej edytowalnej komórki (data, pomija nr ewid.).
        await SelectRow(window, "DocumentRows", 0, table, "Number");
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is TextBox { IsFocused: true });
        await TableUi.Press(Tab);
        // ADR-092 §3.5: następna komórka jest zaznaczona, a nie otwarta do edycji.
        await Until(() => table.CurrentColumn == "IssueDate" && Row(0).Editor == null);
        Assert.Single(api.DocumentPatches);
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is DockPanel);
        // Zła data: Enter nie zapisuje, edytor zostaje z czerwoną ramką; Esc anuluje.
        var date = Row(0).Editor!.GetVisualDescendants().OfType<TextBox>().Single();
        await Until(() => date.IsFocused);
        date.Text = "32.13.2026";
        await TableUi.Press(Enter);
        Assert.Contains("tableCellInvalid", date.Classes);
        Assert.Single(api.DocumentPatches);
        await TableUi.Press(Escape);
        await Until(() => Row(0).Editor == null);
        Assert.Equal(new DateOnly(2026, 11, 2), documents.Rows[0].IssueDate);
        // Poprawna data w skróconym zapisie — zapis tylko tego pola.
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is DockPanel);
        date = Row(0).Editor!.GetVisualDescendants().OfType<TextBox>().Single();
        await Until(() => date.IsFocused);
        date.Text = "5.11.2026";
        await TableUi.Press(Enter);
        await Until(() => api.DocumentPatches.Count == 2 && documents.Rows[0].IssueDate == new DateOnly(2026, 11, 5));
        Assert.Equal((DocumentFields.IssueDate, "2026-11-05"), (api.DocumentPatches[1].Changes[0].Field, api.DocumentPatches[1].Changes[0].Value));

        // Konflikt: ktoś inny zmienił numer — nic nie nadpisujemy, komórka pokazuje konflikt i zostaje po odświeżeniu.
        api.OpenedDocument = Document("FV 1/2026 (zmieniony przez inną osobę)");
        await SelectRow(window, "DocumentRows", 0, table, "Number");
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is TextBox { IsFocused: true });
        ((TextBox)Row(0).Editor!).Text = "FV 1/2026/B";
        await TableUi.Press(Enter);
        await Until(() => StateOf("Number") == "Conflict");
        Assert.Equal(2, api.DocumentPatches.Count);
        await documents.Search(); await Task.Delay(150);
        Assert.Equal("Conflict", StateOf("Number"));
        Assert.Contains(Row(0).GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("tableCellConflict"));
        api.OpenedDocument = Document("FV 1/2026");

        // Faktura z numerem KSeF: numer jest chroniony — F2 nie otwiera edytora, komunikat wyjaśnia dlaczego.
        await SelectRow(window, "DocumentRows", 1, table, "Number");
        await TableUi.Press(F2);
        await Task.Delay(150);
        Assert.Null(Cells(window, "DocumentRows", 1).Editor);
        Assert.Equal(DocumentCellWriter.KsefLockMessage, model.Message);
        // Wartość odrzucona (konflikt) nie znika po cichu: zamknięcie ekranu pyta o porzucenie.
        model.CloseDocumentArea(); await Until(() => model.DiscardPrompt);
        Click(window, "DiscardChanges"); await Until(() => !model.DiscardPrompt && !model.IsDocumentsScreen);
    }

    // --- ADR-092: lista i szczegóły — uzupełnienie dokumentu samą klawiaturą, bez formularza ---------------------------------

    private static async Task DocumentDetails(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        api.OpenedDocument = Document("FV 1/2026") with
        {
            Data = new DocumentData(new DocumentHeaderData(1, Number: "FV 1/2026", IssueDate: new(2026, 11, 2), CurrencyCode: "PLN"),
                Lines: [new(1, Name: "Usługa przykładowa", Quantity: 1, NetAmount: 100m, VatAmount: 23m, VatRateId: 1), new(2, Name: "Druga usługa", Quantity: 2, NetAmount: 50m, VatAmount: 11.5m, VatRateId: 1)],
                Parties: [new(2, 1)], VatSummaries: [new(1, 1, 150m, 34.5m)]),
            LineIds = [71, 72]
        };
        var month = DateOnly.FromDateTime(DateTime.Today);
        api.MonthCounts = [new(month.Year * 100 + 1, 12, 3), new(month.Year * 100 + month.Month, 2, 1)];
        await Resize(window, 1440, 900);
        await model.OpenDocuments(); await Task.Delay(200);
        var documents = model.Documents!;
        var patches = api.DocumentPatches.Count;
        var list = TableUi.Table(window, "DocumentRows");
        await SelectRow(window, "DocumentRows", 0, list, "Description");
        await Until(() => documents.Details.Lines.Count == 3);
        await documents.MonthCounting; await Task.Delay(150);
        Assert.Contains(window.GetVisualDescendants().OfType<MonthTabs>().Single(x => x.IsEffectivelyVisible).Months, x => AutomationProperties.GetName(x)?.Contains(": 3", StringComparison.Ordinal) == true);
        // Szczegóły nie zabierają kursora z listy.
        Assert.False(TableUi.Table(window, "DocumentDetailLines").IsKeyboardFocusWithin);

        var lines = TableUi.Table(window, "DocumentDetailLines");
        TableCells Line(int index) => Cells(window, "DocumentDetailLines", index);
        await SelectRow(window, "DocumentDetailLines", 0, lines, "Name");
        await TableUi.Press(F2);
        await Until(() => Line(0).Editor is TextBox { IsFocused: true });
        ((TextBox)Line(0).Editor!).Text = "Usługa poprawiona";
        await TableUi.Press(Enter);
        await Until(() => api.DocumentPatches.Count == patches + 1);
        // Enter przechodzi w dół; ostatni, pusty wiersz dopisuje pozycję.
        await Until(() => ReferenceEquals(documents.Details.SelectedLine, documents.Details.Lines[1]) && Line(0).Editor == null);
        await TableUi.Press(Enter);
        await Until(() => ReferenceEquals(documents.Details.SelectedLine, documents.Details.Lines[2]));
        await TableUi.Press(LetterZ);
        await Until(() => Line(2).Editor is TextBox { IsFocused: true });
        ((TextBox)Line(2).Editor!).Text = "Trzecia usługa";
        await TableUi.Press(Enter);
        await Until(() => api.DocumentPatches.Count == patches + 2 && documents.Details.Lines.Count == 4);
        Assert.Equal(["Usługa poprawiona", "Druga usługa", "Trzecia usługa", null], documents.Details.Lines.Select(x => x.Cell("Name")));
        Assert.Contains("Trzecia usługa", api.OpenedDocument!.Data.Lines!.Select(x => x.Name));
        await Task.Delay(150);
        foreach (var (width, height) in new[] { (1280, 720), (1440, 900), (1920, 1080) })
        {
            await Resize(window, width, height);
            Assert.True(lines.Bounds.Height > 60, $"{width}×{height}: szczegóły mają tylko {lines.Bounds.Height:0} px");
            Assert.True(list.Bounds.Height > 120, $"{width}×{height}: lista ma tylko {list.Bounds.Height:0} px");
            Save(window, Path.Combine(output, $"documents-details-{width}x{height}.png"), 1);
        }
        await Resize(window, 1440, 900);
        documents.Details.Tab = 1; await Task.Delay(200);
        Save(window, Path.Combine(output, "documents-details-summary.png"), 1);
        documents.Details.Tab = 2; await documents.Details.PanelsLoading; await Task.Delay(200);
        Save(window, Path.Combine(output, "documents-details-vat.png"), 1);
        documents.Details.Tab = 0; await Task.Delay(100);
        // Kliknięcie zakładki miesiąca zmienia okres listy.
        Click(window, "DocumentMonth01");
        await Until(() => documents.Period.From % 100 == 1 && documents.Period.To == documents.Period.From && !model.IsBusy);
        api.MonthCounts = [];
        model.CloseDocumentArea(); await Until(() => !model.IsDocumentsScreen);
    }

    // --- ADR-092 krok 6: szczegóły dokumentu pod listą ekranów, których wiersz tylko wskazuje dokument ----------------------

    private static async Task LinkedDetails(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        var year = DateTime.Today.Year;
        api.PendingMonths = [new(year * 100 + 1, 5, 4)];
        api.VatEntryRows = [LinkedDocumentDesktopTests.Entry(1, 7), LinkedDocumentDesktopTests.Entry(2, 8)];
        api.KpirRows = [new(1, 7, new KpirEntryDraft(year * 100 + 11, new DateOnly(year, 11, 28), ProofNumber: "FV 1/2026", CounterpartyName: "Dane fikcyjne", Description: "Usługa"), "v1", 1, "FS")];
        api.RevenueRows = [new(1, 7, new RevenueEntryDraft(year * 100 + 11, new DateOnly(year, 11, 28), [new(8.5m, 100)], new DateOnly(year, 12, 1), ProofNumber: "FV 1/2026"), "v1", 1, "FS")];
        foreach (var (open, list, column, name, linked) in new (Func<Task>, string, string, string, Func<LinkedDocumentViewModel>)[]
        {
            (model.OpenKsef, "KsefRows", "InvoiceNumber", "ksef", () => model.Ksef!.Linked!),
            (model.OpenVatRegisters, "VatRegisterRows", "DocumentNumber", "vat", () => model.VatRegisters!.Linked!),
            (model.OpenKpir, "KpirRows", "ProofNumber", "kpir", () => model.Kpir!.Linked!),
            (model.OpenRevenue, "RevenueRows", "ProofNumber", "revenue", () => model.Revenue!.Linked!)
        })
        {
            await Resize(window, 1280, 720);
            await open(); await Task.Delay(200);
            var table = TableUi.Table(window, list);
            var patches = api.DocumentPatches.Count;
            await SelectRow(window, list, 0, table, column);
            await Until(() => linked().Details.Lines.Count > 0);
            await Task.Delay(150);
            Assert.False(TableUi.Table(window, "DocumentDetailLines").IsKeyboardFocusWithin);
            var tabs = window.GetVisualDescendants().OfType<MonthTabs>().Single(x => x.IsEffectivelyVisible);
            Assert.Equal("4", tabs.CountOf(1));
            Assert.True(table.Bounds.Height > 90, $"{name}: lista ma tylko {table.Bounds.Height:0} px");
            Save(window, Path.Combine(output, $"details-{name}-1280x720.png"), 1);
            await Resize(window, 1440, 900);
            var lines = TableUi.Table(window, "DocumentDetailLines");
            await SelectRow(window, "DocumentDetailLines", 0, lines, "Name");
            await TableUi.Press(F2);
            await Until(() => Cells(window, "DocumentDetailLines", 0).Editor is TextBox { IsFocused: true });
            ((TextBox)Cells(window, "DocumentDetailLines", 0).Editor!).Text = "Zmiana z ekranu " + name;
            await TableUi.Press(Enter);
            await Until(() => api.DocumentPatches.Count == patches + 1);
            await Until(() => linked().Details.Lines[0].Cell("Name") as string == "Zmiana z ekranu " + name && linked().CanUndo);
            await linked().ListRefreshing; await Task.Delay(100);
            Assert.True(TableUi.Table(window, "DocumentDetailLines").IsKeyboardFocusWithin, $"{name}: odświeżenie listy zabrało kursor ze szczegółów");
            Save(window, Path.Combine(output, $"details-{name}-1440x900.png"), 1);
            model.CloseDocumentArea(); await Until(() => model.ActiveDetails is null);
        }
        (api.PendingMonths, api.VatEntryRows, api.KpirRows, api.RevenueRows) = ([], [], [], []);
    }

    // ADR-092 §11.17: kliknięcie „Tak” w kolumnie „W księdze” otwiera wpis, a „Zamknij” wraca do zaznaczonego dokumentu listy.
    private static async Task DocumentLinks(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        var list = api.DocumentList;
        api.DocumentList = [list[0] with { InLedger = false }, list[1] with { InLedger = true, InVatRegister = true }];
        api.KpirRows = [new(1, 7, new KpirEntryDraft(202611, new(2026, 11, 2), ProofNumber: "FV 1/2026"), "v1", 1, "FS"), new(2, 8, new KpirEntryDraft(202611, new(2026, 11, 3), ProofNumber: "FV 2/2026"), "v2", 2, "FS")];
        api.HasLedgerState = true;
        await Resize(window, 1440, 900);
        await model.OpenDocuments(); await Task.Delay(200);
        var documents = model.Documents!;
        TextBlock[] Links(int row) => [.. Cells(window, "DocumentRows", row).GetVisualDescendants().OfType<TextBlock>().Where(x => x.Classes.Contains("tableCellLink"))];
        Assert.Empty(Links(0));
        var link = Assert.Single(Links(1));
        Assert.Equal("Tak", link.Text);
        link.BringIntoView(); await Task.Delay(150);
        Save(window, Path.Combine(output, "document-links-1440x900.png"), 1);
        await TableUi.Click(link);
        await Until(() => model.Kpir?.Current is not null && !model.IsBusy);
        Assert.Equal((2, 202611), (model.Kpir!.Current!.Item.Id, model.Kpir.Period.From));
        await Until(() => Find<ListBox>(window, "KpirRows").SelectedIndex == 1);
        Save(window, Path.Combine(output, "document-links-kpir-1440x900.png"), 1);
        model.CloseDocumentArea();
        await Until(() => model.IsDocumentsScreen && !model.IsBusy);
        Assert.Same(documents, model.Documents);
        await Until(() => Find<ListBox>(window, "DocumentRows") is { SelectedIndex: 1 } rows && rows.ContainerFromIndex(1) is not null);
        Assert.Single(Links(1));
        model.CloseDocumentArea(); await Until(() => !model.IsDocumentsScreen);
        (api.DocumentList, api.KpirRows, api.HasLedgerState) = (list, [], false);
    }

    // ADR-092 krok 7: formularz wpisu słownika pod listą; skrócona lista nadal pokazuje zaznaczony wiersz, a po zamknięciu zajmuje cały ekran.
    private static async Task FormUnderList(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        var products = api.ProductCount; api.ProductCount = 60;
        foreach (var (width, height) in new[] { (1280d, 720d), (1440d, 900d) })
        {
            await Resize(window, width, height);
            await model.OpenDocumentDictionaries("Products"); await Task.Delay(200);
            var table = TableUi.Table(window, "DictionaryRows");
            var full = table.Bounds.Height;
            var row = (int)(full / 28) - 3;
            await SelectRow(window, "DictionaryRows", row, table, "Name");
            model.DocumentDictionaries!.Open(); await Task.Delay(300);
            var form = window.GetVisualDescendants().OfType<ScrollViewer>().Single(x => AutomationProperties.GetAutomationId(x) == "DictionaryForm" && x.IsEffectivelyVisible);
            Assert.True(form.TranslatePoint(new(0, 0), window)!.Value.Y >= table.TranslatePoint(new(0, table.Bounds.Height), window)!.Value.Y - 1);
            Assert.True(table.Bounds.Height is > 90 && table.Bounds.Height < full - 90, $"lista ma {table.Bounds.Height:0} z {full:0} px");
            var selected = table.GetVisualDescendants().OfType<ListBoxItem>().Single(x => x.IsSelected);
            var top = selected.TranslatePoint(new(0, 0), table)!.Value.Y;
            Assert.True(top >= 0 && top + selected.Bounds.Height <= table.Bounds.Height, $"zaznaczony wiersz poza listą: {top:0}");
            Save(window, Path.Combine(output, $"details-dictionary-{width:0}x{height:0}.png"), 1);
            model.DocumentDictionaries.Cancel(); await Task.Delay(100);
            Assert.Equal(full, table.Bounds.Height, 1d);
            model.CloseDocumentArea(); await Until(() => model.DocumentDictionaries is null);
        }
        api.ProductCount = products;

        // Panel wysyłki deklaracji: pod listą tylko po otwarciu.
        api.DeclarationList = [DeclarationsDesktopTests.FakeApi.Item(7, null)];
        await model.OpenDeclarations(); await Task.Delay(200);
        var declarations = TableUi.Table(window, "Declarations");
        var whole = declarations.Bounds.Height;
        model.Declarations!.Selected = model.Declarations.Rows[0];
        await model.Declarations.OpenSubmission(); await Task.Delay(200);
        var panel = window.GetVisualDescendants().OfType<Border>().Single(x => AutomationProperties.GetAutomationId(x) == "DeclarationSubmissionPanel");
        Assert.True(panel.IsEffectivelyVisible && declarations.Bounds.Height is > 90 && declarations.Bounds.Height < whole - 90);
        Save(window, Path.Combine(output, "details-declaration-1440x900.png"), 1);
        model.Declarations.CloseSubmission(); await Task.Delay(100);
        Assert.Equal(whole, declarations.Bounds.Height, 1d);
        model.CloseDocumentArea(); await Until(() => model.Declarations is null);
        api.DeclarationList = [];
    }

    // --- Edycja komórek: Kontrahenci (pole wyboru i słownik) -----------------------------------------------------------

    private static async Task ContractorCells(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        await model.NavigateContractors(); await Task.Delay(150);
        var table = TableUi.Table(window, "Contractors");
        // ADR-079 §9: forma działalności nie jest domyślnie widoczna — ptaszek w menu nagłówka „Kolumny”. Prawdziwe kliknięcie
        // myszą: kolumna pojawia się od razu, a menu zostaje otwarte (uwaga właściciela: menu nie może się samo zamykać).
        var menu = await TableUi.OpenHeaderMenu(table);
        // Konto testu jest administratorem instalacji — ma też układ domyślny dla wszystkich.
        Assert.True(model.IsInstallationAdministrator);
        Assert.Equal(["Kolumny", "Zarządzaj polami własnymi…", "Autofiltr", "Usuń wszystkie filtry", "Sortuj dwuklikiem", "Zapisz do arkusza (XLSX)", "Przywróć domyślny układ",
            "Zapisz układ jako domyślny dla wszystkich", "Usuń domyślny układ instalacji"], menu.Items.OfType<MenuItem>().Select(x => x.Header as string));
        var columns = TableUi.ColumnsSubmenu(menu, table);
        columns.IsSubMenuOpen = true; await Task.Delay(250);
        var legalForm = TableUi.ColumnItem(menu, table, "LegalForm");
        Assert.False(legalForm.IsChecked);
        legalForm.BringIntoView(); await Task.Delay(200);
        await TableUi.Click(legalForm);
        await Until(() => model.ContractorColumns.Any(c => c.Id == "LegalForm") && !model.IsBusy && !model.HasPendingTableLayouts);
        await Task.Delay(150);
        Assert.True(menu.IsOpen && columns.IsSubMenuOpen);
        Assert.True(legalForm.IsChecked);
        var menuPopup = TopLevel.GetTopLevel(legalForm)!;
        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)menuPopup.Bounds.Width, (int)menuPopup.Bounds.Height)))
        { bitmap.Render(menuPopup); bitmap.Save(Path.Combine(output, "contractors-column-menu.png"), PngBitmapEncoderOptions.Default); }
        menu.Close(); await Task.Delay(100);
        // Potwierdzenie zapisu układu jest zielone i znika po chwili (uwaga właściciela).
        Assert.Equal("Zapisano układ tabeli.", model.TableLayoutStatus);
        Assert.Same(MessageTones.InfoBrush, model.TableLayoutStatusBrush);
        await Until(() => model.TableLayoutStatus.Length == 0);
        await model.LoadContractors(); await Task.Delay(150);
        table = TableUi.Table(window, "Contractors");
        TableCells Row() => Cells(window, "Contractors", 0);

        // Status — pole wyboru: F2, spacja przełącza i od razu zapisuje.
        await SelectRow(window, "Contractors", 0, table, "IsActive");
        await TableUi.Press(F2);
        await Until(() => Row().Editor is CheckBox { IsFocused: true });
        await TableUi.Press(Space);
        await Until(() => api.FieldWrites.Count == 1);
        Assert.Equal(("IsActive", "false", "true"), (api.FieldWrites[0].Field, api.FieldWrites[0].Value, api.FieldWrites[0].Seen));
        await Until(() => !model.Contractors[0].IsActive);

        // Forma działalności — wyłącznie pozycja słownika (lista), nie dowolny tekst.
        await SelectRow(window, "Contractors", 0, table, "LegalForm");
        await TableUi.Press(F2);
        await Until(() => Row().Editor is ComboBox { IsDropDownOpen: true });
        var combo = (ComboBox)Row().Editor!;
        Assert.Equal(["(brak)", "Osoba fizyczna", "Sp. z o.o."], combo.Items.OfType<CellChoice>().Select(c => c.Label));
        Save(window, Path.Combine(output, "contractors-legal-form-choice.png"), 1);
        combo.SelectedIndex = 2; combo.IsDropDownOpen = false;
        await Until(() => api.FieldWrites.Count == 2);
        Assert.Equal(("LegalForm", "Sp. z o.o."), (api.FieldWrites[1].Field, api.FieldWrites[1].Value));
        Save(window, Path.Combine(output, "contractors-after-cell-edits.png"), 1);
    }

    // --- Kursy NBP: tylko do odczytu ----------------------------------------------------------------------------------

    private static async Task RatesReadOnly(Window window, MainViewModel model)
    {
        await model.OpenCurrencies(); await Task.Delay(200);
        var table = TableUi.Table(window, "RateList");
        var row = Cells(window, "RateList", 0);
        Assert.True(row.EditableColumns is null or { Length: 0 });
        await SelectRow(window, "RateList", 0, table, table.Columns![0].Id);
        await TableUi.Press(F2); await TableUi.Press(LetterZ);
        Assert.Null(Cells(window, "RateList", 0).Editor);
        model.CloseCurrencies(); await Task.Delay(100);
    }

    // --- Menu kolumn (ADR-079 §9): ptaszki bez osobnego okna, autofiltr, wąska kolumna „Rodzaj” ------------------------

    private static async Task ColumnWindow(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        await model.OpenDocuments(); await Task.Delay(200);
        var table = TableUi.Table(window, "DocumentRows");
        // ADR-092: osobnego przycisku „Kolumny…” nie ma — to samo menu otwierają prawy przycisk nagłówka i klawisz menu na wierszu.
        table.OpenHeaderMenu(showColumns: true);
        await Until(() => table.OpenedHeaderMenu?.IsOpen == true);
        var menu = table.OpenedHeaderMenu!;
        await Until(() => TableUi.ColumnsSubmenu(menu, table).IsSubMenuOpen);
        // Kilka zmian w jednym otwarciu menu: ukrycie „Nr ewidencyjny”, dodanie „Numer KSeF” i „Kontrahent — nr lokalu”.
        await TableUi.ToggleColumn(menu, table, model, "InternalNumber");
        await TableUi.ToggleColumn(menu, table, model, "KsefNumber");
        await TableUi.ToggleColumn(menu, table, model, "CounterpartyApartmentNo");
        Assert.True(menu.IsOpen);
        Assert.DoesNotContain(model.DocumentColumns, c => c.Id == "InternalNumber");
        Assert.Contains(model.DocumentColumns, c => c.Id == "KsefNumber");
        Assert.Contains(model.DocumentColumns, c => c.Id == "CounterpartyApartmentNo");
        Assert.False(TableUi.ColumnItem(menu, table, "InternalNumber").IsChecked);
        Assert.True(TableUi.ColumnItem(menu, table, "CounterpartyApartmentNo").IsChecked);
        await Task.Delay(200);
        var popup = TopLevel.GetTopLevel(TableUi.ColumnItem(menu, table, "KindSymbol"))!;
        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)popup.Bounds.Width, (int)popup.Bounds.Height)))
        { bitmap.Render(popup); bitmap.Save(Path.Combine(output, "documents-column-menu.png"), PngBitmapEncoderOptions.Default); }
        menu.Close(); await Task.Delay(100);
        Assert.Equal("Documents", api.LastSavedTable);
        // Szersza kolumna opisu i wąska kolumna „Rodzaj” (uwaga właściciela: nie dało się jej zwęzić).
        await model.ChangeTableLayout("Documents", "Description", width: 320);
        await model.ChangeTableLayout("Documents", "KindSymbol", width: 40);
        await Until(() => !model.HasPendingTableLayouts && !model.IsTableLayoutSaving);
        Assert.Equal(40, model.DocumentColumns.Single(c => c.Id == "KindSymbol").Width);
        // Autofiltr: wyłączenie z menu nagłówka chowa lejki, włączenie je przywraca.
        Assert.Contains(table.HeaderCells.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("tableFilterButton"));
        menu = await TableUi.OpenHeaderMenu(table);
        menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == (table.SettingsId ?? table.TableId) + "AutoFilter")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        await Until(() => !table.HeaderCells.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("tableFilterButton")));
        Assert.Contains("Documents", model.AutoFilterOffTables);
        await Task.Delay(150); Save(window, Path.Combine(output, "documents-without-autofilter.png"), 1);
        await model.SetAutoFilter("Documents", true);
        await Until(() => table.HeaderCells.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("tableFilterButton")));
        await Task.Delay(150); Save(window, Path.Combine(output, "columns-after-menu-changes.png"), 1);
        // ADR-094: ta sama tabela jako arkusz — polecenie z menu nagłówka.
        var opener = model.FileOpener; string? sheet = null;
        Vatowiec.Desktop.Services.ReportFolders.DocumentsRootForTests.Value = Path.Combine(output, "Dokumenty");
        model.FileOpener = path => { sheet = path; return Task.CompletedTask; };
        menu = await TableUi.OpenHeaderMenu(table);
        menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == (table.SettingsId ?? table.TableId) + "SaveSheet")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        await Until(() => sheet != null && !model.IsBusy);
        Assert.StartsWith(output, sheet); Assert.True(new FileInfo(sheet!).Length > 500);
        model.FileOpener = opener; Vatowiec.Desktop.Services.ReportFolders.DocumentsRootForTests.Value = null;
        model.CloseDocumentArea(); await Task.Delay(100);
    }

    private static async Task Restored(Window window, MainViewModel model, string output)
    {
        await Resize(window, 1440, 900);
        Assert.Equal(115, model.TableZoom);
        await model.OpenDocuments(); await Task.Delay(200);
        Assert.DoesNotContain(model.DocumentColumns, c => c.Id == "InternalNumber");
        Assert.Contains(model.DocumentColumns, c => c.Id == "KsefNumber");
        Assert.Equal(320, model.DocumentColumns.Single(c => c.Id == "Description").Width);
        Assert.Contains(model.DocumentColumns, c => c.Id == "CounterpartyApartmentNo");
        Assert.Equal(40, model.DocumentColumns.Single(c => c.Id == "KindSymbol").Width);
        Assert.Equal(115, TableUi.Table(window, "DocumentRows").Zoom, 3);
        Save(window, Path.Combine(output, "documents-after-restart.png"), 1);
        model.CloseDocumentArea(); await Task.Delay(100);
        await model.NavigateContractors(); await Task.Delay(150);
        Assert.Contains(model.ContractorColumns, c => c.Id == "LegalForm");
    }

    // --- Pomocnicze ---------------------------------------------------------------------------------------------------

    private static TableCells Cells(Window window, string listId, int index) =>
        ((ListBoxItem)Find<ListBox>(window, listId).ContainerFromIndex(index)!).GetVisualDescendants().OfType<TableCells>().Single();

    private static async Task SelectRow(Window window, string listId, int index, ConfigurableTable table, string column)
    {
        window.Activate(); await Task.Delay(60);
        var list = Find<ListBox>(window, listId);
        list.SelectedIndex = index;
        table.CurrentColumn = column;
        await Until(() => list.ContainerFromIndex(index) is ListBoxItem);
        ((ListBoxItem)list.ContainerFromIndex(index)!).Focus();
        await Until(() => ((ListBoxItem)list.ContainerFromIndex(index)!).IsFocused);
    }

    private static void Save(Window window, string path, double scale)
    {
        var size = new PixelSize((int)Math.Round(window.Bounds.Width * scale), (int)Math.Round(window.Bounds.Height * scale));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
