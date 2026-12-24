# ADR-072: rejestr wytworzonych deklaracji (JPK_V7M/V7K), status wysyłki i UPO

Data: 2026-12-11. **Status: PRZYJĘTY i wdrożony** (właściciel: „Według roku akceptuję, wdrażaj.”, 2026-12-11).
Decyzje właściciela — §3, wdrożenie — §4.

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
`JPK_V7M_2026-10_1.xml`, `…_1_UPO.xml`, `…_1_UPO.pdf`. JpkViewer przy V7K szuka pozostałych
miesięcy kwartału w tym samym katalogu — dlatego jeden katalog na firmę, bez podkatalogów na deklarację.

Podglądy HTML deklaracji i UPO są w podkatalogu `Podglądy`, pod nazwą pliku XML z początkiem jego skrótu SHA-256 (`JpkPreviews`, od
2026-12-24). Tylko w tym podkatalogu program sam nadpisuje i usuwa pliki HTML. Plik HTML obok XML mógł zapisać użytkownik, więc program go
nie otwiera, nie nadpisuje i nie usuwa. Podglądy zapisane tam przez wcześniejsze wersje zostają — można je usunąć ręcznie.

### 2.3 Wysyłka

Statusy Wysłany/Przetwarzany/Przyjęty zasila przyszły krok wysyłki (podpis, bramka MF, pobranie UPO) — osobny ADR.
Do tego czasu użytkownik wysyła plik innym programem i sam zmienia status oraz wpisuje numer referencyjny
(decyzja właściciela 2026-12-11).

### 2.4 Deklaracje wytworzone i wysłane poza Vatowcem

Decyzja właściciela (2026-12-11): **tabelę można uzupełnić deklaracjami wytworzonymi wcześniej i wysłanymi innymi
kanałami** („bardzo mi zależy”). Propozycja:

- „Dodaj deklarację z pliku”: użytkownik wskazuje plik XML JPK_V7M/V7K (także starsze wzory) i opcjonalnie UPO
  (XML, PDF). Program odczytuje z nagłówka formularz, wariant, okres, cel złożenia i datę wytworzenia, a z części
  deklaracyjnej kwotę do wpłaty i nadwyżkę do przeniesienia — według XSD danego wzoru; z UPO jego podstawowe dane.
  Pliki trafiają do magazynu plików (ADR-073) i do katalogu `Raporty\JPK`. Status i numer referencyjny — z UPO albo
  ręcznie.
- Taki wiersz ma znacznik „spoza Vatowca” i **nie zmienia ewidencji** (nie tworzy wierszy rejestru VAT). Ewidencję
  z pliku JPK zasila istniejący import (ADR-051, krok 5 ADR-069); przy tym imporcie program może zaproponować
  dopisanie pliku do tabeli deklaracji.
- Ten sam plik (ten sam skrót SHA-256) nie trafia do tabeli drugi raz.

## 3. Decyzje właściciela (2026-12-11)

1. Statusy i numer referencyjny do czasu wysyłki z Vatowca — ręcznie (§2.3).
2. Uzupełnianie tabeli deklaracjami spoza Vatowca (§2.4).
3. Kopia pliku XML i UPO **także w bazie**, nie tylko na dysku; właściciel rozważa **osobną bazę na pliki** (łatwiejsze
   usuwanie po 5 latach, rotacja baz przy dużym rozmiarze, kopie zapasowe) — propozycja w
   [ADR-073](ADR-073-magazyn-plikow-firmy.md). Tabela `tax.Declarations` nie trzyma treści pliku, tylko jego skrót.
4. Akceptacja i polecenie wdrożenia razem z ADR-073 (podział baz plików według roku) — „Według roku akceptuję,
   wdrażaj.”

## 4. Wdrożenie (2026-12-11)

- **Baza firmy:** migracja `DeclarationsAdr072` — `tax.Declarations` (kolumny §2.1 oraz rok bazy plików, skróty plików
  UPO, nadwyżka, znacznik „spoza Vatowca”, NIP, kod urzędu, nazwa programu z nagłówka), unikalny skrót pliku
  (filtrowany indeks), audyt w `audit.DocumentChanges` (`RecordType` `Declaration`). Status zapisany kodem tekstowym
  (`Created`, `Sent`, `Processing`, `Accepted`, `Rejected`, CHECK), nie `tinyint` z tabeli §2.1 — czytelny w SQL i audycie.
- **Odczyt pliku JPK:** `JpkDeclarationReader` (Core.Application) — nagłówek, `Podmiot1/NIP`, `P_39`, `P_51`, `P_53`,
  `P_62`; błędy po polsku. Numer w tabeli: `{formularz}/{rok}/{miesiąc}/{kolejny}` (do zmiany w komórce).
- **API** (`DeclarationEndpoints`, prawa jak dokumenty — `ViewDocuments`, zapis `EditDocuments`, CSRF): lista, dodanie
  z pliku (idempotentne, `OperationKind` `Declaration`, ten sam skrót → 409 `declaration_duplicate`), zmiana pola
  w komórce z wartością widzianą (409 `declaration_field_conflict`), dołączenie UPO (XML/PDF, z wersją wiersza),
  usunięcie tylko niewysłanej (409 `declaration_sent`), pobranie pliku. Plik najpierw trafia do bazy plików roku
  (ADR-073), potem wiersz do bazy firmy. Brak bazy plików roku → API zleca jej założenie usłudze Operations
  i odpowiada 409 `file_store_pending` — klient ponawia.
- **Program:** RAPORTY → Deklaracje (`DeclarationsView`/`DeclarationsViewModel`) — wspólna tabela z edycją w komórkach
  (status, numer referencyjny, daty, dane UPO, ścieżka, komputer, uwagi), „Dodaj z pliku…” (kopia w
  `Dokumenty\[Firma]\Raporty\JPK`, podgląd HTML przez JpkViewer, gdy jest zainstalowany), „Dołącz UPO…” (kopia
  `<nazwa>_UPO.xml/.pdf` obok pliku deklaracji), „Pokaż deklarację/UPO” (z dysku, a gdy pliku tu nie ma — z bazy),
  „Usuń niewysłaną”.
- **Usunięcie niewysłanej kasuje jej pliki na dysku** (polecenie właściciela 2026-12-11): plik XML
  — wyłącznie w katalogu `Dokumenty\[Firma]\Raporty\JPK` i wyłącznie plik o skrócie SHA-256 tej deklaracji; plik spoza
  katalogu albo o innej treści zostaje — oraz jej podgląd z podkatalogu `Podglądy` (rozpoznany po skrócie w nazwie). Tak samo przy zastąpieniu niewysłanego pliku w oknie „Plik JPK_VAT” (ADR-075) — tylko dla deklaracji, których po
  zapisie nie ma już w tabeli. Kopia w bazie plików na serwerze zostaje (ADR-073, pliki niezmienne).
  `DeclarationsViewModel.RemoveLocalFiles`.
- **Nazwy i położenie plików** (uzupełnienie 2026-12-24): jedna reguła serwera i programu w `DeclarationFileNames`
  (SharedContracts). Nazwa UPO jest zwykłą nazwą, rozszerzenie wynika z rodzaju pliku, a treść musi być plikiem PDF albo XML;
  ścieżka pliku deklaracji — pełna ścieżka pliku XML. Program zapisuje i otwiera pliki z katalogu `Raporty\JPK`, a spoza
  niego tylko plik XML z dysku komputera o skrócie SHA-256 deklaracji.
- **UPO z bramki MF** (uzupełnienie 2026-12-11): status i UPO pobiera sama usługa Operations po numerze referencyjnym —
  [ADR-074](ADR-074-status-i-upo-z-bramki-jpk.md).
- **Czego nie zrobiono:** Podpowiedź dopisania pliku przy imporcie JPK_V7 (§2.4) i wytwarzanie
  JPK przez Vatowiec — osobne kroki.

**Plik na dysku musi być plikiem deklaracji (2026-12-24):** program otwiera i wysyła plik lokalny tylko wtedy, gdy jego SHA-256
zgadza się z deklaracją. Plik o tej samej nazwie i innej treści zostaje, a właściwy zapisuje się obok z numerem, np. „(2)”
(`GeneratedJpk.SaveBeside`, `Existing`). Podgląd HTML powstaje od nowa przy każdym otwarciu (`JpkViewerRunner.Render`), bo ani nazwa, ani
czas zapisu zastanego pliku nie potwierdzają, że dotyczy tej deklaracji. JpkViewer dostaje kopię pliku w katalogu
tymczasowym, a przy V7K także pozostałe pliki V7K z katalogu deklaracji; gotowy podgląd trafia do `Podglądy`. Nieudana próba nie usuwa
niczego i otwiera się XML. Plik bez zapisanego skrótu program pobiera z bazy. Nazwę nowego
pliku zajmuje samo jego utworzenie, więc dwa okna programu nie zapiszą do tego samego.
