using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-050: wersje nazwy z dokumentów importu i opis danych strony na dzień dokumentu.
public sealed class ContractorNameDocumentTests
{
    [Fact]
    public void Versions_FollowDocumentDates_FirstFromAlways_SkipsRepeatsAndSameDayConflicts()
    {
        var versions = ContractorHistory.Versions([
            ("Nowa  Nazwa S.A.", new DateOnly(2026, 6, 10)),
            ("Stara Nazwa", new DateOnly(2026, 3, 1)),
            ("Stara Nazwa ", new DateOnly(2026, 4, 1)),
            ("Nowa Nazwa S.A.", new DateOnly(2026, 7, 1)),
            ("Inna tego samego dnia", new DateOnly(2026, 6, 10)),
            ("Bez daty", null),
            ("", new DateOnly(2026, 8, 1)),
            ("Powrót do starej", new DateOnly(2026, 9, 1))
        ]);
        Assert.Equal(new (DateOnly, string)[]
        {
            (ContractorName.Always, "Bez daty"),
            (new DateOnly(2026, 3, 1), "Stara Nazwa"),
            (new DateOnly(2026, 6, 10), "Nowa Nazwa S.A."),
            (new DateOnly(2026, 9, 1), "Powrót do starej")
        }, versions);
        Assert.Empty(ContractorHistory.Versions([(null, new DateOnly(2026, 1, 1))]));
        Assert.Equal(512, ContractorHistory.Versions([(new string('A', 600), null)])[0].Name.Length);
    }

    [Fact]
    public void PartyView_DescribesNameAndAddresses()
    {
        Assert.Equal("Nowa S.A. · ul. Długa 1, 00-001 Warszawa, PL · do korespondencji: skr. 5",
            new DocumentPartyView(5, "Nowa S.A.", "ul. Długa 1, 00-001 Warszawa, PL", "skr. 5").ToString());
        Assert.Equal("Kontrahent nr 7", new DocumentPartyView(7, null, null, null).ToString());
    }
}
