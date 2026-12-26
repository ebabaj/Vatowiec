using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-099 §4: „Wyślij do KSeF…” na liście dokumentów (dane fikcyjne).
public sealed class KsefSendDesktopTests
{
    private static KsefSubmissionItem Item(int document, string status, string? number = null, bool upo = false, bool close = false, string environment = "Production", string? text = null) =>
        new(100 + document, document, environment, status, $"FV {document}/2026", null, text, number, DateTimeOffset.UtcNow, null, upo, close);

    private static async Task<(MainViewModel Model, DocumentsViewModel Screen, List<string> Asked)> Open(WorkspaceTestApi api, bool agree = true)
    {
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = model.Documents!;
        List<string> asked = [];
        screen.Confirm = text => { asked.Add(text); return Task.FromResult(agree); };
        return (model, screen, asked);
    }

    [Fact]
    public async Task Operation_IsVisibleOnlyWhenCompanySendsInvoices()
    {
        var api = DocumentAssignmentDesktopTests.Api();
        var (off, _, _) = await Open(api);
        using (off) Assert.DoesNotContain(off.DocumentOperations, x => x.AutomationId == "SendDocumentsToKsef");
        api.KsefSending = true;
        var (model, screen, _) = await Open(api);
        using var _m = model;
        var operation = model.DocumentOperations.Single(x => x.AutomationId == "SendDocumentsToKsef");
        screen.Marked = [screen.Rows.First(x => x.Direction == "Purchase")];
        Assert.False(screen.CanSendToKsef); Assert.False(operation.Command.CanExecute(null));
        screen.Marked = [screen.Rows.First(x => x.Direction == "Sale")];
        Assert.True(screen.CanSendToKsef);
    }

    [Fact]
    public async Task Send_ChecksAsksOrdersAndFollowsResult()
    {
        var api = DocumentAssignmentDesktopTests.Api();
        api.KsefSending = true;
        api.KsefPreview = ids => new("Production", null, [], [.. ids.Select(id => new KsefSendRow(id, $"FV {id}/2026", "Nabywca fikcyjny", "AAAAAAAAAAE=",
            id == 2 ? "Do KSeF wysyła się tylko własne faktury sprzedaży." : null, id == 3 ? ["Data wystawienia jest wcześniejsza."] : [], null))]);
        api.KsefCreate = request => new("Production", null, [], [.. request.Items.Select(x => new KsefSendRow(x.DocumentId, $"FV {x.DocumentId}/2026", null, x.RowVersion,
            x.DocumentId == 3 ? "Dokument zmienił się od sprawdzenia — sprawdź go ponownie." : null, [], x.DocumentId == 3 ? null : Item(x.DocumentId, "Ready", close: true)))]);
        var (model, screen, asked) = await Open(api);
        using var _m = model;
        screen.KsefSend.PollInterval = TimeSpan.FromMilliseconds(5);
        screen.Marked = [.. screen.Rows.Where(x => x.Id <= 3)];
        await screen.SendToKsef();
        var panel = screen.KsefSend;
        Assert.True(screen.IsKsefSend); Assert.False(screen.ShowsDetails); Assert.False(screen.ShowsAssignment);
        Assert.Equal(("Gotowe do wysłania: 2 z 3.", "Wyślij (2)", true), (panel.Status, panel.SendLabel, panel.CanSend));
        Assert.True(panel.Lines[1].IsProblem); Assert.Single(panel.Lines[2].Warnings);
        Assert.Empty(api.KsefSendRequests);

        // Wynik przychodzi z odczytu w tle: numer na liście i UPO w panelu.
        var step = 0;
        api.KsefStates = ids =>
        {
            if (++step == 2) api.DocumentList = [.. api.DocumentList.Select(x => x.Id == 1 ? x with { KsefNumber = "KSEF-1" } : x)];
            return [.. ids.Select(id => step < 2 ? Item(id, "Sent") : Item(id, "Accepted", "KSEF-1", upo: step > 2))];
        };
        await panel.Send();
        Assert.Contains("nie można zmienić ani wycofać", Assert.Single(asked)); Assert.Contains("Faktury z ostrzeżeniem: 1", asked[0]);
        Assert.Equal([1, 3], Assert.Single(api.KsefSendRequests).Items.Select(x => x.DocumentId));
        Assert.Contains("Nie zlecono: 1", panel.Status);
        await panel.Polling.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("KSEF-1", screen.Rows.Single(x => x.Id == 1).KsefNumber);
        Assert.True(panel.Lines[0].IsDone); Assert.True(panel.Lines[0].HasUpo); Assert.False(panel.Lines[0].CanSend);
        Assert.True(screen.IsKsefSend);

        // UPO w katalogu firmy; drugi raz ten sam plik bez zmian, inny plik o tej nazwie zostaje nienaruszony.
        var directory = Path.Combine(Path.GetTempPath(), "VatowiecKsefUpoTest", Guid.NewGuid().ToString("N"));
        ReportFolders.DocumentsRootForTests.Value = directory;
        try
        {
            await panel.SaveUpo(panel.Lines[0], "Firma fikcyjna"); await panel.SaveUpo(panel.Lines[0], "Firma fikcyjna");
            var file = Assert.Single(Directory.GetFiles(ReportFolders.Ksef("Firma fikcyjna")));
            Assert.Equal(("UPO KSEF-1.xml", "<UPO/>"), (Path.GetFileName(file), await File.ReadAllTextAsync(file)));
            await File.WriteAllTextAsync(file, "cudzy plik");
            await panel.SaveUpo(panel.Lines[0], "Firma fikcyjna");
            Assert.Contains("nie zapisano", panel.Status); Assert.Equal("cudzy plik", await File.ReadAllTextAsync(file));
        }
        finally { ReportFolders.DocumentsRootForTests.Value = null; if (Directory.Exists(directory)) Directory.Delete(directory, true); }

        screen.ClosePanel();
        Assert.True(screen.ShowsAssignment);
    }

    [Fact]
    public async Task Send_RefusedOrLost_SaysWhatHappened()
    {
        var api = DocumentAssignmentDesktopTests.Api();
        api.KsefSending = true;
        api.KsefPreview = ids => new("Test", null, ["Środowisko do prób."], [.. ids.Select(id => new KsefSendRow(id, $"FV {id}/2026", null, "AAAAAAAAAAE=", null, [], null))]);
        var (model, screen, asked) = await Open(api, agree: false);
        using var _m = model;
        screen.KsefSend.PollInterval = TimeSpan.FromMilliseconds(20);
        screen.Marked = [screen.Rows[0]];
        await screen.SendToKsef();
        await screen.KsefSend.Send();
        Assert.Contains("nie będzie miała skutków prawnych", Assert.Single(asked));
        Assert.Empty(api.KsefSendRequests); Assert.Contains("Nie wysłano", screen.KsefSend.Status);

        screen.Confirm = _ => Task.FromResult(true);
        api.KsefCreate = _ => throw new HttpRequestException("brak połączenia");
        await screen.KsefSend.Send();
        Assert.Contains("nie wiadomo, czy zlecenie zostało zapisane", screen.KsefSend.Status);
        Assert.False(screen.KsefSend.CanSend); // najpierw ponowne sprawdzenie

        // Wysyłka bez rozstrzygnięcia: zakończenie wymaga opisu.
        api.KsefPreview = ids => new("Production", null, [], [.. ids.Select(id => new KsefSendRow(id, $"FV {id}/2026", null, "AAAAAAAAAAE=", "Faktura jest już wysyłana.", [], Item(id, "Sending", close: true, text: "Nie wiadomo jeszcze.")))]);
        // Odpytywanie w tle po zakończeniu widzi już stan zakończony — inaczej zdążyłoby przywrócić poprzedni.
        api.KsefStates = ids => [.. ids.Select(id => api.KsefClosed.Count == 0 ? Item(id, "Sending", close: true) : Item(id, "Cancelled"))];
        await screen.KsefSend.Check();
        var line = Assert.Single(screen.KsefSend.Lines);
        Assert.Equal((true, true, false, false), (line.CanClose, line.NeedsReason, line.IsProblem, line.CanSend));
        Assert.Contains("Nie wiadomo jeszcze", line.State);
        await screen.KsefSend.Close(line);
        Assert.Empty(api.KsefClosed);
        line.Reason = "Sprawdzono w Aplikacji Podatnika";
        await screen.KsefSend.Close(line);
        Assert.Equal((101, "Sprawdzono w Aplikacji Podatnika"), Assert.Single(api.KsefClosed));
        Assert.False(line.CanClose);

        // Zamknięty ekran kończy odpytywanie.
        model.CloseDocumentArea();
        await screen.KsefSend.Polling.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
