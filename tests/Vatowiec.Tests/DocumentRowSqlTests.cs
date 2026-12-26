using System.Net;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// ADR-092 §11.19: dokument dodany jako wiersz listy i wypełniony polami tabeli, bez formularza — razem z ewidencją VAT i księgą (dane fikcyjne).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentRowSqlTests
{
    private static async Task<(int Seller, int Buyer)> Roles(Fixture f) =>
        ((await f.Db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Seller")).Id, (await f.Db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Buyer")).Id);

    [PreservedVatSqlFact]
    public async Task PurchaseTypedInRow_GoesToVatRegisterAndLedger()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Linear);
        var (seller, buyer) = await Roles(f);
        var id = (await f.Create(new(new DocumentHeaderData(f.Purchase), Parties: [new(buyer, 0)]))).Id;
        await f.Patch(id, DocumentFields.Number, "FIX-WIERSZ/1", null);
        await f.Patch(id, DocumentFields.IssueDate, "2099-03-05", null);
        // Kategoria księgowa wybrana przed kwotami: wpis powstanie dopiero, gdy da się go wyliczyć.
        var early = await f.Patch(id, DocumentFields.AccountingCategory, f.CostBook, null);
        Assert.False(early.Item.InLedger);
        var gross = await f.Patch(id, DocumentFields.TotalAmount, "123", null);
        Assert.Equal((123m, (decimal?)null, 1), (gross.Item.TotalAmount, gross.Item.NetTotal, gross.Item.LineCount));
        var rate = await f.Patch(id, DocumentFields.VatRate, f.Rate, null);
        Assert.Equal((100m, 23m, 123m, "23"), (rate.Item.NetTotal, rate.Item.VatTotal, rate.Item.TotalAmount, rate.Item.VatRate));
        Assert.Equal(f.Rate.ToString(), rate.Item.VatRateIds);
        await f.Patch(id, DocumentFields.VatCategory, f.Kr, null);
        var register = (await f.Db.VatRegisters.AsNoTracking().Where(x => x.Kind == "Purchase" && x.IsActive).OrderBy(x => x.Id).FirstAsync()).Id;
        var entered = await f.Patch(id, DocumentFields.VatRegister, register, null);
        Assert.True(entered.Item.InVatRegister);
        Assert.True(entered.Item.InLedger, string.Join(" ", entered.Messages));
        var cost = await f.Db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == id);
        Assert.Equal(209903, cost.Period);
        // Poprawiona kwota przechodzi do ewidencji i księgi.
        var changed = await f.Patch(id, DocumentFields.NetTotal, "200", "100");
        Assert.Equal((200m, 46m, 246m), (changed.Item.NetTotal, changed.Item.VatTotal, changed.Item.TotalAmount));
        Assert.Contains("=200.00", await f.Amounts(id));
        await f.Refused(id, "document_field_conflict", DocumentFields.NetTotal, "300", "100");
        // W ewidencji rodzaj nie zmienia już kierunku; „Cofnij” przywraca kwoty.
        await f.Refused(id, "document_field_form", DocumentFields.Kind, f.Sale, f.Purchase);
        Assert.Equal(123m, (await f.Undo(id, changed.Undo!)).Item.TotalAmount);
    }

    [PreservedVatSqlFact]
    public async Task KindOfOtherDirection_TurnsParties_AndLateDateEntersLedger()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Linear);
        var (seller, buyer) = await Roles(f);
        var id = (await f.Create(new(new DocumentHeaderData(f.Purchase), Parties: [new(buyer, 0)]))).Id;
        Assert.Equal("Sale", (await f.Patch(id, DocumentFields.Kind, f.Sale, f.Purchase)).Item.Direction);
        Assert.Equal(seller, (await f.Db.DocumentParties.AsNoTracking().SingleAsync(x => x.DocumentId == id)).PartyRoleId);
        await f.Patch(id, DocumentFields.NetTotal, "100", null);
        await f.Patch(id, DocumentFields.VatRate, f.Rate, null);
        await f.Patch(id, DocumentFields.VatCategory, f.Kr, null);
        Assert.False((await f.Patch(id, DocumentFields.AccountingCategory, f.SalesBook, null)).Item.InLedger);
        var dated = await f.Patch(id, DocumentFields.IssueDate, "2099-03-05", null);
        Assert.True(dated.Item.InLedger, string.Join(" ", dated.Messages));
        // Kwoty kilku pozycji zmienia się w pozycjach; faktury z KSeF — wcale.
        var many = await f.Create(f.Data(f.Sale, new(2099, 3, 6), null, f.Line(1, 100, 23), f.Line(2, 50, 11.5m)));
        await f.Refused(many.Id, DocumentListAmounts.Code, DocumentFields.NetTotal, "10", "150");
        var ksef = await f.Create(f.Data(f.Sale, new(2099, 3, 7), "1111111111-20990307-ABCDEF123456-01"));
        await f.Refused(ksef.Id, "document_in_ksef", DocumentFields.TotalAmount, "10", null);
    }
}
