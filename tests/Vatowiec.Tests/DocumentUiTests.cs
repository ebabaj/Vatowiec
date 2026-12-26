using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-049: natywne okno — ekrany dokumentów i słowników renderują się z kontrolkami
// formularza; zrzuty w %LOCALAPPDATA%\Vatowiec\Verification\ADR-049.
[Collection("LocalSql")]
public sealed class DocumentUiTests
{
    [RealSecurityUiFact]
    public async Task Network_DocumentListEditorTabsAndDictionaryEditorRender()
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
                    var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
                    const string attention = "Stopka VAT: kwoty netto 100,00 nie można przypisać do jednej stawki — wybierz stawkę w stopce VAT.";
                    api.DocumentList = [api.DocumentList[0] with { Attention = attention }];
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model) { Width = 1400, Height = 900 }; lifetime.MainWindow = window;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-049");
                    Directory.CreateDirectory(output);
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
                        await model.NavigateContractors(); await Task.Delay(200); // wczytana lista kartoteki — potrzebna próbie „Edytuj” niżej
                        await model.OpenDocuments(); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<ListBox>(), x => x.Name == "DocumentRowsList" && x.ItemCount == 1 && x.IsVisible && x.DataContext is DocumentsViewModel);
                        // ADR-057 krok 5: wspólna tabela z kolumnami katalogu i okres „◀ miesiąc ▶”.
                        var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.TableId == "Documents" && x.IsEffectivelyVisible);
                        Assert.Equal(model.DocumentColumns.Select(c => c.Label), table.HeaderCells.Children.OfType<Border>().Select(b => b.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("tableColumnTitle")).Text));
                        Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "FV 1/2026" && x.IsEffectivelyVisible);
                        // ADR-092 §3.4: miesiące jako zakładki pod listą — wybrany miesiąc okresu jest podświetlony.
                        var months = window.GetVisualDescendants().OfType<MonthTabs>().Single(x => x.IsEffectivelyVisible);
                        Assert.Same(months.Months[model.Documents!.Period.From % 100 - 1], months.Months.Single(x => x.Classes.Contains("selected")));
                        // ADR-055 §10: faktura wymagająca uwagi — znak przy numerze, opis w dokumencie i operacja usuwająca oznaczenie.
                        Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text?.Contains('⚠') == true);
                        Save(window, Path.Combine(output, "documents-list.png"));
                        var plain = await api.Document(Guid.Empty, 7);
                        api.OpenedDocument = plain with { Data = plain.Data with { Header = plain.Data.Header with { Attention = attention } } };
                        await model.Documents!.OpenId(7); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(), x => x.IsEffectivelyVisible && x.Text == "⚠ Wymaga uwagi: " + attention);
                        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "ClearDocumentAttention");
                        Save(window, Path.Combine(output, "document-attention.png"));
                        api.OpenedDocument = null;
                        // Uwaga właściciela 2026-12-26: „Edytuj” na karcie otwartej z dokumentu — kontrahenta nie ma na liście kartoteki.
                        await model.Documents.OpenContractorCard(5, false); await Task.Delay(200);
                        Assert.True(model.IsContractorReadOnly);
                        var edit = window.GetVisualDescendants().OfType<Button>().Single(x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "EditContractor");
                        edit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); edit.Command!.Execute(edit.CommandParameter); await Task.Delay(300);
                        Assert.True(model is { IsCardFromDocument: true, IsContractorReadOnly: false }, model.Message);
                        Assert.Equal(5, model.Card!.Editor!.Id);
                        // ADR-090 §18.3: droga do karty i przycisk trafiają do zgłoszenia same, bez nazwy kontrahenta i numeru dokumentu.
                        var trail = model.CreateBugReport(fromMessage: false).Steps;
                        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(trail, @"DOKUMENTY → Dokumenty[^\n]*\n[0-9]+\. DOKUMENTY → Dokumenty → formularz dokumentu[^\n]*\n(.*\n)*[0-9]+\. [^\n]*→ karta kontrahenta[^\n]*\n(.*\n)*[0-9]+\. Przycisk „Edytuj”"), trail);
                        Assert.DoesNotContain(model.Card.Editor.Name, trail); Assert.DoesNotContain("FV 1/2026", trail);
                        model.CancelEditor(); await Task.Delay(100);
                        Assert.True(model.IsDocumentsScreen);
                        // Przycisk w okienku strony: wiadomo, czy to sprzedawca, czy nabywca; napis powiązany z danymi nie trafia do zgłoszenia.
                        var box = new Button { Content = "Karta kontrahenta", DataContext = new DocumentPartyBox("Sprzedawca") };
                        var bound = new Button { DataContext = "Fikcyjna Alfa" }; bound.Bind(ContentControl.ContentProperty, new Avalonia.Data.Binding());
                        var host = window.GetVisualDescendants().OfType<StackPanel>().First(x => x.IsEffectivelyVisible);
                        host.Children.Add(box); host.Children.Add(bound); await Task.Delay(50);
                        foreach (var x in new[] { bound, box }) x.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        host.Children.Remove(box); host.Children.Remove(bound);
                        Assert.EndsWith("Przycisk „Karta kontrahenta” w okienku „Sprzedawca”", model.Trail.Text); Assert.DoesNotContain("Alfa", model.Trail.Text);
                        model.CloseDocumentEditor(); await Task.Delay(100);
                        Assert.Null(model.Documents!.Editor);
                        // ADR-092 §11.18: nowy dokument — prosty formularz bez zakładek, kursor w numerze, kontrahent wybierany w polu.
                        model.Documents!.New(); await Task.Delay(300);
                        var simple = window.GetVisualDescendants().OfType<SimpleDocumentView>().Single(x => x.IsEffectivelyVisible);
                        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TabControl>(), x => x.IsEffectivelyVisible && x.Classes.Contains("docTabs"));
                        Assert.Equal("DocumentNumberInput", (window.FocusManager!.GetFocusedElement() as Control)?.Name);
                        var draft = model.Documents.Editor!;
                        var counterparty = window.GetVisualDescendants().OfType<AutoCompleteBox>().Single(x => x.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "DocumentCounterparty");
                        counterparty.Focus(); await Task.Delay(50);
                        counterparty.GetVisualDescendants().OfType<TextBox>().First().Text = "fikc"; await Task.Delay(900);
                        Assert.True(counterparty.IsDropDownOpen); Assert.True(draft.IsCounterpartyPending);
                        counterparty.SelectedItem = counterparty.ItemsSource!.Cast<object>().First();
                        counterparty.IsDropDownOpen = false; await Task.Delay(300);
                        Assert.False(draft.IsCounterpartyPending); Assert.NotNull(draft.CounterpartyId); Assert.True(draft.Seller.IsOwnCompany);
                        Assert.False(counterparty.IsDropDownOpen); Assert.Equal(draft.CounterpartyText, counterparty.Text);
                        var row = simple.GetVisualDescendants().OfType<WrapPanel>().First(x => x.DataContext is LineRow);
                        var lists = row.GetVisualDescendants().OfType<ComboBox>().ToArray();
                        lists[0].SelectedIndex = 1; lists[1].SelectedIndex = 1;
                        row.GetVisualDescendants().OfType<TextBox>().Where(x => x.Parent is StackPanel).ElementAt(3).Text = "123"; await Task.Delay(150);
                        Assert.Equal(("100,00", "23,00"), (row.GetVisualDescendants().OfType<TextBox>().Where(x => x.Parent is StackPanel).ElementAt(1).Text, row.GetVisualDescendants().OfType<TextBox>().Where(x => x.Parent is StackPanel).ElementAt(2).Text));
                        var register = simple.GetVisualDescendants().OfType<ComboBox>().Single(x => Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "SimpleDocumentRegister");
                        register.SelectedIndex = 1; await Task.Delay(100);
                        Assert.Equal(1, draft.Entry!.VatRegisterId);
                        Assert.Contains("formularz dokumentu, zakładka „Prosty formularz”", await ReportPlace(model));
                        Save(window, Path.Combine(output, "document-simple.png"));
                        window.Width = 1000; await Task.Delay(200); Save(window, Path.Combine(output, "document-simple-narrow.png")); window.Width = 1400;
                        model.Documents.New(); model.Documents.SwitchForm();
                        model.Documents.Editor!.AddLine(); model.Documents.Editor.AddLine(); await Task.Delay(200);
                        Assert.Contains(window.GetVisualDescendants().OfType<TabControl>(), x => x.IsVisible);
                        // ADR-079 §13 (uwagi właściciela 2026-12-13): pozycje na wspólnej tabeli — kolumny, autofiltr, powiększenie jak w innych tabelach.
                        var lineTable = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.TableId == "DocumentLines" && x.IsEffectivelyVisible);
                        Assert.Equal(2, lineTable.GetVisualDescendants().OfType<TableCells>().Count(x => x.IsEffectivelyVisible && x.DataContext is LineRow));
                        // Makieta właściciela 2026-12-13: pozycje jako tabela z datą operacji pozycji i wierszem „Razem”.
                        var editor = model.Documents.Editor;
                        (editor.Lines[0].Name, editor.Lines[0].Quantity, editor.Lines[0].NetAmount, editor.Lines[0].VatAmount, editor.Lines[0].GrossAmount) = ("Usługa przykładowa", "1", "100,00", "23,00", "123,00");
                        (editor.Lines[1].Name, editor.Lines[1].Quantity, editor.Lines[1].NetAmount, editor.Lines[1].VatAmount, editor.Lines[1].GrossAmount) = ("Druga usługa", "2", "50,00", "11,50", "61,50");
                        editor.Lines[1].LineSaleDate = new DateTime(2026, 11, 20); await Task.Delay(150);
                        Assert.Same(editor.Lines[1], editor.SelectedLine);
                        Assert.Contains(lineTable.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == "Druga usługa");
                        Assert.Contains(lineTable.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == "20.11.2026");
                        // ID rekordu na pasku stanu: dokument i pozycja jeszcze niezapisane.
                        Assert.Equal("Dokument niezapisany · pozycja niezapisana", model.StatusRecordText);
                        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), x => x.IsEffectivelyVisible && x.Text == "184,50");
                        Save(window, Path.Combine(output, "document-editor.png"));
                        // ADR-085 §3.2: zakładki „Księga” i „Ewidencja przychodów” to ten sam widok — teksty i pola z modelu zakładki.
                        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.IsEffectivelyVisible && x.Classes.Contains("docTabs"));
                        TabItem Tab(string header) => tabs.Items.OfType<TabItem>().Single(x => x.Header as string == header);
                        Assert.False(Tab("Ewidencja przychodów").IsVisible);
                        var records = new DocumentRevenueViewModel(new RevenueFakeApi(), Guid.NewGuid(), 10, true, action => action(), _ => { });
                        await records.Apply(new Vatowiec.SharedContracts.RevenueDocumentEntries(10, [], true));
                        editor.RevenuePanel = records;
                        Assert.True(Tab("Ewidencja przychodów").IsVisible);
                        tabs.SelectedItem = Tab("Ewidencja przychodów");
                        await records.Propose(); await Task.Delay(150);
                        var ledger = window.GetVisualDescendants().OfType<DocumentLedgerView>().Single(x => x.IsEffectivelyVisible && x.DataContext == records);
                        Assert.Contains(ledger.GetVisualDescendants().OfType<TextBox>(), x => x.IsEffectivelyVisible && x.Text == "FS 2/2026");
                        Assert.Contains(ledger.GetVisualDescendants().OfType<Button>(), x => x.IsEffectivelyVisible && x.Content as string == "Zapisz w ewidencji");
                        Save(window, Path.Combine(output, "document-revenue-tab.png"));
                        // ADR-090: zgłoszenie wskazuje formularz i zakładkę, bez numeru dokumentu.
                        Assert.Contains("DOKUMENTY → Dokumenty → formularz dokumentu, zakładka „Ewidencja przychodów”", await ReportPlace(model));
                        tabs.SelectedIndex = 0; await Task.Delay(50);
                        Assert.Contains("formularz dokumentu, zakładka „Pozycje”", await ReportPlace(model));
                        model.CloseDocumentEditor(); Assert.NotNull(model.Documents!.Editor); // niezapisane pozycje: program pyta o porzucenie
                        model.Documents.Close(); await Task.Delay(100);
                        await model.OpenKsef(); await Task.Delay(200);
                        var invoices = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.TableId == "KsefInvoices" && x.IsEffectivelyVisible);
                        Assert.Contains(invoices.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "FZ 9/2099" && x.IsEffectivelyVisible);
                        Assert.Equal(2, invoices.GetVisualDescendants().OfType<CheckBox>().Count(x => x.IsEffectivelyVisible));
                        Save(window, Path.Combine(output, "ksef-list.png"));
                        // Uwaga właściciela 2026-12-13 („sprawdziłem, nie działa”): status VAT dostawców — data w kalendarzu
                        // musi wiązać się z modelem (CalendarDatePicker ma DateTime?), sprawdzenie zapisuje wynik w wierszu.
                        model.CloseDocumentArea(); await Task.Delay(100);
                        await model.OpenJpkVat(); await Task.Delay(150);
                        await model.JpkVat!.ShowSuppliers(); await Task.Delay(200);
                        var day = window.GetVisualDescendants().OfType<CalendarDatePicker>().Single(x => x.IsEffectivelyVisible && x.Name is null
                            && Avalonia.Automation.AutomationProperties.GetAutomationId(x) == "VatSupplierDate");
                        Assert.False(DataValidationErrors.GetHasErrors(day));
                        Assert.Equal(DateTime.Today, day.SelectedDate);
                        day.SelectedDate = new DateTime(2026, 11, 30); await Task.Delay(100);
                        Assert.False(DataValidationErrors.GetHasErrors(day));
                        Assert.Equal(new DateTime(2026, 11, 30), model.JpkVat.Suppliers.StateDate);
                        var supplierTable = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.TableId == "VatSuppliers" && x.IsEffectivelyVisible);
                        Assert.Contains(supplierTable.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Fikcyjna Alfa sp. z o.o." && x.IsEffectivelyVisible);
                        await model.JpkVat.CheckSuppliers(); await Task.Delay(150);
                        Assert.NotNull(model.JpkVat.Suppliers.Rows[0].Check);
                        Save(window, Path.Combine(output, "jpk-suppliers.png"));
                        model.CloseDocumentArea(); await Task.Delay(100);
                        model.CloseDocumentArea(); await Task.Delay(100);
                        await model.OpenDocumentDictionaries("Products"); await Task.Delay(200);
                        model.DocumentDictionaries!.New(); await Task.Delay(150);
                        Assert.Contains(window.GetVisualDescendants().OfType<ComboBox>(), x => x.IsEffectivelyVisible && x.DataContext is DictionaryField { IsReference: true });
                        // ADR-057 krok 6: towary na wspólnej tabeli — etykieta wskazanej grupy i rodzaju.
                        var products = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.TableId == "Dictionary.Products" && x.IsEffectivelyVisible);
                        Assert.Contains(products.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "USL · Usługi" && x.IsEffectivelyVisible);
                        Assert.Contains(products.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Usługa" && x.IsEffectivelyVisible);
                        Save(window, Path.Combine(output, "dictionary-products.png"));
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, Path.Combine(output, "failure.png")); completion.TrySetException(ex); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        })
        { IsBackground = true, Name = "Network document screens" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(90)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }

    private static void Save(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    private static async Task<string> ReportPlace(MainViewModel model)
    {
        var report = model.CreateBugReport(fromMessage: false);
        await report.Load();
        return report.Preview.Body;
    }
}
