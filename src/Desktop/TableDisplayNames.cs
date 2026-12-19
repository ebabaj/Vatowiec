namespace Vatowiec.Desktop;

// Presentation only: persisted table IDs and the API contract remain unchanged.
public static class TableDisplayNames
{
    public static string For(string? tableId) => tableId switch
    {
        "Contractors" => "Kontrahenci",
        "Currencies" => "Waluty",
        "CurrencyRates" => "Kursy walut",
        "Documents" => "Dokumenty",
        "KsefInvoices" => "Faktury z KSeF",
        "Users" => "Użytkownicy",
        "VatImports" => "Importy JPK",
        "Declarations" => "Deklaracje",
        "SocialContributions" => "Składki ZUS",
        "IncomeTaxPeriods" => "Zaliczki na podatek dochodowy",
        "IncomeTaxAdjustments" => "Zaliczki — korekty i odliczenia",
        "IncomeTaxPayments" => "Zaliczki — wpłaty",
        "IncomeTaxUnpaid" => "Zaliczki — niezapłacone faktury (90 dni)",
        "IncomeTaxBases" => "Zaliczki — podstawa uproszczona",
        "IncomeTaxLosses" => "Zaliczki — straty z lat ubiegłych",
        "IncomeTaxHistory" => "Zaliczki — zapisane wersje",
        "KpirEntries" => "Księga przychodów i rozchodów",
        "KpirPendingDocuments" => "Dokumenty do ujęcia w księdze",
        "KpirInventories" => "Spisy z natury",
        "KpirInventoryItems" => "Pozycje spisu z natury",
        "RevenueEntries" => "Ewidencja przychodów",
        "RevenuePendingDocuments" => "Dokumenty do ujęcia w ewidencji przychodów",
        "LumpSumPeriods" => "Ryczałt",
        "LumpSumRates" => "Ryczałt — stawki",
        "LumpSumRents" => "Ryczałt — najem prywatny",
        "LumpSumAdjustments" => "Ryczałt — korekty i odliczenia",
        "LumpSumPayments" => "Ryczałt — wpłaty",
        "LumpSumHistory" => "Ryczałt — zapisane wersje",
        "VatSaleEntries" => "Ewidencja VAT sprzedaży",
        "VatPurchaseEntries" => "Ewidencja VAT zakupu",
        "VatPendingDocuments" => "Dokumenty do ujęcia w ewidencji VAT",
        "VatBadDebtCandidates" => "Złe długi — podpowiedzi korekt (90. dzień)",
        "ContractorAddresses" => "Adresy kontrahenta",
        "ContractorContacts" => "Kontakty kontrahenta",
        "ContractorBankAccounts" => "Rachunki kontrahenta",
        null => "",
        _ => "Tabela"
    };
}
