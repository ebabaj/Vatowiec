# ADR-072: rejestr wytworzonych deklaracji (JPK_V7M/V7K), status wysyłki i UPO

Data: 2026-12-11. **Status: PROPOZYCJA** (do akceptacji właściciela; bez migracji).

Powiązane: ADR-067 (forma JPK, urzędy skarbowe, `Podmiot1`), ADR-069 (ewidencja VAT, Lp. przez `VatJpkOrder`,
oznaczenia KSeF utrwalane przy złożeniu), AGENTS.md „Raporty i pliki JPK” (pliki w `Dokumenty\[Firma]\Raporty\JPK`,
podgląd HTML z JpkViewer), AGENTS.md §4 (wyliczenie oddzielone od podpisu, wysyłki i UPO).

## 1. Polecenie właściciela (2026-12-11)

> W Vatowcu chcę mieć oddzielną tabelę z wygenerowanymi deklaracjami. W tabeli ma być zapisany numer/skrót dokumentu,
> ścieżka do pliku i status: wysłany, przetwarzany, jest UPO. Podstawowe dane z UPO też zapisuj w tej tabeli, a sam
> plik XML i PDF w katalogu z deklaracją.

## 2. Propozycja

### 2.1 Tabela `tax.Declarations` w bazie firmy

Jedna tabela na wszystkie deklaracje firmy — teraz JPK_V7M/V7K, później inne formularze bez nowej tabeli. Jeden wiersz
= jeden wytworzony plik (złożenie albo korekta). Baza firmy, bo deklaracja jest dokumentem firmy (ADR-048: w System
tylko dane wspólne).

| Kolumna | Typ | Null | Znaczenie |
|---|---|---|---|
| `Id` | int IDENTITY | nie | klucz |
| `FormCode` | varchar(30) | nie | kod formularza (`JPK_V7M`, `JPK_V7K`) — „czym jest wiersz” |
| `FormVariant` | varchar(30) | tak | wariant/wersja schemy z pliku (np. `3`, `1-0E`) |
| `Period` | char(6) | tak | miesiąc RRRRMM pliku (V7K: miesiąc pliku, kwartał wynika z miesiąca) |
| `Purpose` | tinyint | tak | cel złożenia z pliku: złożenie / korekta |
| `DocumentNumber` | nvarchar(60) | tak | numer deklaracji w Vatowcu, np. `JPK_V7M/2026/10/1` (kolejne pliki tego okresu) |
| `FileName` | nvarchar(260) | tak | nazwa pliku XML |
| `FilePath` | nvarchar(1000) | tak | pełna ścieżka zapisu XML |
| `ComputerName` | nvarchar(100) | tak | komputer, na którym zapisano plik (ścieżka dotyczy tego komputera) |
| `FileSha256` | binary(32) | tak | skrót SHA-256 pliku XML — „skrót dokumentu” |
| `FileSize` | bigint | tak | rozmiar pliku |
| `CreatedAtUtc` | datetime2 | nie | czas wytworzenia (= `DataWytworzeniaJPK`) |
| `CreatedById` / `CreatedByName` | jak w audycie | nie | trwały aktor (AGENTS §3 pkt 9) |
| `Status` | tinyint | nie | Wytworzony, Wysłany, Przetwarzany, Przyjęty (jest UPO), Odrzucony |
| `StatusChangedAtUtc` | datetime2 | tak | czas ostatniej zmiany statusu |
| `ReferenceNumber` | nvarchar(100) | tak | numer referencyjny nadany przy wysyłce |
| `SentAtUtc` | datetime2 | tak | czas wysyłki |
| `GatewayStatusCode` / `GatewayStatusText` | int / nvarchar(1000) | tak | ostatni kod i opis statusu z bramki MF, bez interpretacji |
| `UpoReceivedAtUtc` | datetime2 | tak | kiedy pobrano UPO |
| `UpoReceiptDate` | datetimeoffset | tak | data i czas wpływu dokumentu według UPO |
| `UpoReferenceNumber` | nvarchar(100) | tak | numer referencyjny z UPO |
| `UpoDocumentHash` | nvarchar(200) | tak | skrót dokumentu zapisany w UPO (do porównania z `FileSha256`) |
| `UpoTaxOfficeCode` | char(4) | tak | kod urzędu z UPO |
| `UpoFileName` / `UpoPdfFileName` | nvarchar(260) | tak | nazwy plików UPO (XML, PDF) w katalogu deklaracji |
| `TaxDue` / `CarryForward` | decimal(18,2) | tak | kwota do wpłaty i nadwyżka do przeniesienia z części deklaracyjnej — źródło podpowiedzi „nadwyżki z poprzedniej deklaracji” w kolejnym okresie |
| `Notes` | nvarchar(2000) | tak | uwagi użytkownika |
| `RowVersion` | rowversion | nie | współbieżność |

Dokładne elementy UPO i kody statusów bramki — według oficjalnych XSD/dokumentacji MF przy kroku wysyłki (AGENTS §4:
nie zgadujemy); kolumny UPO powyżej to zakres „podstawowych danych”, nie mapa pól.

Zmiany wiersza z audytem (`audit.DocumentChanges`, `RecordType` `Declaration`). Wiersza wysłanego (Wysłany i dalej)
nie usuwa się ani nie zmienia mu pliku; plik „Wytworzony” (niewysłany) można usunąć z listy. Powiązanie z wierszami
ewidencji (Lp. w pliku, ADR-069 §8) — tabela pomocnicza projektowana razem z generatorem.

### 2.2 Pliki w katalogu deklaracji

Katalog `Dokumenty\[Firma]\Raporty\JPK`; wszystkie pliki jednej deklaracji mają wspólny początek nazwy, np.
`JPK_V7M_2026-10_1.xml`, `…_1.html` (JpkViewer), `…_1_UPO.xml`, `…_1_UPO.pdf`. JpkViewer przy V7K szuka pozostałych
miesięcy kwartału w tym samym katalogu — dlatego jeden katalog na firmę, bez podkatalogów na deklarację.

### 2.3 Wysyłka

Statusy Wysłany/Przetwarzany/Przyjęty zasila przyszły krok wysyłki (podpis, bramka MF, pobranie UPO) — osobny ADR.
Do tego czasu użytkownik wysyła plik innym programem i może sam zmienić status oraz wpisać numer referencyjny.

## 3. Otwarte pytania do właściciela

1. Ścieżka do pliku dotyczy jednego komputera, a tabela jest wspólna dla wszystkich stanowisk firmy. Czy kopia pliku
   XML (i UPO) ma być również w bazie firmy (dostęp z innych komputerów, kopia zapasowa firmy), czy tylko na dysku?
