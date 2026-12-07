# ADR-067: podmiot powiązany (TP), urzędy skarbowe i forma JPK_VAT — oraz czego brakuje do JPK_V7M/V7K

Data: 2026-12-07. **Status: PRZYJĘTY** przez właściciela 2026-12-07; **krok 1 wdrożony 2026-12-07** (§8).

Powiązane: ADR-048 (publiczne dane referencyjne w bazie systemowej), ADR-049 (tabele dokumentów, opisy
`ref.DocumentDescriptionKinds.FaField`), ADR-050 (kontrahent 0 = własna firma), ADR-051 (rejestr VAT z JPK),
ADR-062 (tabele edytowalne w komórkach), ADR-065 (FA(3) z tabel), wymagania JPK-* w SPECYFIKACJA.md.

## 1. Polecenie właściciela (2026-12-07)

> Oznaczenie TP będzie dość trwałe — nie trzeba dat od–do, wystarczy historia w audycie kontrahenta.
> Oznaczenie w kartotece kontrahenta ma przenosić opis automatycznie do dokumentu, a w konsekwencji do pliku JPK.
> Zastanówmy się, czy mamy wszystko, żeby wygenerować JPK_V7M i JPK_V7K. Jaki plik — ustawialne w parametrach firmy.
> W parametrach przypisać w miarę stałe kody US dla VAT i dla PIT/CIT (mogą być dwa różne urzędy). W bazie systemowej
> słownik US. W kontrahencie chcę wybrać „US Kraków-Podgórze”, a do JPK pójdzie kod (1210).

Doprecyzowanie (2026-12-07, odpowiedź na pytanie 2): **urzędy nie są polami kontrahenta 0** — to byłaby zmiana
kartoteki kontrahentów. Urzędy i forma JPK należą do tabeli **parametrów firmy** (`core.CompanyProfile`); zmienia je
użytkownik z **nowym prawem firmy albo administrator instalacji**.

## 2. Ustalenia ze źródeł (sprawdzone 2026-12-07 w plikach MF)

- Obowiązujące wzory: **JPK_V7M (3)** — `http://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd` i **JPK_V7K (3)** —
  `http://crd.gov.pl/wzor/2025/12/19/14089/schemat.xsd` (`wersjaSchemy` 1-0E, rozliczenia od 1 lutego 2026;
  deklaracje VAT-7 (23) i VAT-7K (17)). Importy: `StrukturyDanych_v12-0E`, `KodyKrajow_v13-0E`,
  `KodyUrzedowSkarbowych_v8-0E`. Nasz import (ADR-051) czyta już wariant 3 i wariant 2.
- `Naglowek/KodUrzedu` ma typ `kus:TKodUS` — zamknięta lista z
  `http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/KodyUrzedowSkarbowych/KodyUrzedowSkarbowych_v8-0E.xsd`:
  **400 kodów** z nazwą, np. `1210` = „URZĄD SKARBOWY KRAKÓW-PODGÓRZE”.
- `TP` występuje w JPK **tylko w `SprzedazWiersz`** (obok GTU, `WSTO_EE`, `IED`, `TT_*`, `MR_*`, `I_42`, `I_63`,
  `B_*`); `ZakupWiersz` nie ma TP. W FA(3) jest element `Fa/TP` (ADR-065 już go buduje z opisu TP).
- `Podmiot1`: wybór `OsobaFizyczna` (NIP, pierwsze imię, nazwisko, data urodzenia, **e-mail wymagany**, telefon
  opcjonalny) albo `OsobaNiefizyczna` (NIP, pełna nazwa, e-mail wymagany, telefon opcjonalny).
- Wiersz ewidencji wymaga jednego z: `NrKSeF`, `OFF` (faktura z okresu awarii KSeF), `BFK` (faktura poza KSeF), `DI`
  (dowód inny niż faktura).
- Część deklaracyjna (`Deklaracja`) jest w obu wzorach opcjonalna (`minOccurs="0"`); w V7K jej nagłówek ma
  `Kwartal`. Kiedy dokładnie dołącza się deklarację w V7K — ustalimy z objaśnień MF przy ADR generowania (nie zgadujemy).

## 3. Proponowane decyzje (krok 1 — mała zmiana)

### 3.1. Podmiot powiązany (TP) w kartotece kontrahenta

1. Nowa kolumna `core.Contractors.IsRelatedParty bit NOT NULL DEFAULT 0` — „Podmiot powiązany (TP)”. Bez dat
   obowiązywania; historia zmian wyłącznie w `audit.ContractorChanges` (pole w migawce danych głównych — nowa
   wersja migawki, dawnych zdarzeń nie przepisujemy).
2. Edycja: karta kontrahenta (pole wyboru w sekcji Dane) i komórka w tabeli kontrahentów (ADR-062: tabele
   edytowalne w komórkach) — zwykły zapis z CSRF, wersją i audytem. Prawo: `EditContractors`.
3. **Przeniesienie do dokumentu — serwer, przy każdym zapisie dokumentu sprzedaży**, niezależnie od źródła (formularz,
   KSeF, FakturaXL, JPK_FA, JPK_V7): jeżeli nabywca (strona w roli „Nabywca”) jest oznaczony, a dokument **nie ma**
   opisu rodzaju z `FaField = "TP"`, serwer dopisuje opis TP z wartością `1` (atomowo z zapisem i audytem dokumentu).
   Dokument sprzedaży = rodzaj dokumentu z kierunkiem `Sale`.
4. **Wyjątek na dokumencie zostaje:** opis TP z wartością `0` (albo „nie”) oznacza świadomie „bez TP” — serwer go
   nie zmienia (ta sama semantyka co dziś w `KsefFaWriter`). Odznaczenie kontrahenta niczego z dokumentów nie usuwa.
   Oznaczenie nie zmienia też już zapisanych dokumentów — TP dostają przy następnym zapisie (decyzja właściciela
   2026-12-07, pytanie 3).
5. Dokumenty zakupu bez zmian (JPK nie ma TP w zakupach; TP na fakturze zakupu nadaje wystawca).
6. Dalej: opis TP → `Fa/TP` w FA(3) (już działa) → `SprzedazWiersz/TP` w JPK (krok 2, §4).

### 3.2. Słownik urzędów skarbowych w bazie systemowej (ADR-048)

1. `ref.TaxOffices` w `Vatowiec_System`: `Code char(4)` PK (BIN2), `Name nvarchar(200)`, `IsActive bit`,
   `SourceVersion varchar(50)` (np. `KodyUrzedowSkarbowych_v8-0E`). Bez danych firm.
2. Źródło: oficjalny XSD MF, zapisany w repozytorium bajtowo jak u MF (jak `Schemas/FA3`, z SHA-256 w README);
   dane wstawia migracja System. Nowa wersja słownika MF = nowy plik + nowa migracja; kody, których nie ma w nowej
   wersji, dostają `IsActive = 0` (nie usuwamy — stare deklaracje i korekty).
3. Nazwy w programie: jak u MF, wielkimi literami („URZĄD SKARBOWY KRAKÓW-PODGÓRZE”); wyszukiwanie po fragmencie
   nazwy bez polskich znaków i wielkości liter („podgorze” → 1210) oraz po kodzie.
4. API: `GET /api/v1/tax-offices` (dowolny zalogowany użytkownik; dane publiczne), tylko odczyt.

### 3.3. Parametry podatkowe firmy (`core.CompanyProfile`) — urzędy skarbowe i forma JPK

1. Nowe kolumny w istniejącej tabeli parametrów firmy `core.CompanyProfile` (jeden wiersz na bazę firmy, `RowVersion`):
   - `VatTaxOfficeCode char(4) NULL` — „Urząd skarbowy (VAT)” → `Naglowek/KodUrzedu` w JPK_VAT;
   - `IncomeTaxOfficeCode char(4) NULL` — „Urząd skarbowy (PIT/CIT)” → przyszłe deklaracje podatku dochodowego;
   - `JpkVatForm tinyint NULL` — „Plik JPK_VAT”: **JPK_V7M (miesięcznie)** / **JPK_V7K (kwartalnie)** / **nie dotyczy**
     (podatnik nierozliczający VAT); pusta = nie ustawiono.
2. **Kartoteka kontrahentów bez zmian** w tej części (decyzja właściciela) — ani kontrahent 0, ani inni kontrahenci
   nie dostają pól urzędów.
3. Urzędy: w bazie firmy kopia kodu, **bez FK do System** (ADR-048: bez powiązań między bazami); API przy zapisie
   sprawdza kod w `ref.TaxOffices` (nieznany kod — błąd; nieaktywny — ostrzeżenie z potwierdzeniem, nie blokada).
   Wybór z listy po nazwie, zapis kodu; ekran pokazuje „1210 — URZĄD SKARBOWY KRAKÓW-PODGÓRZE”.
4. Forma JPK: **jedno ustawienie bez okresu obowiązywania (decyzja właściciela 2026-12-07, pytanie 1)**. Skutek: po
   zmianie M↔K plik za dawny okres (np. korekta) program zbuduje w bieżącej formie — przy takiej korekcie użytkownik
   sam przestawia formę na czas jej przygotowania.
5. Historia wszystkich trzech pól — **tylko w audycie**: nowa niezmienna tabela `audit.CompanyProfileChanges` w bazie
   firmy (aktor jak w pozostałych audytach firmy, migawka przed/po, wyzwalacz blokujący UPDATE/DELETE), zapis atomowy
   z parametrami.
6. Ekran: **Ustawienia firmy → Podatki** (obok obecnych ustawień integracji). Zapis z CSRF i `RowVersion`
   (konflikt — komunikat, bez nadpisania).
7. **Prawo (decyzja właściciela 2026-12-07, pytanie 2):** zmiana wymaga **nowego prawa firmy
   `ManageCompanyTaxSettings = 8192`** („Parametry podatkowe firmy”; limit `CompanyAccess` z 8191 na 16383, bez
   automatycznego nadania istniejącym kontom; twórca nowej firmy dostaje pełne prawa jak dziś) **albo roli
   administratora instalacji**. Wdrożenie (2026-12-07): jak harmonogram kopii (ADR-044) — administrator instalacji
   zmienia parametry firmy, do której ma dostęp (`CompanyAccess`); rola nie otwiera bazy firmy bez dostępu (ADR-033),
   więc nie powstał wyjątek od tej zasady. Odczyt parametrów: każdy z dostępem do firmy (`ViewProfile`).

### 3.4. `Podmiot1` z kontaktów własnej firmy — słownik stanowisk i data urodzenia

Decyzja właściciela (2026-12-07, pytanie 4): dane podatnika do JPK wynikają z **kontaktów kontrahenta 0**.

1. **Stanowisko / funkcja kontaktu → otwarty słownik.** Nowa tabela `ref.ContactPositions` w bazie firmy (`Id int
   IDENTITY`, `Name nvarchar(100)`, stały `Code` dla pozycji programu, `IsActive`); `core.ContractorContacts.Position`
   (tekst) zastępuje `PositionId int NULL` z FK. Migracja przenosi dotychczasowe teksty: teksty równe po pominięciu wielkości
   liter i spacji na brzegach dają jedną pozycję słownika (np. „Prezes” i „prezes ”), „właściciel” w dowolnym zapisie —
   stałą pozycję „Właściciel”; kontakty dostają Id pozycji (bez utraty danych).
2. **Stałe pozycje słownika stanowisk** — wstawiane przez migrację, **nieusuwalne**, rozpoznawane po kodzie, nie po
   nazwie:
   - **„Właściciel”** (`Code = OWNER`);
   - **„Dla JPK”** (`Code = JPK_CONTACT`) — **najwyżej jeden** taki kontakt na kontrahenta (kontrola w API
     i filtrowany indeks unikalny w bazie; drugi — komunikat, bez zapisu).
   Pozostałe pozycje dodaje i usuwa użytkownik (usunięcie tylko nieużywanej; używaną można wyłączyć).
   **Nazwy w słowniku są unikalne** (decyzja właściciela 2026-12-07): nie może być drugiej pozycji „Właściciel” ani
   dwóch pozycji o tej samej nazwie. Porównanie bez względu na wielkość liter i spacje na brzegach („właściciel”,
   „ Właściciel ” = „Właściciel”). Pilnuje API (komunikat „Taka pozycja już jest w słowniku”, bez zapisu) i unikalny
   indeks w bazie. Ta sama zasada w słowniku form działalności (pkt 4).
3. **Imię kontaktu** (decyzja właściciela 2026-12-07, pytanie 6): nowe pole `core.ContractorContacts.FirstName
   nvarchar(100) NULL` („Imię”); dotychczasowe wymagane `Name` zostaje, z etykietą **„Nazwisko / nazwa kontaktu”**.
   Migracja nie dzieli istniejących nazw (bez zgadywania) — użytkownik poprawia kontakt właściciela sam.
   **Data urodzenia kontaktu:** `core.ContractorContacts.BirthDate date NULL` — dla każdego kontaktu (właściciel do JPK,
   pozostali np. do życzeń). Dane osobowe: nie trafiają do logów; audyt kontaktu jak dla pozostałych pól.
4. **Forma działalności kontrahenta** (decyzja właściciela 2026-12-07, pytanie 5) — `core.Contractors.LegalFormId int
   NULL` z FK do nowego otwartego słownika `ref.LegalForms` w bazie firmy (`Id`, `Name nvarchar(100)`, stały `Code` dla
   pozycji programu, `IsActive`). Wartości startowe: **Osoba fizyczna** (`Code = PERSON`, **nieusuwalna**), Sp. cywilna,
   Sp. z o.o., S.A., Stowarzyszenie, Fundacja. Pole dla każdego kontrahenta (karta i komórka tabeli, `EditContractors`,
   audyt kontrahenta — nowa wersja migawki). Pusta = nie ustawiono. Nazwy unikalne jak w słowniku stanowisk (pkt 2).
5. **Rodzaj podatnika do JPK** — z formy działalności kontrahenta 0:
   - **Osoba fizyczna** → `OsobaFizyczna`: NIP z kontrahenta 0; z kontaktu „Właściciel” kontrahenta 0:
     `ImiePierwsze` = Imię, `Nazwisko` = Nazwisko / nazwa kontaktu, `DataUrodzenia` = data urodzenia (brak kontaktu,
     więcej niż jeden albo puste pole — plik nie powstanie, komunikat);
   - **każda inna forma** → `OsobaNiefizyczna`: NIP i pełna nazwa kontrahenta 0 (kontakt „Właściciel” niepotrzebny);
   - **forma nieustawiona** → plik nie powstanie, komunikat „uzupełnij formę działalności firmy”.
6. **Kontakt „Dla JPK”** kontrahenta 0 (nazwa zmieniona z „E-mail dla JPK” — decyzja właściciela 2026-12-07) daje
   do `Podmiot1`:
   - **e-mail** (`Email`, w JPK wymagany w obu wariantach) — brak kontaktu albo pusty e-mail: plik nie powstanie,
     komunikat;
   - **telefon** (`Telefon`, w JPK opcjonalny) — wpisany w ten kontakt trafia do pliku; pusty — element pominięty.
     Format telefonu w JPK (kontakt trzyma numer w E.164, ADR-043) sprawdzimy z XSD przy ADR generatora.
7. Zmiany w kartotece kontrahentów: `IsRelatedParty` (§3.1) i `LegalFormId` w `core.Contractors`; słownik stanowisk
   i data urodzenia w kontaktach. Urzędy i forma JPK — nie (parametry firmy, §3.3).

## 4. Czy mamy wszystko do JPK_V7M/V7K? — nie; brakuje ewidencji VAT i części deklaracyjnej

| Część pliku | Mamy | Brakuje |
|---|---|---|
| Nagłówek: wzór, cel (złożenie/korekta), okres | parser obu wariantów (ADR-051) | wybór formy (§3.3); numer korekty i jej historia |
| `KodUrzedu` | — | §3.2–3.3 (krok 1): US VAT z parametrów firmy |
| `Podmiot1` | NIP i nazwa kontrahenta 0, kontakty | §3.4 (krok 1): forma działalności kontrahenta 0, kontakty „Właściciel” (imię, nazwisko, data urodzenia) i „Dla JPK” (e-mail, telefon) |
| `SprzedazWiersz` / `ZakupWiersz` — dane kontrahenta, dowód, daty, `NrKSeF`/`OFF`/`BFK`/`DI` | dokumenty, strony na dzień dokumentu, numer KSeF, daty | reguła `OFF`/`BFK`/`DI` z rodzaju dokumentu i źródła |
| **Przypisanie dokumentu do okresu** | wiersze rejestru tylko z importu JPK | **ewidencja VAT z dokumentów**: okres obowiązku podatkowego (sprzedaż), okres odliczenia (zakup, w tym przesunięcie), wpis/zmiana/wycofanie wiersza z audytem |
| Kwoty `K_10…K_47` | stopka VAT dokumentu, kategorie i stawki | **mapa kategoria VAT + stawka → pola JPK** (jak `ref.VatFaMappings` dla FA(3)), dla zakupu rozróżnienie środki trwałe / pozostałe (`K_40/41` vs `K_42/43`), odliczenie częściowe, korekty `K_44–K_47` |
| Oznaczenia `GTU_*`, procedury, `TP`, `TypDokumentu` (RO, WEW, FP), `DokumentZakupu` (MK, VAT_RR, WEW), `IMP` | GTU i kody procedur na pozycjach; TP z §3.1 | mapa rodzaju dokumentu → `TypDokumentu`/`DokumentZakupu`; zebranie oznaczeń z pozycji do wiersza |
| `TerminPlatnosci`, `DataZaplaty` (ulga na złe długi) | pola w rejestrze (ADR-051), płatności dokumentu | reguła wypełniania |
| `Deklaracja` (`P_10…P_69`, `P_ORDZU`, pouczenia) | — | sumy z ewidencji i **dane deklaracji okresu**: nadwyżka z poprzedniego okresu (`P_39`), zwrot i jego termin (`P_54`–`P_560`), kasy rejestrujące, zaznaczenia `P_59`–`P_68`, uzasadnienie korekty; reguły z rozporządzenia JPK_VAT z okresem i źródłem (AGENTS §4) |
| Budowa XML i kontrola XSD | wzorzec z ADR-065 (XSD wbudowane, walidacja lokalna) | XSD JPK_V7M(3)/V7K(3) w repozytorium, generator, testy na wzorcowych plikach MF |
| Podpis, wysyłka, UPO | — | osobny krok (AGENTS §4: wyliczenie oddzielone od podpisu i wysyłki) |

Wniosek: TP i urzędy (krok 1) są małe i nie zależą od reszty. Zasadniczym brakującym elementem jest **ewidencja VAT
z dokumentów** — to „mechanizm księgowy”, który AGENTS.md (2026-11-27) wyłączył z projektu bazy dokumentów jako
osobny etap.

## 5. Proponowana kolejność

1. **Krok 1 (ten ADR):** TP na kontrahencie i w dokumentach sprzedaży; `ref.TaxOffices`; parametry podatkowe firmy
   (urzędy VAT i PIT/CIT, forma JPK) w Ustawieniach firmy → Podatki z nowym prawem; słownik stanowisk kontaktu
   z „Właścicielem” i data urodzenia kontaktu (`Podmiot1`, §3.4).
2. **Krok 2 (nowy ADR):** ewidencja VAT z dokumentów — okres, mapa pól JPK, oznaczenia, wpis do `doc.VatRegister*`
   (te same tabele co import), zgodność z importem (ponowny import okresu).
3. **Krok 3 (nowy ADR):** część deklaracyjna okresu, generator XML JPK_V7M/V7K + kontrola XSD MF, korekty.
4. **Krok 4:** podpis i wysyłka (bramka MF), UPO — osobno.

## 6. Pytania do właściciela (zadawane pojedynczo)

1. ~~Forma JPK z okresem obowiązywania czy jedno ustawienie?~~ — **jedno ustawienie, historia w audycie** (2026-12-07).
2. ~~Prawo do zmiany Ustawień firmy → Podatki?~~ — **nowe prawo firmy albo administrator instalacji**; urzędy
   w parametrach firmy, nie w kontrahencie 0 (2026-12-07).
3. ~~TP dla już zapisanych dokumentów?~~ — **tylko przy kolejnych zapisach** (2026-12-07): oznaczenie kontrahenta
   nie zmienia zapisanych dokumentów; TP trafia do dokumentu przy jego następnym zapisie (formularz albo import).
4. ~~Gdzie dane `Podmiot1`?~~ — **kontakty kontrahenta 0**: stanowisko ze słownika z nieusuwalnym „Właścicielem”,
   data urodzenia w kontakcie (2026-12-07, §3.4).
5. ~~Jak odróżnić jednoosobową sp. z o.o. od osoby fizycznej?~~ — **forma działalności kontrahenta** (otwarty słownik
   z nieusuwalną „Osobą fizyczną”); e-mail i telefon z nieusuwalnego stanowiska „Dla JPK”, jeden na kontrahenta
   (2026-12-07, §3.4).
6. ~~Imię i nazwisko z jednego pola?~~ — **nowe pole „Imię”, dotychczasowe pole to „Nazwisko / nazwa kontaktu”**
   (2026-12-07, §3.4).

Wszystkie pytania rozstrzygnięte; ADR czeka na akceptację całości przed migracjami.

## 7. Wdrożenie i ryzyko

- Migracja firmy (addytywna): `IsRelatedParty` i `LegalFormId` w `core.Contractors`, słownik `ref.LegalForms`
  z wartościami startowymi; `VatTaxOfficeCode`, `IncomeTaxOfficeCode`,
  `JpkVatForm` w `core.CompanyProfile`; tabela `audit.CompanyProfileChanges` z wyzwalaczem; `ref.ContactPositions`
  z „Właścicielem” i „Dla JPK” (filtrowany indeks: jeden kontakt „Dla JPK” na kontrahenta), przeniesienie tekstów `Position` do słownika (`PositionId`), `FirstName` i `BirthDate` w kontaktach. Migracja System:
  `ref.TaxOffices` z danymi, CHECK `CompanyAccess.Permissions` do 16383. Jedyna zmiana istniejących danych: teksty stanowisk przechodzą do słownika (bez utraty treści); podnieść
  `VatowiecSchema` w `Directory.Build.props`.
- Ryzyko 1 — TP przy ponownym zapisie starego dokumentu: dopisanie działa przy **każdym** zapisie dokumentu sprzedaży,
  także przy ponownym pobraniu lub imporcie dawnej faktury (KSeF, FakturaXL, JPK) albo poprawce w formularzu. Dawny
  dokument oznaczonego kontrahenta dostaje wtedy TP, choć w chwili wystawienia kontrahent mógł nie być powiązany.
  Zamierzone (bez dat od–do, §3.1); wyjątek — opis TP z wartością `0` na dokumencie.
- Testy: zapis kontrahenta z TP i audytem; dopisanie TP przy zapisie z formularza i z każdego importu; brak zmiany przy
  `0`; zakup bez TP; słownik US z XSD (400 kodów, 1210 = Kraków-Podgórze), wyszukiwanie „podgorze”; walidacja kodu
  przy zapisie parametrów; parametry z `RowVersion` i audytem; zapis z prawem `ManageCompanyTaxSettings` albo przez
  administratora instalacji z dostępem do firmy, inni — 403;
  migracja stanowisk zachowuje teksty; stałych pozycji słowników nie da się usunąć; drugiej pozycji o tej samej nazwie (także „właściciel”) słownik nie przyjmie; migracja łączy teksty różniące się wielkością liter; drugi kontakt „Dla JPK”
  odrzucony; rodzaj podatnika z formy działalności (osoba fizyczna z jednym/zero/dwoma właścicielami, inna forma, brak).

## 8. Stan wdrożenia (2026-12-07, krok 1)

Wdrożone:

- Migracja firmy `TaxProfileAdr067`: `core.Contractors.IsRelatedParty` i `LegalFormId` (FK do `ref.LegalForms`),
  `ref.ContactPositions` i `ref.LegalForms` (nazwy unikalne; stałe pozycje mają `Code`, są zawsze aktywne i nieusuwalne),
  kontakty: `FirstName`, `BirthDate`, `PositionId` (FK) zamiast tekstu `Position`, filtrowany indeks unikalny
  `UX_ContractorContacts_JpkContact`; parametry w `core.CompanyProfile` i `audit.CompanyProfileChanges`
  z wyzwalaczem `TR_CompanyProfileChanges_Immutable`. Teksty stanowisk przechodzą do słownika bez względu na wielkość
  liter; drugi i kolejny kontakt „Dla JPK” tego samego kontrahenta zachowuje tekst w uwagach („Stanowisko: …”).
  Migracja System `TaxOfficesAdr067`: `ref.TaxOffices` (400 kodów z `KodyUrzedowSkarbowych_v8-0E`, plik MF bajt w bajt
  w `Schemas/KUS`), CHECK `CompanyAccess.Permissions` ≤ 16383. `VatowiecSchema` = 2.
- API: `GET /api/v1/tax-offices`; `GET/PUT …/tax-settings` (`ViewProfile`; zapis — `ManageCompanyTaxSettings` albo
  administrator instalacji z dostępem do firmy; CSRF, `RowVersion`, urząd spoza aktualnego słownika tylko
  z `AcceptWarning`, audyt); `…/contractor-dictionaries/{contact-positions|legal-forms}` (odczyt — `ViewContractors`,
  zmiany — `EditContractors`; idempotentne dodawanie, audyt w `audit.ContractorChanges`, używanej pozycji nie
  usuwamy). Kontrahent: TP i forma działalności w zapisie, w komórkach tabeli i w migawce audytu (wersja 4).
- TP: wspólny `RelatedPartyMarker` dopisuje opis TP (`Value = 1`) przy zapisie dokumentu sprzedaży z formularza
  i we wszystkich importach (KSeF, FakturaXL, JPK_FA, rejestr VAT z JPK_V7), gdy nabywca ma oznaczenie TP, a dokument
  nie ma jeszcze opisu TP (wpisane `0` zostaje).
- Program: karta kontrahenta (forma działalności, TP; w podglądzie tylko wypełnione), kontakty (Imię, „Nazwisko /
  nazwa kontaktu”, stanowisko ze słownika z dodawaniem nowej pozycji, data urodzenia — także kolumny tabeli kontaktów),
  **Ustawienia firmy → Podatki** (wyszukiwanie urzędu po nazwie bez polskich znaków albo po kodzie, rodzaj JPK).
- Kopia, odtworzenie i usuwanie firmy czytają z profilu wyłącznie kolumny obecne w każdej wersji schematu, żeby kopia
  bazy o starszym schemacie nadal dała się odtworzyć (wykryte testem odtwarzania).

Poza krokiem 1: budowa `Podmiot1` JPK (§3.4 — rodzaj podatnika z formy działalności i kontaktów) powstanie razem
z wytwarzaniem JPK_V7 (osobne ADR, §4–5); ekran do zmiany nazw / wyłączania / usuwania pozycji słowników kartoteki
(API jest gotowe, w programie na razie tylko dodawanie).
