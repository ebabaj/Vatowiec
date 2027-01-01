# ADR-062: tożsamość kontrahenta, stałe ostrzeżenia numerów, komórki adresu i podgląd karty

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05** (instrukcje właściciela
podyktowane 2026-12-05 i polecenie „Skończyłem, wdrażaj”; rozwiązanie szczegółowe zaproponował agent).

Źródło: uwagi właściciela — „W tabeli kontrahentów mogę obecnie edytować NIP, a nie mogę komórek dotyczących
adresu — to źle. NIP powinien być nieedytowalny z jasnym komunikatem, co zrobić, jak zapisałem kontrahenta
z błędnym NIP-em. […] Podczas edycji wyświetlił mi się komunikat, że suma kontrolna się nie zgadza, ale po
zapisaniu i przejściu do wiersza poniżej komunikat zniknął. Chcę mieć możliwość zapisania kontrahenta
z błędnym NIP-em, ale ten trójkącik niech zostanie. Nie chcę mieć możliwości zmiany NIP w istniejącym
kontrahencie, który ma dokumenty.” — „Bez dokumentów można poprawić i w tabeli, i w karcie.” — „IDWew
analogicznie: zmienia się IDWew — zakładam nowy podmiot podrzędny (np. oddział). Mogę zmienić do czasu, aż
wystawię dokument z tym podmiotem (Podmiot3).” Do podglądu karty: „Usuń Dane główne, wszystko pod spód,
poniżej adresu rejestrowego. Rejestry, Wykaz VAT i dalej — usuń.”

Rozszerza: ADR-021 (edycja identyfikatorów, AcceptWarnings), ADR-057 (edycja w komórce), ADR-059/061 (karta
kontrahenta, zwarty podgląd), ADR-060 (zapis pozycji adresu z audytem).

## 1. Numery tożsamości kontrahenta

1. **Numer tożsamości** to NIP / nr podatkowy (`TaxId`), IDWew (`KsefIdWew`) i — tylko u kontrahenta spoza
   Polski — numer VAT UE (`VatEuId`). U polskiego kontrahenta numer VAT UE oznacza rejestrację do VAT UE,
   a nie tożsamość, więc się go nie blokuje (patrz ADR-063).
2. Kontrahent **występuje na dokumentach**, gdy jest stroną dokumentu (`doc.DocumentParties.ContractorId`)
   albo jego autorem (`doc.Documents.AuthorContractorId`). Wtedy zmiana numeru tożsamości jest
   **zablokowana wszędzie**: w komórce tabeli, w karcie i w API (PUT kontrahenta i `PATCH …/fields`
   zwracają 409 `contractor_identity_locked` z komunikatem). Komunikat mówi, co zrobić: „Jeśli numer jest
   błędny, załóż nowego kontrahenta z poprawnym numerem (dokumenty zostają przy dotychczasowym).”
3. Kontrahent **bez dokumentów** — numer można poprawić w tabeli i w karcie (jak dotąd: ostrzeżenia,
   AcceptWarnings, audyt).
4. Zmiana numeru tożsamości = **nowy podmiot**; zmiana IDWew = nowy podmiot podrzędny (oddział). Kod nie
   tworzy go automatycznie — robi to użytkownik.
5. Klient: komórka zablokowana nie otwiera edytora; F2, pisanie i podwójne kliknięcie pokazują komunikat
   w pasku stanu, dymek komórki ma ten sam tekst. W karcie (edycja) pola zablokowanych numerów są tylko do
   odczytu, a pod nagłówkiem „Identyfikatory” jest wyjaśnienie. Odpowiedź API kontrahenta niesie
   `HasDocuments` (lista, pojedynczy kontrahent, wynik zapisu).
6. Blokada nie zastępuje kontroli po stronie serwera — serwer sprawdza dokumenty przy każdym zapisie
   (`ContractorIdentityLock`, w transakcji zapisu).
7. **Uzupełnienie 2027-01-01 ([ADR-112](ADR-112-naprawa-numeru-kontrahenta.md)):** błędny numer *tego samego* podmiotu poprawia
   osobna operacja „Napraw numer…” na karcie, z podglądem skutków i wyborem dokumentów. Blokada w pozostałych miejscach się nie zmienia,
   a inny podmiot to nadal nowy kontrahent.

## 2. Stałe ostrzeżenie zapisanego numeru

1. Zapis z błędnym numerem pozostaje dozwolony (AcceptWarnings, potwierdzenie, audyt — ADR-021/057).
2. Odpowiedź API kontrahenta niesie `IdentifierWarnings` (pole → komunikat) liczone tymi samymi regułami co
   zapis, tylko dla wyniku **Invalid** (np. błędna suma kontrolna NIP, REGON, PESEL). „Unknown” (np. numer
   zagraniczny bez reguły sumy) nie daje stałego znaku — inaczej trójkąt byłby przy każdym kontrahencie
   z zagranicy.
2a. **Prefiks numeru VAT UE spoza reguł** (decyzja właściciela 2026-12-05): numer w polu „Numer VAT UE”
   z prefiksem, którego nie ma żadna reguła VAT UE (np. `BY…`, `US…`, sam numer bez prefiksu), ma wynik
   Invalid (`vat-eu-prefix-v1`) z komunikatem „Prefiks spoza UE — to nie jest numer VAT UE. Krajowy numer
   podatkowy wpisz w pole NIP / nr podatkowy”; `GR…` — „Grecja w numerze VAT UE używa prefiksu EL, nie GR”.
   Krajowy numer spoza UE (np. białoruski) wpisuje się w pole NIP / nr podatkowy przy kraju kontrahenta
   (np. BY) — bez reguł i bez ostrzeżenia. Prefiks istniejący w regułach poza ich okresem obowiązywania oraz
   brak jakichkolwiek reguł VAT UE nadal dają Unknown. Zapis wymagał potwierdzenia ostrzeżenia już wcześniej
   (Unknown), więc zmienia się tylko treść ostrzeżenia i stały znak ⚠.
3. Tabela pokazuje ⚠ w komórce takiego numeru zawsze — po zapisie, zmianie wiersza i ponownym wczytaniu;
   treść w dymku. Stan „Zapisano mimo ostrzeżenia” z bieżącej sesji (np. duplikat) ma pierwszeństwo.

## 3. Komórki adresu w tabeli kontrahentów

1. Edytowalne w komórce są pola adresu rejestrowego pokazywanego w tabeli: nazwa, ulica, nr budynku,
   nr lokalu, kod pocztowy, miasto, region, kraj adresu. Rodzaj adresu, preferencja, aktywność i data
   „obowiązuje od” — tylko w karcie (zakładka Adresy).
2. Zapis zmienia **ten sam adres, który pokazuje tabela** (rodzaj 1 „Adres rejestrowy”: preferowany,
   aktywny, najniższy Id — jak `ContractorTableQuery`). Gdy kontrahent nie ma adresu rejestrowego, pierwsza
   wpisana wartość zakłada preferowany adres rejestrowy z krajem kontrahenta.
3. Konflikt tylko na poziomie pola: odmowa, gdy bieżąca wartość pola różni się od widzianej. Walidacja
   długości i kraju — wspólna `DetailValidation` (jak w karcie). Audyt jak zapis pozycji karty
   (`ContractorChanges`, RecordType `ContractorAddress`, migawka `DetailValues`).
4. Wynik zapisu niesie adres rejestrowy; wiersz tabeli pokazuje adres z serwera.

## 4. Podgląd karty kontrahenta

1. W podglądzie nie ma zakładki „Dane główne”. Pod nazwą zawsze trzy wiersze:
   - **Dane**: kod (albo „poza kartoteką”), kraj, status;
   - **Numery**: NIP / nr podatkowy, VAT UE, REGON zawsze (pusty — „—”), KRS, BDO, IDWew, PESEL (z prawem)
     tylko wypełnione;
   - **Adres**: tylko rejestrowy obowiązujący dziś — bez korespondencyjnego, kontaktu i grupy.
2. Pod nimi zakładki: Adresy (domyślna w podglądzie), Kontakty, Rachunki bankowe, Weryfikacje, Finansowe,
   Historia nazwy.
3. Wiersz „Rejestry” (data stanu wykazu MF, opis środowiska) usunięty z podglądu; sprawdzenie w wykazie MF
   z podglądu — na dzień bieżący. Edycja karty bez zmian (formularz z datą stanu MF zostaje).
4. „Edytuj” z podglądu przechodzi na dane główne; jeśli użytkownik sam wybrał w podglądzie zakładkę (albo
   użył „Dodaj adres/kontakt/rachunek”), edycja zostaje na tej zakładce.
5. **Komórki adresów, kontaktów i rachunków edytuje się także w podglądzie** (decyzja właściciela 2026-12-05:
   „Wszystkie tabele chcę móc edytować, jeśli dane pole można w ogóle edytować”) — z prawem edycji kartoteki,
   bez „Edytuj”, tak jak tabelę kontrahentów. Zmienia ADR-060 (tam: tylko w edycji karty). Formularz pozycji
   (Enter) i „Dodaj…” bez zmian. Po zmianie adresu podsumowanie podglądu odświeża adres rejestrowy.

## Konsekwencje

- Kontrahenta z błędnym numerem i dokumentami poprawia się przez założenie nowego kontrahenta; stare
  dokumenty zostają przy starym (dowód treści faktury). Przenoszenie dokumentów między kontrahentami nie jest
  przewidziane.
- Wyliczenie `HasDocuments` i ostrzeżeń dokłada do każdej porcji listy dwa zapytania po identyfikatorach
  porcji (≤ 101) i odczyt reguł `TaxIdentifierSchemes` — bez zapytań na wiersz.
- W jednej z developerskich baz firm poprzedni NIP kontrahenta (zmieniony omyłkowo) jest w `audit.ContractorChanges`; przywrócenie — wyłącznie na
  polecenie właściciela.

## Testy

- `ContractorFieldSqlTests.FieldWriter_LocksIdentityWithDocuments_WritesRegisteredAddressCells` (SQL,
  wycofywane): blokada NIP/IDWew z dokumentem, VAT UE polskiego bez blokady, poprawka bez dokumentów, stałe
  ostrzeżenie, nowy adres rejestrowy, zmiana pól, konflikt pola, walidacja kraju, audyt.
- `TableViewTests.Card_PreviewSummaryAboveTabs_IdentityLockedWithDocuments`,
  `AddressCell_WritesRegisteredAddress_AndRowShowsServerAddress`, `TableCellEditTests` (atrapa API).
