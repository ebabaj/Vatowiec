# ADR-065: wizualizacja PDF dokumentów — plik FA(3) z tabel albo oryginał z KSeF

Data: 2026-12-07. **Status: PRZYJĘTY przez właściciela 2026-12-07, wdrożony** (DOKUMENTY —
lista i formularz dokumentu).

Powiązane: ADR-064 (generator MF `ksef-pdf.exe`, link KOD I), ADR-049 (tabele dokumentów,
mapa pól FA(3) w pkt 3.11), ADR-050 (dane stron na dzień dokumentu), ADR-055 (skrzynka KSeF,
oryginał XML w `ksef.Invoices`), wymagania KSEF-002, KSEF-006.

## 1. Polecenie właściciela (2026-12-07)

> Dodaj generowanie PDF do Dokumentów. Pozwól wyświetlić wizualizację dla każdego dokumentu,
> który ma wystarczającą ilość danych, żeby zostać wypchniętym do KSeF. Korzystaj tylko
> z danych, które mamy w tabelach dokumentów, a jeżeli dokument został pobrany z KSeF,
> wyświetl oryginał, ale koniecznie o tym poinformuj — informacja ma być dyskretna. Żadnych
> dodatkowych zatwierdzeń dla użytkownika.

## 2. Decyzje

1. **Dwa źródła wizualizacji, wybierane przez serwer:**
   - dokument powiązany ze skrzynką KSeF (`ksef.Invoices.DocumentId`), która ma oryginał XML,
     albo — bez powiązania — dokument, którego numer KSeF z nagłówka ma faktura w skrzynce (uzupełnienie
     2026-12-07) — **oryginał z KSeF**, z numerem KSeF i kodem QR, dokładnie jak w skrzynce (ADR-064);
   - pozostałe dokumenty — **plik FA(3) zbudowany wyłącznie z tabel dokumentów**
     (`doc.*`, `ref.*`, kartoteka kontrahentów), **zawsze bez kodu QR**; numer KSeF z nagłówka
     dokumentu (np. z FakturaXL), jeśli jest, trafia do nagłówka wizualizacji (pkt 6).
2. **„Wystarczająca ilość danych do wysłania do KSeF” = plik FA(3) zbudowany z tabel jest
   zgodny z oficjalnym schematem XSD MF** i nie brakuje w nim danych, które wzór wymaga
   (sprzedawca z polskim NIP i adresem, nabywca, P_1, P_2, P_15, adnotacje, poprawne pola
   VAT itd.). Przycisk jest nieaktywny, a dymek podaje braki po polsku (do 8 pozycji).
   Zgodność ze schematem nie jest dowodem poprawności podatkowej (AGENTS.md §4); nie
   sprawdzamy też zgodności kwot — dokument zapisany z błędem wystawcy (ADR-049) zostanie
   pokazany tak, jak go zapisano.
3. **Informacja o oryginale z KSeF — dyskretna, bez okien i potwierdzeń:** komunikat na pasku
   stanu „Wizualizacja oryginału faktury z KSeF (numer).”, dymek przycisku i nazwa pliku PDF
   równa numerowi KSeF. Wizualizacja z tabel ma komunikat „Wizualizacja z danych dokumentu
   (wzór FA(3), bez numeru KSeF i kodu QR).”
4. **Bez dodatkowych zatwierdzeń.** Formularz ze zmianami niezapisanymi pokazuje wersję
   zapisaną w bazie i mówi o tym w komunikacie („Niezapisane zmiany formularza nie są w niej
   uwzględnione.”) — nie pytamy o zapis. Nowy, niezapisany dokument nie ma wizualizacji
   (dymek: „Zapisz dokument, żeby zobaczyć wizualizację.”).
5. **Generator MF bez zmian kodu (ADR-064).** Nakładka `tools/ksef-pdf/cli.ts` przyjmuje
   `--ksef-number` sam albo z `--qr-url` (link bez numeru — odmowa); bez numeru generator MF
   rysuje fakturę bez numeru KSeF w nagłówku, bez linku — bez kodu QR.
6. **Numer KSeF bez kodu QR (uzupełnienie po pytaniu właściciela 2026-12-07).** Link KOD I zawiera
   SHA-256 dokładnie tego pliku, który przyjął KSeF. Plik zbudowany z tabel ma inne bajty (inna data
   wytworzenia, `SystemInfo`, formatowanie, kolejność i zakres pól), więc kod QR z jego skrótu wskazywałby
   fakturę, której w KSeF nie ma — weryfikacja kończyłaby się błędem. Dlatego numer KSeF z dokumentu tak,
   kod QR wyłącznie z oryginału. Komunikat: „… numer KSeF {nr} z dokumentu, bez kodu QR — brak oryginału
   z KSeF w skrzynce.” Oryginał z kodem QR pojawi się, gdy faktura zostanie pobrana do skrzynki KSeF.
7. **Znak wodny na każdym PDF z tabel (decyzja właściciela 2026-12-07)** — żeby wizualizacji z danych VATowca
   nie pomylić z oryginałem z KSeF ani nie przekazać jej jako faktury z KSeF: dokument bez numeru KSeF —
   „WERSJA ROBOCZA”; dokument z numerem KSeF bez oryginału w skrzynce (faktura już jest w KSeF, np. z FakturaXL) —
   „KOPIA — NIE ORYGINAŁ Z KSeF” (`DocumentPdfWatermarks`). Oryginał z KSeF — bez znaku. Znak rysuje wbudowana opcja
   generatora MF (`watermark`: jasnoszary, 20% krycia, ukośnie przez stronę); nakładka przekazuje ją parametrem
   `--watermark`, kodu MF nie zmieniamy. Rozważano też blokadę PDF dokumentu z numerem KSeF bez oryginału —
   właściciel wybrał kopię ze znakiem wodnym.
## 3. Rozwiązanie

### 3.1. Budowa FA(3) z tabel — `KsefFaWriter` (Core.Application)

- Wejście: rekordy `FaDocument`/`FaDictionaries` (bez EF i HTTP), wyjście: `FaBuildResult`
  — bajty XML (UTF-8 bez BOM) albo lista braków po polsku.
- Mapa tabel na elementy według ADR-049 pkt 3.11 i edytowalnych słowników firmy:
  `ref.DocumentKinds.InvoiceKind` (rodzaj faktury; pusty = dokument nie jest fakturą FA(3)),
  `ref.VatFaMappings` (pola P_13/P_14, stawka P_12, adnotacje; tylko wersja schematu pusta albo
  „FA(3)”), `ref.DocumentDescriptionKinds.FaField` (adnotacje, DodatkowyOpis, stopka, skonto…),
  `ref.DocumentPartyRoles.FaElement/FaRoleCode` (Podmiot1/2/3, PodmiotUpowazniony),
  `PaymentMethods.FaPaymentForm`. Słowniki edytuje użytkownik — kod nie zgaduje pól.
- Strony: nazwa i adres z historii kartoteki na dzień wystawienia (ADR-050), strony faktury
  korygowanej (Podmiot1K/2K) — na dzień faktury korygowanej. Adres: rejestrowy (rodzaj 1),
  korespondencyjny (rodzaj 2) jako AdresKoresp.
- Puste pola powiązań (numer, data, numer KSeF faktury korygowanej itp.) uzupełniamy
  z dokumentu powiązanego w tej samej bazie.
- Nieobsługiwane części wzoru (Zalacznik, NoweSrodkiTransportu, Transport) zgłaszamy jako
  brak — nie pomijamy ich po cichu.
- Kontrola: oficjalne XSD FA(3) (`http://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd`
  z importami StrukturyDanych/ElementarneTypyDanych/KodyKrajow v10-0E) są zasobami
  wbudowanymi w `Vatowiec.Core.Application` (`Schemas/FA3`, skróty SHA-256 w README) i
  rozwiązywane wyłącznie lokalnie — bez pobierania z sieci. Pliki są bajtowo zgodne
  z publikacją MF (`.gitattributes`: `-text`). Niezgodność ze schematem trafia na listę
  braków ze ścieżką elementu (`KsefFaSchema.Validate`).
- `DataWytworzeniaFa` — czas utworzenia pliku, `SystemInfo` — „VATowiec” (generator MF
  pokazuje to w stopce).

### 3.2. API

- `GET /api/v1/companies/{companyId}/documents/{documentId}/pdf-check` — `DocumentPdfCheck`:
  dostępność, źródło (`ksef`/`document`), numer KSeF, lista braków. Prawo `ViewDocuments`.
- `GET …/documents/{documentId}/pdf` — PDF; nagłówek `X-Vatowiec-Pdf-Source: ksef|document`.
  Błędy: 404 `document_not_found`, 422 `document_pdf_incomplete` (z listą `problems`),
  503 `ksef_pdf_unavailable`, 422 `ksef_pdf_failed`; oryginał z KSeF — jak w ADR-064.
- Nic nie zapisujemy: ani XML, ani PDF, ani wpisów historii (to odczyt).
- Zapytania: `DocumentFaSource` (Api) czyta dokument, słowniki, kursy, powiązania,
  strony i rachunki osobnymi zapytaniami bazy firmy; bez bazy systemowej.

### 3.3. Klient

- Przycisk „Wizualizacja PDF” na liście dokumentów (wskazany wiersz) i w formularzu (otwarty,
  zapisany dokument). Stan przycisku pochodzi z `pdf-check`, wysyłanego 250 ms po zmianie
  wiersza (przewijanie strzałkami nie odpytuje serwera o każdy mijany wiersz), po zapisie
  i po otwarciu dokumentu.
- Plik: `DocumentTempFiles` (ADR-064) — katalog tymczasowy uruchomienia, sprzątany z danymi
  firmy; nazwa: numer KSeF (oryginał) albo numer dokumentu.

## 4. Konsekwencje

- Wizualizacja z tabel pokazuje, jak faktura wyglądałaby po wysłaniu do KSeF (ten sam
  generator MF), więc jest też praktyczną kontrolą kompletności danych przed przyszłą wysyłką
  (KSEF-002). Sam `KsefFaWriter` jest pierwszym krokiem budowy pliku do wysyłki; wysyłka nadal
  poza zakresem.
- Zmiana wzoru FA przez MF wymaga nowych XSD w `Schemas/`, przeglądu `KsefFaWriter` i testów;
  stare XSD zostają (wersjonowanie schematów, AGENTS.md §3 pkt 7).
- Sprawdzenie na liście wykonuje budowę XML i walidację XSD przy każdej zmianie wiersza
  (po opóźnieniu) — koszt kilku zapytań do bazy firmy.

## 5. Testy

- `KsefFaWriterTests` — sprzedaż krajowa zgodna z XSD i odczytywana z powrotem przez import
  (`KsefFa.Parse`), WDT z numerami VAT UE i prefiksem, zwolnienie bez podstawy, odwrotne
  obciążenie i opisy, korekta, rodzaj niebędący fakturą, polskie braki, niezgodność XSD.
- `KsefApiSqlTests` (`VATOWIEC_PRESERVED_VAT_SQL=1`) — oryginał z KSeF dla dokumentu
  powiązanego, braki dla niekompletnego dokumentu (bez uruchamiania generatora), dokument
  wpisany przez API daje XML zgodny z XSD i żądanie bez numeru KSeF i linku; z numerem KSeF w nagłówku —
  numer bez linku; dokument poprawiony ręcznie z numerem faktury ze skrzynki — oryginał.
- `KsefPdfTests.Renderer_BuildsPdfOfTableDocumentWithoutKsefNumber`
  (`VATOWIEC_KSEF_PDF=1`) — prawdziwy `ksef-pdf.exe` na pliku z tabel.
- `DocumentDesktopTests.Documents_PdfFollowsServerCheckAndTellsWhenKsefOriginalIsShown` —
  przycisk według sprawdzenia, dymek z brakami, komunikaty i nazwy plików.

## 6. Poza zakresem

- Wysyłka do KSeF, numer i KOD I/KOD II dla dokumentów z tabel (tryb offline).
- Załączniki FA(3) (`Zalacznik`), nowe środki transportu, `Transport`.
- Wizualizacja dokumentów innych wzorów (FA_RR, PEF) i dokumentów spoza faktur.
