using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 krok 6: szczegóły dokumentu i miesiące na ekranach Faktury z KSeF, Rejestry VAT, księga i ewidencja przychodów (dane fikcyjne).
public sealed class LinkedDocumentDesktopTests
{
    static LinkedDocumentDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static DocumentListItem Item(int id, string number) => new(id, 1, "FS", "Sale", number, null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");
    private static DocumentResponse Content(int id, string number) => new(id, WorkspaceTestApi.A,
        new DocumentData(new DocumentHeaderData(1, Number: number, IssueDate: new(2026, 11, 2), CurrencyCode: "PLN"),
            Lines: [new(1, Name: "Usługa " + id, NetAmount: 100m, VatAmount: 23m, VatRateId: 1)], VatSummaries: [new(1, 1, 100m, 23m)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
    { LineIds = [id * 10] };
    internal static VatEntryTableItem Entry(int id, int document) => new(id, document, "Sale", 1, "Sprzedaż", 202611, id, null, "FS", "FV " + document, null, null, null,
        null, null, "Regular", true, null, false, null, "v" + id, [new("K_19", 100)], [], 23);

    private static async Task<(MainViewModel Model, WorkspaceTestApi Api)> Open()
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            DocumentList = [Item(7, "FV 7"), Item(9, "FV 9")],
            DocumentContents = new() { [7] = Content(7, "FV 7"), [9] = Content(9, "FV 9") },
            VatEntryRows = [Entry(1, 7), Entry(2, 9)]
        };
        return (await TableViewTests.Open(api), api);
    }

    private static async Task Settled(LinkedDocumentViewModel linked) { await linked.Loading; await linked.Refreshing; await linked.ListRefreshing; }

    [Fact]
    public async Task VatRegister_ShowsDocumentOfRow_SavesCell_KeepsRow_AndUndoes()
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenVatRegisters();
        var (screen, linked) = (model.VatRegisters!, model.VatRegisters!.Linked!);
        screen.Current = screen.Rows[0];
        screen.Current = screen.Rows[1]; // szybkie przejście: wczytuje się tylko ostatni
        await Settled(linked);
        Assert.Equal((9, "Usługa 9"), (linked.Details.Document!.Id, linked.Details.Lines[0].Cell("Name")));
        Assert.Same(model.ActiveDetails, linked.Details);

        var searches = api.VatEntrySearches.Count;
        api.VatEntryRows = [Entry(1, 7), Entry(2, 9) with { Notes = "zmieniony", RowVersion = "nowa" }];
        await linked.Details.Write(linked.Details.Lines[0], "Name", "Inna nazwa", null);
        await Settled(linked);
        Assert.Equal("Line.Name", Assert.Single(Assert.Single(api.DocumentPatches).Changes).Field);
        Assert.True(api.VatEntrySearches.Count > searches); // lista odświeżyła się w tle
        Assert.Equal((2, "nowa"), (screen.Current!.Item.Id, screen.Current.Item.RowVersion));
        Assert.Equal("Inna nazwa", linked.Details.Lines[0].Cell("Name"));

        Assert.True(model.CanUndoLinked);
        await model.UndoLinked();
        await Settled(linked);
        Assert.Equal("Usługa 9", linked.Details.Lines[0].Cell("Name"));
        Assert.False(model.CanUndoLinked);
    }

    [Fact]
    public async Task RejectedValue_AsksBeforeOtherDocument_AndBeforeLeavingScreen()
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenVatRegisters();
        var (screen, linked) = (model.VatRegisters!, model.VatRegisters!.Linked!);
        screen.Current = screen.Rows[0]; await Settled(linked);
        await linked.Details.Write(linked.Details.Lines[0], "NetAmount", "abc", null);
        Assert.True(linked.HasDraft);
        screen.Current = screen.Rows[1];
        Assert.True(model.DiscardPrompt);
        Assert.Equal(1, screen.Current!.Item.Id);
        model.KeepEditing();
        await model.OpenKsef();
        Assert.True(model.DiscardPrompt); Assert.False(model.IsKsefScreen);
        model.KeepEditing();
        screen.Current = screen.Rows[1];
        model.ConfirmDiscard();
        await Settled(linked);
        Assert.Equal((2, 9), (screen.Current!.Item.Id, linked.Details.Document!.Id));
        Assert.False(linked.HasPending);
        Assert.Empty(api.DocumentPatches);
    }

    [Fact]
    public async Task VatPending_DocumentLeavesListAfterChange_DetailsStay_TicksStay_MonthsCount()
    {
        var (model, api) = await Open();
        using var _m = model;
        VatPendingDocument Waiting(int id) => new(id, "FS", "FV " + id, null, null, null, null, null, "None", 0, 0);
        api.VatPendingRows = [Waiting(7), Waiting(9)];
        api.PendingMonths = [new(202611, 2, 2)];
        await model.OpenVatRegisters();
        var (screen, linked) = (model.VatRegisters!, model.VatRegisters!.Linked!);
        screen.ShowPending = true;
        await screen.MonthCounting;
        Assert.Equal(api.PendingMonths, screen.MonthCounts);
        screen.PendingRows[1].Selected = true;
        screen.CurrentPending = screen.PendingRows[0]; await Settled(linked);
        api.VatPendingRows = [Waiting(9)];
        await linked.Details.Write(linked.Details.Lines[0], "Name", "Inna nazwa", null);
        await Settled(linked);
        Assert.True(Assert.Single(screen.PendingRows).Selected);
        Assert.Null(screen.CurrentPending);
        Assert.Equal(7, linked.Details.Document!.Id); // szczegóły zostają, dopóki nie wybierze się innego wiersza
        screen.ShowPending = false;
        Assert.Null(linked.Details.Document); // inny widok bez zaznaczenia
    }

    [Fact]
    public async Task Ksef_DescribesInvoiceOutsideDocuments_ShowsXmlInDetails_AndReturnsFromDocument()
    {
        var (model, api) = await Open();
        using var _m = model;
        api.PendingMonths = [new(209901, 2, 1)];
        await model.OpenKsef();
        var (screen, linked) = (model.Ksef!, model.Ksef!.Linked!);
        await screen.MonthCounting;
        Assert.Equal(1, Assert.Single(screen.MonthCounts).Incomplete);
        screen.Current = screen.Rows[1];
        Assert.Equal("FZ 9/2099", linked.Details.Title);
        Assert.Contains("nie ma jeszcze w dokumentach", linked.Details.EmptyText);
        Assert.Contains("Dostawca fikcyjny", linked.Details.EmptyText);
        await screen.ShowXml();
        Assert.False(screen.ShowsDocument);
        screen.Current = screen.Rows[0];
        Assert.True(screen.ShowsDocument); // oryginał dotyczył poprzedniej faktury
        await Settled(linked);
        Assert.Equal(7, linked.Details.Document!.Id);

        screen.Rows[1].Selected = true;
        await model.OpenDocumentFromKsef(7);
        Assert.True(model.IsDocumentFromKsef);
        Assert.Contains(model.DocumentOperations, x => x.Label == "Wróć do faktur z KSeF (Esc)");
        model.CloseDocumentEditor();
        await Settled(linked);
        Assert.Same(screen, model.Ksef);
        Assert.Equal((11, true), (screen.Current!.Item.Id, screen.Rows[1].Selected));
        // Po powrocie zapis z komórki szczegółów działa dalej.
        await linked.Details.Write(linked.Details.Lines[0], "Name", "Po powrocie", null);
        Assert.Single(api.DocumentPatches);
    }

    [Fact]
    public async Task Kpir_ShowsDocument_AndNoDetailsForInventories()
    {
        var (model, api) = await Open();
        using var _m = model;
        KpirEntryItem Row(int id, int document) => new(id, document, new KpirEntryDraft(202611, new DateOnly(2026, 11, 28), ProofNumber: "D " + id), "v" + id, id, "FS");
        api.KpirRows = [Row(1, 7), Row(2, 9)];
        api.PendingMonths = [new(202611, 4, 4)];
        await model.OpenKpir();
        var (screen, linked) = (model.Kpir!, model.Kpir!.Linked!);
        await screen.MonthCounting;
        Assert.Equal(4, Assert.Single(screen.MonthCounts).Incomplete);
        screen.Current = screen.Rows[0]; await Settled(linked);
        Assert.Equal(7, linked.Details.Document!.Id);
        api.KpirRows = [Row(1, 7), Row(2, 9), Row(3, 9)];
        await linked.Details.Write(linked.Details.Lines[0], "Name", "Inna nazwa", null);
        await Settled(linked);
        Assert.Equal((3, 1), (screen.Rows.Length, screen.Current!.Item.Id));
        Assert.True(screen.ShowsDetails);
        screen.View = KpirViewModel.Views[2];
        Assert.False(screen.ShowsDetails);
    }

    [Fact]
    public async Task Revenue_EntryWithoutDocument_IsDescribed()
    {
        var (model, api) = await Open();
        using var _m = model;
        api.RevenueRows = [new(1, null, new RevenueEntryDraft(202611, new DateOnly(2026, 11, 28), [new(8.5m, 100)], new DateOnly(2026, 12, 1), ProofNumber: "RF 11"), "v1", 1),
            new(2, 9, new RevenueEntryDraft(202611, new DateOnly(2026, 11, 29), [new(8.5m, 100)], new DateOnly(2026, 12, 1), ProofNumber: "FV 9"), "v2", 2)];
        await model.OpenRevenue();
        var (screen, linked) = (model.Revenue!, model.Revenue!.Linked!);
        screen.Current = screen.Rows[1]; await Settled(linked);
        Assert.Equal(9, linked.Details.Document!.Id);
        screen.Current = screen.Rows[0];
        Assert.Equal(("Wpis bez dokumentu", true), (linked.Details.Title, linked.Details.HasEmptyText));
    }

    [Fact]
    public async Task DetailsShare_IsRememberedPerScreen()
    {
        var (model, _) = await Open();
        using var _m = model;
        model.KsefDetailsShare = 60;
        Assert.Equal((60, DetailsShare.Default), (model.KsefDetailsShare, model.KpirDetailsShare));
    }
}
