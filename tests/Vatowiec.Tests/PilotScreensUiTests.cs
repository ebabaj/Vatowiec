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
            log.AppendLine($"{tag} kontrahenci: " + CheckScreen(window, model, "Contractors", "ContractorStatus"));
            Save(window, Path.Combine(output, $"contractors-{tag}.png"), scale);
            await model.OpenDocuments(); await Task.Delay(200);
            log.AppendLine($"{tag} dokumenty: " + CheckScreen(window, model, "DocumentRows", "DocumentStatus"));
            Save(window, Path.Combine(output, $"documents-{tag}.png"), scale);
            model.CloseDocumentArea(); await Task.Delay(100);
            await model.OpenCurrencies(); await Task.Delay(200);
            log.AppendLine($"{tag} kursy NBP: " + CheckScreen(window, model, "RateList", "RateCount"));
            Save(window, Path.Combine(output, $"rates-{tag}.png"), scale);
            model.CloseCurrencies(); await Task.Delay(100);
        }
        model.TableZoom = 100;
        await Resize(window, 1440, 900);
    }

    private static string CheckScreen(Window window, MainViewModel model, string listId, string footerId)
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
        // Powiększenie tabel w pasku stanu, jedno dla programu; komunikat pod tabelą.
        var zoom = Find<TableZoomBar>(window, "StatusZoom");
        Assert.True(zoom.IsEffectivelyVisible); Assert.Equal(model.TableZoom, zoom.Zoom);
        Assert.Equal(model.TableZoom, table.Zoom, 3);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TableZoomBar>(), x => x != zoom && x.IsEffectivelyVisible);
        var footer = Find<TextBlock>(window, footerId);
        Assert.True(footer.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(footer.Text), $"{listId}: brak komunikatu pod tabelą");
        Assert.True(footer.TranslatePoint(default, window)!.Value.Y >= table.TranslatePoint(new Point(0, table.Bounds.Height), window)!.Value.Y - 0.5);
        return string.Join(" | ", buttons.Select(b => ((WorkspaceOperation)b.DataContext!).Label)) + $" — „{footer.Text}”";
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
        Assert.Equal(line, Middle(window, Find<Button>(window, "DocumentPeriodFrom")), 3.0);
        Assert.Equal(model.Documents!.Period.ShortLabel, Find<Button>(window, "DocumentPeriodFrom").Content);
        // Kierunek zawęża listę od razu, bez osobnego „Szukaj”.
        var searches = api.DocumentSearches.Count;
        Find<ComboBox>(window, "DocumentDirection").SelectedItem = DocumentsViewModel.Directions.Single(x => x.Code == "Purchase");
        await Until(() => api.DocumentSearches.Count == searches + 1 && !model.IsBusy);
        Assert.Equal("Purchase", api.DocumentSearches[^1].Direction);
        Find<ComboBox>(window, "DocumentDirection").SelectedItem = DocumentsViewModel.Directions[0];
        await Until(() => api.DocumentSearches.Count == searches + 2 && !model.IsBusy);
        // Zakres: kliknięcie okresu otwiera dwa kalendarze miesięcy; wybór od–do i „Zastosuj”.
        var bar = window.GetVisualDescendants().OfType<TablePeriodBar>().Single(x => x.IsEffectivelyVisible);
        Click(window, "DocumentPeriodFrom");
        await Until(() => bar.RangePicker.IsEffectivelyVisible && TopLevel.GetTopLevel(bar.RangePicker) is not null);
        await Task.Delay(150);
        Control Picker(string id) => bar.RangePicker.GetVisualDescendants().OfType<Control>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        var year = model.Documents.Period.From / 100;
        Picker("DocumentPeriodStart01").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Picker("DocumentPeriodEnd03").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        var popup = TopLevel.GetTopLevel(bar.RangePicker)!;
        using (var bitmap = new RenderTargetBitmap(new PixelSize((int)popup.Bounds.Width, (int)popup.Bounds.Height)))
        { bitmap.Render(popup); bitmap.Save(Path.Combine(output, "documents-period-range-picker.png"), PngBitmapEncoderOptions.Default); }
        Picker("DocumentPeriodApply").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => api.DocumentSearches[^1].Period is { } p && p.From == year * 100 + 1 && p.To == year * 100 + 3 && !model.IsBusy);
        Assert.Equal($"01–03.{year}", model.Documents.Period.ShortLabel);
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
        await Until(() => api.SavedDocuments.Count == 1 && documents.Rows[0].Description == "zmieniony opis");
        Assert.Equal("zmieniony opis", api.SavedDocuments[0].Data.Header.Description);
        Assert.Equal("FV 1/2026", api.SavedDocuments[0].Data.Header.Number); // pozostałe pola bez zmian
        Assert.Equal("AAAAAAAAAAE=", api.SavedDocuments[0].RowVersion);

        // F2 na numerze, Tab bez zmiany — brak zapisu i przejście do następnej edytowalnej komórki (data, pomija nr ewid.).
        await SelectRow(window, "DocumentRows", 0, table, "Number");
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is TextBox { IsFocused: true });
        await TableUi.Press(Tab);
        await Until(() => table.CurrentColumn == "IssueDate" && Row(0).Editor is DockPanel);
        Assert.Single(api.SavedDocuments);
        // Zła data: Enter nie zapisuje, edytor zostaje z czerwoną ramką; Esc anuluje.
        var date = Row(0).Editor!.GetVisualDescendants().OfType<TextBox>().Single();
        await Until(() => date.IsFocused);
        date.Text = "32.13.2026";
        await TableUi.Press(Enter);
        Assert.Contains("tableCellInvalid", date.Classes);
        Assert.Single(api.SavedDocuments);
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
        await Until(() => api.SavedDocuments.Count == 2 && documents.Rows[0].IssueDate == new DateOnly(2026, 11, 5));
        Assert.Equal(new DateOnly(2026, 11, 5), api.SavedDocuments[1].Data.Header.IssueDate);

        // Konflikt: ktoś inny zmienił numer — nic nie nadpisujemy, komórka pokazuje konflikt i zostaje po odświeżeniu.
        api.OpenedDocument = Document("FV 1/2026 (zmieniony przez inną osobę)");
        await SelectRow(window, "DocumentRows", 0, table, "Number");
        await TableUi.Press(F2);
        await Until(() => Row(0).Editor is TextBox { IsFocused: true });
        ((TextBox)Row(0).Editor!).Text = "FV 1/2026/B";
        await TableUi.Press(Enter);
        await Until(() => StateOf("Number") == "Conflict");
        Assert.Equal(2, api.SavedDocuments.Count);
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

    // --- Edycja komórek: Kontrahenci (pole wyboru i słownik) -----------------------------------------------------------

    private static async Task ContractorCells(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        await model.NavigateContractors(); await Task.Delay(150);
        var table = TableUi.Table(window, "Contractors");
        // Forma działalności nie jest domyślnie widoczna — dodaje ją okno kolumn.
        await TableUi.OpenSettings(table, model);
        model.ColumnSearch = "forma";
        Assert.Equal(["Forma działalności"], model.ColumnChoices.Where(c => c.IsShown).Select(c => c.Label));
        model.ColumnChoices.Single(c => c.Column.Id == "LegalForm").IsSelected = true;
        Click(window, "SaveAndCloseColumns");
        await Until(() => !model.IsColumnSettingsOpen && model.ContractorColumns.Any(c => c.Id == "LegalForm"));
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

    // --- Okno kolumn: kilka zmian bez zamykania ------------------------------------------------------------------------

    private static async Task ColumnWindow(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        await model.OpenDocuments(); await Task.Delay(200);
        var table = TableUi.Table(window, "DocumentRows");
        await TableUi.OpenSettings(table, model);
        // Zmiana 1: ukrycie „Nr ewidencyjny” i Zastosuj — tabela zmienia się, okno zostaje otwarte.
        model.ColumnChoices.Single(c => c.Column.Id == "InternalNumber").IsSelected = false;
        Assert.True(model.HasUnappliedColumns);
        Click(window, "SaveMyColumns");
        await Until(() => !model.IsBusy && model.DocumentColumns.All(c => c.Id != "InternalNumber"));
        Assert.True(model.IsColumnSettingsOpen); Assert.False(model.HasUnappliedColumns);
        Assert.Equal("Obowiązuje mój widok", model.ColumnSettingsSource);
        // Zmiana 2: dodanie „Numer KSeF” i szersza kolumna opisu.
        model.ColumnChoices.Single(c => c.Column.Id == "KsefNumber").IsSelected = true;
        model.ColumnChoices.Single(c => c.Column.Id == "Description").Width = 320;
        Click(window, "SaveMyColumns");
        await Until(() => !model.IsBusy && model.DocumentColumns.Any(c => c.Id == "KsefNumber"));
        Assert.True(model.IsColumnSettingsOpen);
        Assert.Equal(320, model.DocumentColumns.Single(c => c.Id == "Description").Width);
        await Task.Delay(250); Save(window, Path.Combine(output, "columns-window-after-two-changes.png"), 1);
        // Zmiana 3 bez zastosowania: zamknięcie ją odrzuca (z komunikatem), tabela ma układ po zmianie 2.
        model.ColumnChoices.Single(c => c.Column.Id == "CurrencyCode").IsSelected = false;
        Assert.True(Find<TextBlock>(window, "UnappliedColumns").IsEffectivelyVisible);
        Click(window, "CloseColumnSettings");
        await Until(() => !model.IsColumnSettingsOpen);
        Assert.Contains(model.DocumentColumns, c => c.Id == "CurrencyCode");
        Assert.Contains("bez zastosowania", model.Message);
        Assert.Equal("Documents", api.LastSavedTable);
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
