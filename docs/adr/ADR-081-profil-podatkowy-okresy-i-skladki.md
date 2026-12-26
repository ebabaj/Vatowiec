# ADR-081: Forma opodatkowania w czasie, zamknięte okresy, składki ZUS i reguły podatkowe (etap 1)

- **Status:** PRZYJĘTY — decyzja właściciela 2026-12-14: „Zatwierdzam etap 1 i 2. Przygotuj dokumentację i wdróż.”
- **Data:** 2026-12-14
- **Powiązane:** [plan zastąpienia starego VATowca](../plan-zastapienia-starego-vatowca.md) — etap 1,
  [ADR-082 — KPiR](ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md) (etap 2), ADR-067 (parametry podatkowe firmy),
  ADR-069 §6 (współczynnik z art. 90 — wzór tabeli rocznej), ADR-080 (import), SPECYFIKACJA §6.3–6.4, §8 (`TaxProfile`).

## 1. Kontekst

Księga (ADR-082), ryczałt i zaliczki potrzebują wiedzy, **jak firma rozlicza podatek dochodowy w danym okresie**,
oraz mechanizmu, który chroni rozliczone okresy przed zmianą. Dziś Ustawienia firmy → Podatki mają tylko urzędy
skarbowe, formę JPK_V7, łączenie części dokumentu i współczynnik z art. 90 (ADR-067, ADR-069). Stary program trzyma
formę opodatkowania w każdym miesiącu (`PD.FD`) i blokadę okresów (`PD.BLKOKR`, `PVAT.BLKOKR`).

## 2. Decyzje

### 2.1. Forma opodatkowania w czasie — `core.TaxYearSettings`

Wiersz na rok i miesiąc, od którego obowiązuje (klucz `Year` + `FromMonth`, `FromMonth` 1–12, zwykle 1). Ustawienie
obowiązuje od wskazanego miesiąca do następnego wpisu. Formę wybiera się na rok podatkowy, ale wyjątki (rozpoczęcie
działalności w trakcie roku, utrata prawa do ryczałtu, zmiana statusu VAT po przekroczeniu limitu) wymagają zmiany od
miesiąca — stąd `FromMonth`, bez dziennej daty.

| Kolumna | Znaczenie |
|---|---|
| `IncomeTaxForm` | `Scale` (zasady ogólne — skala), `Linear` (podatek liniowy), `LumpSum` (ryczałt od przychodów ewidencjonowanych), `TaxCard` (karta podatkowa), `Accounts` (księgi rachunkowe — PIT albo CIT; poza zakresem programu), `None` (nie dotyczy) |
| `AdvancePayments` | `Monthly`, `Quarterly` albo pusta (nie ustalono / nie dotyczy) |
| `VatStatus` | `Active` (podatnik VAT czynny), `Exempt` (zwolniony), pusta (nie ustalono) — decyduje, czy nieodliczony VAT powiększa koszt w KPiR (ADR-082 §4) |
| `Notes` | uwagi do 2000 znaków |

Rodzaj ewidencji wynika z formy: `Scale`/`Linear` → KPiR, `LumpSum` → ewidencja przychodów, `Accounts` → księgi
rachunkowe (poza zakresem), `TaxCard`/`None` → brak ewidencji dochodowej. Program **nie zgaduje formy**: brak wpisu
dla okresu to „nie ustalono” — KPiR pozwala wtedy na zapis z informacją, a forma niezgodna z KPiR (np. ryczałt)
zapis w KPiR wstrzymuje (ADR-082 §3).

Współwłaściciele i udziały (spółka cywilna) oraz metoda kasowa są potrzebne dopiero do zaliczek (etap 3) — dodamy je
tam, przy regułach, które ich używają.

Zapis: prawo `ManageCompanyTaxSettings` albo administrator instalacji (jak ADR-067), CSRF, wersja wiersza, audyt
w niezmiennym `audit.CompanyProfileChanges`. Usunięcie wpisu dozwolone (pomyłka), z audytem. Ekran: Ustawienia firmy
→ Podatki, tabela „Forma opodatkowania”, na wzór współczynnika z art. 90.

### 2.2. Zamknięte okresy — `core.ClosedPeriods`

Decyzja właściciela 2026-12-11 („to ja decyduję!”) obowiązuje: **program sam okresu nie zamyka**. Tabela ma wiersz
na obszar i miesiąc: `Area` (`VAT` — ewidencja VAT/JPK_V7, `PIT` — KPiR, ewidencja przychodów, przyszłe zaliczki),
`Period` (RRRRMM), `Notes`, aktor (`ActorId`, `ActorIssuerId`, `ActorName`) i czas zamknięcia. Zamknięcie = dodanie
wiersza, otwarcie = usunięcie wiersza; oba z audytem (`audit.DocumentChanges`, `RecordType` `ClosedPeriod`).
Zamyka i otwiera osoba z prawem `ManageCompanyTaxSettings` albo administrator instalacji. Zamknięcie kwartału to
zamknięcie jego trzech miesięcy (ekran pozwala zaznaczyć kilka miesięcy naraz).

Skutek: **zapis, zmiana i wycofanie wiersza ewidencji w zamkniętym okresie są odrzucane** (409 `period_closed`,
komunikat wskazuje miesiąc i sposób otwarcia):

- obszar `VAT` — wiersze ewidencji VAT (`VatEntryService`: wpis, zmiana — stary i nowy miesiąc, wycofanie) i import
  JPK_V7 w zamkniętym miesiącu;
- obszar `PIT` — zapisy KPiR (ADR-082), później ewidencja przychodów i zaliczki.

Dokumentów (`doc.Documents`) zamknięcie nie blokuje — dokument to dowód, nie zapis ewidencji. Odczyty, wydruki
i wytwarzanie plików JPK z zamkniętego okresu działają. Ekran: Ustawienia firmy → Podatki, sekcja „Zamknięte okresy”.

### 2.3. Składki ZUS zapłacone — `core.SocialContributions`

Ewidencja zapłaconych składek właściciela potrzebna do odliczeń (PIT-005, RYC-003) w etapach 3–4. Pełnego modułu ZUS
nie budujemy (SPECYFIKACJA §2.3). Wiersz: `Period` (RRRRMM — miesiąc, za który składka), `PaidOn` (data zapłaty —
odliczenie następuje według zapłaty), `Kind` (`Social` — społeczne właściciela, `Health` — zdrowotna), `Amount`
(decimal(18,2), > 0), `PersonName` (opcjonalnie — współwłaściciel), `Notes`. Odczyt `ViewDocuments`, zapis
`EditDocuments`, CSRF, wersja wiersza, audyt `audit.DocumentChanges` (`RecordType` `SocialContribution`). Zapis
w zamkniętym okresie `PIT` (miesiąc zapłaty) odrzucany. Ekran: DOKUMENTY → „Składki ZUS”.

Składki pracowników i Fundusz Pracy to koszt w KPiR (kol. 15) — księguje się je dowodem (np. DW) z kategorią kosztu,
nie w tej tabeli.

### 2.3a. Podpowiedzi kwot i „Powiel” (właściciel 2026-12-26: „Męczy mnie to klepanie”)

Kwoty składek właściciela ma wyłącznie `ZusContributions` (SharedContracts). Liczy je z ogłoszonych wielkości, każdą składkę zaokrągla osobno,
a wynik za 2026 r. zgadza się co do grosza ze [stroną ZUS](https://www.zus.pl/baza-wiedzy/skladki-wskazniki-odsetki/skladki/wysokosc-skladek-na-ubezpieczenia-spoleczne).
Program tej strony nie odpytuje: to zwykła strona internetowa bez pliku do pobrania, a kwoty zmieniają się raz w roku.

| Rok | Prognozowane wynagrodzenie | Minimalne wynagrodzenie | IV kwartał poprzedniego roku |
|---|---|---|---|
| 2025 | 8 673 zł (M.P. 2024 poz. 1051) | 4 666 zł (Dz.U. 2024 poz. 1362) | 8 549,18 zł (M.P. 2025 poz. 84) |
| 2026 | 9 420 zł (M.P. 2025 poz. 1206) | 4 806 zł (Dz.U. 2025 poz. 1242) | 9 228,64 zł (M.P. 2026 poz. 117) |
| 2027 | 10 033 zł (M.P. 2026 poz. 1098) | 4 950 zł (Dz.U. 2026 poz. 1213) | ogłoszenie w styczniu 2027 r. |

- **Społeczne:** pełna podstawa (60% prognozowanego wynagrodzenia) albo preferencyjna (30% minimalnego), z chorobowym albo bez; wypadkowa 1,67%.
  Kwoty są bez Funduszu Pracy. W 2026 r. chorobowa i Fundusz Pracy wynoszą po 138,47 zł, więc 1 788,29 zł to składki z chorobowym **albo** przelew bez
  chorobowego z Funduszem Pracy. W drugim przypadku do odliczenia jest 1 649,82 zł.
- **Zdrowotna:** ryczałt według trzech progów przychodu, skala i podatek liniowy — tylko najniższa kwota (rok składkowy od lutego do stycznia).
- Miesiąc bez ogłoszonych kwot nie ma podpowiedzi. Małego ZUS plus i składki od dochodu program nie wylicza.
- **Kilka miesięcy naraz** („Do miesiąca”): miesiące z taką składką są pomijane, a zakres sięgający przyszłej zapłaty niczego nie zapisuje.
- **„Powiel”** dodaje zaznaczone składki za najbliższy następny miesiąc bez takiego wpisu. Kwota rozpoznana jako podpowiedź przechodzi na nowy rok
  w nowej wysokości; inną program kopiuje i na przełomie roku prosi o sprawdzenie.
- Data zapłaty: składka zapłacona w terminie dostaje termin kolejnego miesiąca, inna — ten sam dzień miesiąca. Zatwierdza ją użytkownik.

Nowy rok: dopisz wiersz w `ZusContributions` (czujka z ADR-098 pilnuje trzech ogłoszeń).

### 2.4. Reguły podatkowe — w kodzie, wersjonowane, ze źródłem

> Zmienione 2026-12-19: stawki ryczałtu i zasady podatku dochodowego są w zestawach reguł, które administrator instalacji może zmienić
> ([ADR-086](ADR-086-konfigurowalne-reguly-podatku-dochodowego.md)). W kodzie zostaje wzór KPiR.

Plan zakładał reguły w bazie systemowej. Zmiana: reguły używane w etapach 1–2 (wzór KPiR, stawki ryczałtu) są
**stałymi w kodzie** (`IncomeTaxRules` w SharedContracts) z okresem obowiązywania i źródłem, jak kody pól JPK
(`JpkV7Fields`). Uzasadnienie: to układ wzoru i katalog stawek z przepisów, a nie dane zmieniane przez użytkownika;
każda ich zmiana wymaga i tak nowej logiki (np. nowa kolumna KPiR w 2026 r.); kod z testami wzorcowymi jest
sprawdzalny w przeglądzie. Progi skali, kwota zmniejszająca i składka zdrowotna (etap 3) — rozstrzygniemy w ADR
etapu 3 (te zmieniają się co roku i mogą trafić do bazy systemowej). Reguła historyczna nigdy nie jest zastępowana
bieżącą (AGENTS §3 pkt 7).

Źródła sprawdzone 2026-12-14 (teksty z Dziennika Ustaw, api.sejm.gov.pl):

- rozporządzenie MFiG z 6.09.2025 r. w sprawie prowadzenia PKPiR, **Dz.U. 2025 poz. 1299**, od 1.01.2026 — 19 kolumn;
- rozporządzenie MF z 23.12.2019 r. w sprawie prowadzenia PKPiR, **Dz.U. 2019 poz. 2544**, 2020–2025 — 17 kolumn;
- ustawa o zryczałtowanym podatku dochodowym, t.j. **Dz.U. 2025 poz. 843**, art. 12 ust. 1 — 10 stawek (17; 15; 14;
  12; 10; 8,5/12,5; 5,5; 3; 2 %), art. 15 ust. 8 — osobna ewidencja sprzedaży dla przychodów ze stawką 2 %;
- rozporządzenie MFiG z 6.09.2025 r. w sprawie ewidencji przychodów i wykazu środków trwałych, **Dz.U. 2025
  poz. 1294**, od 1.01.2026 — wzór ewidencji z kolumnami stawek 17–3 % (bez 2 %).

Stawki ryczałtu sprzed t.j. 2025 (np. 20 % do 2021 r.) dodamy przy imporcie historii (ADR-080) ze źródłem.

## 3. Kryteria akceptacji

- forma opodatkowania i status VAT zwracane „na miesiąc” (wpis z największym rok/miesiąc ≤ okres); brak — „nie ustalono”;
- zapis w zamkniętym okresie VAT/PIT odrzucony z kodem `period_closed`, dokumenty bez blokady;
- każda zmiana trzech tabel ma audyt; konflikt wersji — 409;
- testy: reguły okresu formy, blokada okresu w ewidencji VAT i KPiR, uprawnienia, stawki i kolumny ze źródeł.

## 4. Wdrożenie

Migracja firmy `TaxYearClosedPeriodsAdr081` (trzy nowe tabele, bez zmiany danych). API: `…/tax-settings`
(forma — `PUT/DELETE …/tax-settings/years/{year}/{month}`, okresy — `…/closed-periods`), `…/social-contributions`.
Klient: Ustawienia firmy → Podatki (forma, zamknięte okresy), DOKUMENTY → Składki ZUS.

**Wdrożone 2026-12-14.** Sprawdzenie zamkniętego okresu ma jedno miejsce — `ClosedPeriodGuard` (Core.Infrastructure);
każda nowa ścieżka zapisu ewidencji (KPiR, ewidencja przychodów, zaliczki) wywołuje je pod własną blokadą, przed zmianą
danych. Forma opodatkowania na miesiąc — wyłącznie `TaxYearSettingRules.EffectiveFor` (SharedContracts). Forma i okresy
mają audyt w `audit.CompanyProfileChanges` (forma) i `audit.DocumentChanges` (`ClosedPeriod`, `SocialContribution`).
Ekran „Składki ZUS” — tabela `SocialContributions` (cała lista w pamięci, edycja w komórkach całym wpisem z wersją),
dodawanie w panelu pod tabelą. Testy: `TaxPeriodRulesTests`, `CompanyTaxSettingsDesktopTests`,
`SocialContributionsDesktopTests`, `TaxPeriodsApiSqlTests` (SQL, transakcje wycofywane).

