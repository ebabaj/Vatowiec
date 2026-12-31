# ADR-075: generator plików JPK_V7M i JPK_V7K — ewidencja i część deklaracyjna

Data: 2026-12-11. **Status: PRZYJĘTY i WDROŻONY** (akceptacja właściciela 2026-12-11: „Akceptuję wdrażaj”; wdrożenie — §12). Wzór (2) za okresy
01.2022–01.2026 dodany 2026-12-31 — §13.

Powiązane: ADR-067 §4–5 (krok 3: część deklaracyjna i generator), ADR-069 (ewidencja VAT: wiersze, Lp., oznaczenia,
łączenie części, oznaczenia KSeF utrwalane przy złożeniu), ADR-072/073 (tabela deklaracji i baza plików), ADR-074
(status i UPO z bramki JPK), ADR-065 (wzorzec: oficjalny XSD wbudowany, walidacja bez sieci), SPECYFIKACJA VAT-005,
VAT-006 i §8 (`JpkPackage` — zamrożone dane i rewizje). AGENTS.md §4: pól XML, dat i reguł nie zgadujemy; wyliczenie
JPK jest oddzielone od podpisu, wysyłki i UPO.

## 1. Polecenie właściciela (2026-12-11)

> Dobrze, czas na generator plików jpk.

Wcześniej (2026-12-11): wytworzone pliki zapisujemy w `Dokumenty\[Firma]\Raporty\JPK`, od razu z podglądem HTML
programu JpkViewer, i dopisujemy do tabeli deklaracji (RAPORTY → Deklaracje).

## 2. Źródła (sprawdzone 2026-12-11)

- XSD **JPK_V7M(3)** `https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd` i **JPK_V7K(3)**
  `…/14089/schemat.xsd` (wersja schematu 1-0E, okresy od lutego 2026; deklaracje VAT-7 (23) i VAT-7K (17)); importy:
  `StrukturyDanych_v12-0E.xsd` (2022/09/13, bez dalszych importów), `KodyKrajow_v13-0E.xsd` (2023/09/06),
  `KodyUrzedowSkarbowych_v8-0E.xsd` (już w `Schemas/KUS`). Oba wzory różnią się tylko kodem deklaracji i elementem
  `Deklaracja/Naglowek/Kwartal` w V7K. Kwoty ewidencji: `TKwotowy` (2 miejsca po przecinku); kwoty deklaracji:
  `TKwotaC` (liczby całkowite, zł).
- **Broszura MF** „JPK_VAT z deklaracją od 1 lutego 2026 r.” (85 s.): zakres pliku V7M/V7K (s. 4), formaty pól
  i zaokrąglenia (s. 5–6), nagłówek (s. 8–9), `Podmiot1` (s. 10–11), ewidencja (s. 12 i dalej), deklaracja (s. 49–67),
  przykłady złożenia, korekt i pliku „zerowego” (s. 69–75).
- Wzory pól deklaracji z adnotacji XSD (`P_37`, `P_38`, `P_48`, `P_49`–`P_53`, `P_62`) i opisów elementów
  `SprzedazCtrl`/`ZakupCtrl`.
- Plik JPK_V7M(3) z innego programu księgowego za 10.2026 (dane właściciela, nieśledzone `materiały/`) — wzorzec
  do porównania, nie źródło reguł.

## 3. Co zawiera plik — zasady MF

1. **JPK_V7M**: `Naglowek`, `Podmiot1`, `Deklaracja`, `Ewidencja` (broszura s. 4).
2. **JPK_V7K**: za 1. i 2. miesiąc kwartału — `Naglowek`, `Podmiot1`, `Ewidencja`; za 3. miesiąc — także
   `Deklaracja` **za cały kwartał** (`Kwartal`), a `Ewidencja` tylko za 3. miesiąc (s. 4, 51–52).
3. **Korekta** (`CelZlozenia` = 2) obejmuje tylko korygowane części: ewidencję i deklarację, samą ewidencję albo samą
   deklarację (s. 4, 71–74). Korygowana ewidencja jest **kompletna** — cały miesiąc, nie same zmiany (s. 12 pkt 1).
   Korekta deklaracji V7K wskazuje w `Miesiac` 3. miesiąc kwartału (s. 74).
4. **Plik „zerowy”**: `P_38` i `P_51` = 0, liczby wierszy 0, `PodatekNalezny`/`PodatekNaliczony` = 0.00 (s. 74);
   te same zasady przy korekcie „do zera”.
5. Pola obowiązkowe bez danych — `BRAK` (np. `NrKontrahenta`, `NazwaKontrahenta`, `DowodSprzedazy`); pola opcjonalne
   bez danych — pomijane (s. 5); pola deklaracji „w przypadku braku — pole pozostaje puste”, poza `P_38` i `P_51`
   (s. 53–67). Nie wypełniamy wszystkich pól zerami.

## 4. Nagłówek i Podmiot1

- `KodFormularza`/`WariantFormularza` według formy JPK firmy (`core.CompanyProfile.JpkVatForm`, ADR-067);
  forma „nie dotyczy” albo brak — pliku nie wytwarzamy. Tylko okresy **od 02.2026** (wzór 3); wcześniejsze okresy
  wymagają wzoru (2) — poza zakresem, komunikat zamiast pliku.
- `CelZlozenia`: 1 — złożenie; 2 — korekta (§7). `KodUrzedu` — urząd skarbowy VAT z parametrów firmy (ADR-067);
  brak = blokada. `DataWytworzeniaJPK` — czas UTC z „Z”. `NazwaSystemu` — „VATowiec” z numerem wersji programu.
- `Podmiot1` (ADR-067 §3.4): forma działalności kontrahenta 0 = „Osoba fizyczna” → `OsobaFizyczna` (NIP kontrahenta 0,
  `ImiePierwsze` — pierwsze słowo pola „Imię”, `Nazwisko`, `DataUrodzenia` z kontaktu „Właściciel”); inna forma →
  `OsobaNiefizyczna` (NIP, `PelnaNazwa` — nazwa kontrahenta 0 na ostatni dzień okresu, ADR-050). `Email` (obowiązkowy)
  i `Telefon` (opcjonalny, najwyżej 16 znaków) z kontaktu „Dla JPK”; telefon tak, jak zapisany w kartotece (E.164,
  ADR-043). Brak e-maila, imienia, nazwiska albo daty urodzenia = blokada z listą braków.

## 5. Ewidencja

1. Wiersze `doc.VatRegisterEntries` miesiąca z `ExportToJpk = 1` (bez rejestrów 0%, OSS/ryczałtu i wyłączeń ręcznych,
   ADR-069), strona sprzedaży → `SprzedazWiersz`, zakupu → `ZakupWiersz`. Wiersze z importu JPK (ADR-051) — tak samo.
2. **Lp. i łączenie części** — wyłącznie `VatJpkOrder.Positions` i ustawienie firmy `JpkMergeEntryParts` (ADR-069
   §7.6, §8): wiersze ewidencji o wspólnej Lp. tworzą jeden wiersz pliku — kwoty pól K zsumowane, oznaczenia
   zebrane, `DataSprzedazy` — najpóźniejsza data części.
3. **Kontrahent** — strona dokumentu na dzień wystawienia (ADR-050), jak w tabeli „Rejestry VAT”: `KodKrajuNadaniaTIN`
   — kod kraju numeru (dla numeru VAT UE jego prefiks; brak numeru — pole pominięte), `NrKontrahenta`/`NrDostawcy` —
   numer bez kodu kraju, tylko litery i cyfry, brak → `BRAK`; nazwa — brak → `BRAK` (broszura s. 14–15). Numer
   dowodu — numer dokumentu, brak → `BRAK`.
4. **Daty** — zapisane w wierszu ewidencji (ADR-069 §8): `DataWystawienia`/`DataZakupu` = data wystawienia;
   `DataSprzedazy` — tylko gdy różna od daty wystawienia; `DataWplywu` — tylko gdy różna od daty zakupu (s. 15, 42).
5. **`NrKSeF`/`OFF`/`BFK`/`DI`** — reguła ADR-069 §7.10 (oznaczenie utrwalone w wierszu → numer KSeF dokumentu →
   oznaczenie ręczne → `JpkNoKsefMarker` rodzaju dokumentu; utrwalone `DI` zmienia się na numer KSeF). Wiersz bez
   oznaczenia = blokada z listą wierszy.
6. **Oznaczenia** (`GTU_*`, procedury, `TP`, `TypDokumentu`, `DokumentZakupu`, `IMP`) z `doc.VatRegisterMarkers`,
   **kwoty** z `doc.VatRegisterAmounts` — w kolejności elementów XSD. Pola w parach XSD (`K_15`/`K_16`…`K_31`/`K_32`,
   `K_40`/`K_41`, `K_42`/`K_43`) idą razem: brakujące z pary = 0.00. Pole z kwotą 0.00 spoza pary — pomijane.
7. **Złe długi** (ADR-069 §7.11): wiersze `BadDebt` → `KorektaPodstawyOpodt` + `TerminPlatnosci`, `BadDebtPaid` →
   `KorektaPodstawyOpodt` + `DataZaplaty`; wiersze dłużnika — kwoty `K_46`/`K_47` bez tych elementów.
   Lp. zaczyna się od 1 w każdym miesiącu (`VatJpkOrder`), więc wiersz pliku wyznacza miesiąc razem z Lp.; plik obejmujący kilka
   miesięcy (własna definicja, ADR-089) numeruje wiersze po kolei i nie łączy faktur różnych miesięcy (poprawka 2026-12-24).
8. **Sumy kontrolne** — liczba wierszy pliku (po łączeniu, także `FP`); `PodatekNalezny` — suma `K_16`, `K_18`, `K_20`,
   `K_24`, `K_26`, `K_28`, `K_30`, `K_32`, `K_33`, `K_34` minus `K_35`, `K_36`, `K_360`, **bez wierszy `FP`**;
   `PodatekNaliczony` — suma `K_41`, `K_43`, `K_44`–`K_47` (opisy elementów w XSD).

## 6. Część deklaracyjna

1. **Okres**: V7M — miesiąc pliku; V7K — trzy miesiące kwartału (aktualny stan ewidencji wszystkich trzech miesięcy).
2. **Pola z ewidencji**: `P_10`–`P_36`, `P_360`, `P_40`–`P_47` = suma pola K o tym samym numerze z wierszy okresu
   wchodzących do pliku, **bez wierszy `FP`** (art. 109 ust. 3d, ADR-069 §7.10), każde pole osobno zaokrąglone do
   pełnych złotych (art. 63 § 1 Ordynacji, broszura s. 6: poniżej 50 gr w dół, od 50 gr w górę). Pole bez wierszy
   — puste; pary pól XSD razem.
3. **Pola wyliczane wzorami z XSD**: `P_37`, `P_38`, `P_48`, `P_51`, `P_52`, `P_53`, `P_62` — z pól już
   zaokrąglonych (tak też liczy wzorcowy plik z 10.2026).
4. **`P_39`** (nadwyżka z poprzedniej deklaracji) — **podpowiedź**: `P_62` ostatniej przyjętej deklaracji za
   poprzedni okres rozliczeniowy (miesiąc albo kwartał) z tabeli deklaracji (kolumna „Nadwyżka do przeniesienia”,
   ADR-072 — także deklaracje dopisane spoza Vatowca); użytkownik może ją zmienić (np. kwota z decyzji urzędu).
5. **`P_68`/`P_69`** — suma `K_15`/`K_17`/`K_19` i `K_16`/`K_18`/`K_20` z wierszy ulgi wierzyciela art. 89a ust. 1
   (`BadDebt`); tylko wartości ≤ 0 (XSD).
6. **Pola wpisywane przez użytkownika** w oknie generatora (§8): ulga na kasy rejestrujące do odliczenia w okresie
   (program dzieli ją na `P_49` i `P_52` według wzorów XSD), `P_50` (zaniechanie poboru), zwrot — `P_54` i jeden
   termin (`P_540`/`P_55`/`P_56`/`P_560`/`P_58`), zaliczenie zwrotu `P_59`–`P_61`, zaznaczenia `P_63`–`P_67`,
   `P_ORDZU` (tylko korekta). **Podpowiedzi**: `P_63` przy oznaczeniu `MR_UZ`, `P_64` przy `MR_T`, `P_66` przy `TT_D`
   w wierszach okresu; reszta pusta.
7. **Pouczenia** = 1 — pole wyboru „Zapoznałem się z pouczeniami” w oknie, wymagane do wytworzenia pliku z deklaracją.
8. Kontrole wzorów z adnotacji XSD (`P_49` ≤ `P_38` − `P_48` itd.) — program liczy pola tak, żeby były spełnione;
   wpis użytkownika, który ich nie spełnia, blokuje plik z wyjaśnieniem.

## 7. Złożenie i korekta

- Brak przyjętej deklaracji za okres → **złożenie** (1). Jest deklaracja wysłana/przyjęta → **korekta** (2); zakres
  podpowiada program, porównując nowy plik z ostatnim złożonym plikiem tego okresu (z bazy plików): różna
  ewidencja → ewidencja; różna deklaracja → deklaracja; obie → obie. Użytkownik może zakres rozszerzyć.
- Plik V7K za 3. miesiąc i korekta deklaracji V7K — deklaracja za kwartał; korekta ewidencji 1. lub 2. miesiąca —
  sama ewidencja.
- Nowy plik pamięta, którą deklarację koryguje (nowa kolumna `CorrectsDeclarationId` w `tax.Declarations`) — rewizje
  z odsyłaczem do poprzedniej (SPECYFIKACJA §8).
- Ponowne wytworzenie przed wysyłką: plik o statusie „Wytworzony” za ten sam okres i cel można zastąpić nowym (stary
  wiersz zostaje usunięty jak „Usuń niewysłaną”) — po pytaniu.

## 8. Ekran i zapis

- **RAPORTY → „Plik JPK_VAT”**: miesiąc, forma (z parametrów firmy, tylko do odczytu), cel i zakres (§7), część
  deklaracyjna — pola wyliczone (tylko do odczytu) i pola użytkownika (§6 pkt 4, 6, 7), lista uwag i blokad,
  przycisk **„Wytwórz plik”**. Uwagi bez blokady (zasada „użytkownik wie, co robi”): dokumenty z okresu jeszcze nie
  ujęte w ewidencji (lista „Dokumenty do ujęcia”), kontrahenci `BRAK`, wiersze z miesięcy kwartału zmienione po
  wysłaniu ich pliku.
- Plik buduje i sprawdza **API** (dane firmy są na serwerze): `JpkV7Writer` w `Core.Application` (bez EF; wejście —
  gotowy model nagłówka, podmiotu, deklaracji i wierszy) + walidacja oficjalnym XSD wbudowanym w `Schemas/JPKV7`
  (bajtowo jak u MF, SHA-256 w README) i kontrole §6 pkt 8. Plik niezgodny z XSD nie powstaje.
- Wytworzony plik: wiersz `tax.Declarations` (status „Wytworzony”) z treścią w bazie plików roku (ADR-073); klient
  zapisuje plik w `Dokumenty\[Firma]\Raporty\JPK\JPK_V7M_RRRRMM_<złożenie|korekta>_<data-czas>.xml` i od razu podgląd
  HTML JpkViewer (jak „Dodaj z pliku”). Nazwa pliku i ścieżka trafiają do tabeli deklaracji.
- **Lp. pliku** (ADR-069 §8): nowa tabela `tax.DeclarationEntries` (`DeclarationId`, `EntryId`, `Register`,
  `LineNumber`, użyte oznaczenie KSeF) — które wiersze ewidencji weszły do pliku i z jaką Lp. Plik w bazie plików jest
  zamrożoną treścią (kwoty, kontrahenci, oznaczenia) — nie liczymy go ponownie.
- **Utrwalenie oznaczeń KSeF** (ADR-069 §7.10 pkt 2): gdy deklaracja dostaje status **„Przyjęty (jest UPO)”**
  (bramka ADR-074 albo ręcznie dla pliku wysłanego poza Vatowcem), wiersze ewidencji z tego pliku bez utrwalonego
  oznaczenia dostają oznaczenie użyte w pliku. Plik roboczy, odrzucony albo niewysłany niczego nie utrwala.
- Prawa: wytworzenie — `EditDocuments` (jak ewidencja i tabela deklaracji), podgląd — `ViewDocuments`; zapis
  z audytem `audit.DocumentChanges` (`RecordType` `Declaration`), jak w ADR-072.

## 9. Czego ten ADR nie obejmuje

- podpisu i wysyłki pliku do bramki MF (InitUploadSigned/Put Blob/FinishUpload) — osobny ADR; do tego czasu plik
  wysyła się innym programem (e-mikrofirma, Klient JPK), a numer referencyjny wpisuje w tabeli deklaracji, skąd
  status i UPO pobiera usługa Operations (ADR-074);
- wzoru (1) dla okresów sprzed stycznia 2022 (wzór (2) — §13, dodany 2026-12-31);
- VAT-UE, VAT-8/9M, VAT-12, OSS;
- zamykania okresów (temat właściciela, osobny ADR) i korekt odliczenia z art. 90a–91 (następny ADR po ADR-069).

## 10. Kryteria akceptacji

1. Pliki testowe (dane fikcyjne) zgodne z oficjalnym XSD: V7M; V7K za 1. i 3. miesiąc; korekty trzech zakresów;
   plik „zerowy”; łączenie części włączone i wyłączone; złe długi; `FP`; marża; para pól z jedną kwotą.
2. Wzory deklaracji sprawdzone testami na przykładach z broszury (nadwyżka, wpłata, kasy, zwrot).
3. **Porównanie z plikiem wzorcowym** (ręcznie, na danych właściciela, poza repozytorium): import pliku za 10.2026
   (ADR-051) do firmy developerskiej → wytworzenie pliku za 10.2026 → te same kwoty `P_10`–`P_53`, liczby wierszy
   i sumy kontrolne (różnice tylko w pustych zamiast zerowych polach deklaracji).
4. Wytworzony plik jest w tabeli deklaracji, w bazie plików i w `Raporty\JPK` z podglądem HTML; po dopisaniu numeru
   referencyjnego usługa Operations pobiera UPO (ADR-074), a oznaczenia KSeF wierszy zostają utrwalone.

## 11. Kroki wdrożenia

1. XSD w `Schemas/JPKV7`, `JpkV7Writer` i wyliczenie deklaracji (`Core.Application`) z testami jednostkowymi.
2. Migracja firmy (`tax.DeclarationEntries`, `tax.Declarations.CorrectsDeclarationId`), budowa danych z bazy i API
   (podgląd i wytworzenie), utrwalanie oznaczeń KSeF przy UPO.
3. Okno RAPORTY → „Plik JPK_VAT” w programie, zapis w `Raporty\JPK` z podglądem HTML.
4. Porównanie z plikiem wzorcowym (§10 pkt 3), dokumentacja i AGENTS.md.

## 12. Wdrożenie (2026-12-11)

Kroki §11 wdrożone w czterech commitach `ADR-075: …`.

1. **Core.Application** — `JpkV7Schema` (XSD w `Schemas/JPKV7`, SHA-256 w README, walidacja bez sieci), `JpkV7Writer`
   (kontrole danych → XML → walidacja XSD; plik niezgodny nie powstaje), `JpkV7DeclarationCalculator` (wzory §6),
   `JpkV7Rows` (oznaczenie KSeF, kontrahent, łączenie części przez `VatJpkOrder`; `ForDeclaration` — kwoty wszystkich
   miesięcy deklaracji bez łączenia), `JpkV7Compare` (kanoniczna postać ewidencji i deklaracji do porównania plików
   i odczyt pól użytkownika z pliku). Podmiot1 osoby fizycznej: `etd:NIP`, `etd:ImiePierwsze`, `etd:Nazwisko`,
   `etd:DataUrodzenia` są w przestrzeni nazw typów MF, `Email`/`Telefon` — wzoru (sprawdzone z XSD).
2. **Baza firmy** — migracja `DeclarationEntriesAdr075`: `tax.DeclarationEntries` (`DeclarationId` z kaskadą,
   `EntryId` **bez FK** do `doc.VatRegisterEntries` — plik jest zamrożoną treścią, wycofanie wiersza ewidencji go nie
   zmienia; `Register`, `LineNumber`, `KsefMarker`) i `tax.Declarations.CorrectsDeclarationId` (FK do tej samej tabeli,
   bez kaskady; deklaracji, którą koryguje inny plik, nie usuwa się — 409 `declaration_corrected`).
3. **API** — `JpkVatFileService` (Infrastructure) i `POST …/jpk-vat/preview` (`ViewDocuments`), `POST …/jpk-vat`
   (`EditDocuments`), oba z CSRF. Cel 2, gdy za ten okres i formę jest plik wysłany/przetwarzany/przyjęty (odsyłacz —
   najnowszy z nich); zakres korekty podpowiada porównanie kanonicznych części z ostatnim złożonym plikiem okresu z bazy
   plików; pola użytkownika — z ostatniego pliku okresu z deklaracją, bez niego `P_39` = „nadwyżka do przeniesienia”
   ostatniej złożonej deklaracji poprzedniego okresu rozliczeniowego. Pierwszy plik okresu (cel 1) zawsze z ewidencją
   i — gdy wzór ją przewiduje — deklaracją. Deklaracja wymaga pouczeń (400 `jpk_vat_instructions`). Niewysłany plik za
   okres → 409 `jpk_vat_unsent_exists`; `ReplaceUnsent` usuwa go w tej samej transakcji (`DeclarationService.AddGenerated`,
   blokada „Declarations”, idempotencja `OperationKind` „Declaration”). Uwagi: dokumenty bez wiersza ewidencji albo
   ujęte częściowo (stan „nie ustalono” wierszy z importu JPK nie jest brakiem), kontrahenci `BRAK`, w V7K — brak
   złożonego pliku albo zmieniona ewidencja wcześniejszych miesięcy kwartału.
4. **Utrwalenie oznaczeń KSeF** — status „Przyjęty” (ręcznie w tabeli deklaracji albo z bramki, ADR-074) zapisuje
   w wierszach ewidencji oznaczenie użyte w pliku (`tax.DeclarationEntries.KsefMarker`): wiersze bez oznaczenia,
   a utrwalone `DI` zmienia się na numer KSeF; `OFF`/`BFK` zostają.
5. **Program** — RAPORTY → „Plik JPK_VAT” (`JpkVatFileView`/`JpkVatFileViewModel`): miesiąc (domyślnie poprzedni), cel,
   zakres korekty, pola wyliczone i wpisywane, pouczenia, blokady i uwagi; „Wytwórz plik” zapisuje plik
   `JPK_V7M_RRRRMM_zlozenie|korekta_<data-czas>.xml` w `Dokumenty\[Firma]\Raporty\JPK`, tworzy podgląd HTML JpkViewer (ADR-072 §2.2)
   i wpisuje ścieżkę w tabeli deklaracji; niewysłany plik za okres — pytanie „Zastąpić?”.
6. **Porównanie z plikiem wzorcowym** (§10 pkt 3, 2026-12-11, tymczasowy test poza repozytorium, fikcyjna firma
   developerska usunięta po teście): import pliku właściciela za 10.2026 (3084 wiersze) → wytworzenie przez API →
   **część deklaracyjna identyczna**, **ewidencja: te same 3084 wiersze z tymi samymi danymi**, liczby wierszy i sumy
   kontrolne zgodne; różni się tylko kolejność (Lp.) — Vatowiec numeruje według ADR-069 §8 (data sprzedaży/wpływu),
   program źródłowy inaczej. Plik zgodny z XSD JPK_V7M(3).
7. **Zapis przestrzeni nazw** (polecenie właściciela 2026-12-11, zmiana techniczna) — przestrzeń nazw wzoru jest
   **domyślna** (`<JPK xmlns="…">`, elementy bez prefiksu), jak w pliku FakturaXL przyjętym przez MF (status 200, UPO);
   wcześniejszy zapis z prefiksem `tns:` był równoważny w XML. Adres przestrzeni bierze się ze schematu właściwego dla
   formy (`JpkV7Schema.Namespace`, V7M i V7K mają różne), typy MF zachowują prefiks `etd:`
   (`JpkV7Schema.TypesNamespace`). Zmiana wyłącznie w budowie `XDocument` — bez przeróbek tekstu pliku; treść,
   kolejność elementów i wyliczenia bez zmian. Czytniki plików JPK porównują nazwy lokalne, więc czytają oba zapisy.
8. **Zgodność z podglądem** (przegląd kodu 2026-12-24, F1) — podgląd zwraca odcisk treści pliku (bez chwili wytworzenia), a program
   odsyła go przy wytwarzaniu. Gdy ewidencja albo pola zmieniły się w tym czasie, plik nie powstaje (409 `jpk_vat_changed`), program pokazuje
   przeliczony podgląd, a użytkownik wytwarza plik jeszcze raz. Żądanie bez odcisku (starszy program) działa jak dotąd.

Testy: `JpkV7Tests` (jednostkowe, dane fikcyjne), `JpkVatFileSqlTests` (cały przebieg na fikcyjnej firmie, wymaga
`VATOWIEC_PROVISIONING_SQL=1`), `JpkVatDesktopTests` (ekran na atrapie API).

## 13. Wzór (2) — okresy od stycznia 2022 do stycznia 2026 (polecenie właściciela 2026-12-31)

Program wytwarzał pliki dopiero od lutego 2026, więc stycznia 2026 ani korekt starszych miesięcy nie dało się w nim złożyć. Zakres okazał się niewielki: ewidencja liczy kwoty
od października 2020 (ADR-069 §14.6), a wzór (2) różni się od (3) kilkoma polami.

### 13.1. Zasada doboru wzoru

O wzorze decyduje **miesiąc, za który jest plik**, nie dzień wytworzenia ani cel. Źródło: broszura MF „JPK_VAT z deklaracją od 1 lutego 2026 r.” (s. 3): wzór (1) — 10.2020–12.2021,
(2) — 01.2022–01.2026, (3) — od 02.2026. Korekta złożona dziś za styczeń 2026 powstaje więc według wzoru (2).

| Miesiąc | JPK_V7M | JPK_V7K |
|---|---|---|
| styczeń 2026 | (2): ewidencja i deklaracja VAT-7 (22) | (2): sama ewidencja |
| luty 2026 | (3): ewidencja i deklaracja VAT-7 (23) | (3): sama ewidencja |
| marzec 2026 | (3): ewidencja i deklaracja VAT-7 (23) | (3): ewidencja marca i deklaracja VAT-7K (17) za cały kwartał, także ze stycznia |

Podatek od niezwróconej kaucji za 2025 r. wykazuje się w ewidencji za luty 2026 (§ 2a rozporządzenia, Dz.U. 2025 poz. 1800), więc w styczniu pola K_360 nie brakuje.

### 13.2. Różnice wzoru (2) względem (3)

Porównano schematy MF (`…/2021/12/27/11148` i `…/11149` z `…/2025/12/19/14090` i `…/14089`); test sprawdza, że definicje różnią się dokładnie tak jak schematy.

- Nie ma numeru KSeF ani oznaczeń OFF, BFK, DI. Ich brak nie wstrzymuje pliku.
- Nie ma `K_360` i `P_360`.
- Jest termin zwrotu 60 dni (`P_57`), którego nie ma we wzorze (3).
- Nazwa kontrahenta ma najwyżej 256 znaków (we wzorze (3) — 512).

### 13.3. Rozwiązanie

1. **Dwie nowe definicje programu** (ADR-089): JPK_V7M (2) i JPK_V7K (2), od 202201 do 202601. Definicje (3) nadal zaczynają się od 202602 i dają te same pliki co do bajta. Obie
   wersje tworzy jedna metoda `JpkDefinitionDefaults.Vat`, a różnice podaje wyłącznie `JpkV7Fields` (`MissingField`, `HasKsefMarkers`, `MaxNameLength`).
2. **Nic nie znika po cichu.** Kwota albo termin zwrotu, na które wzór danego miesiąca nie ma pola (np. K_360 w styczniu, 60 dni w lutym), wstrzymuje plik z opisem. Ekran podaje tylko
   terminy zwrotu dostępne w wybranym miesiącu. W katalogu danych definicji doszła nazwa `deklaracja.p_57`.
3. **Oznaczenia KSeF.** `tax.DeclarationEntries.KsefMarker` pliku (2) jest puste, więc status „Przyjęty” nie utrwala w ewidencji oznaczenia, którego w pliku nie było.
4. **Porównanie ze złożonym plikiem** używa wzoru miesiąca, którego dotyczy. Marzec 2026 porównuje styczeń z wzorem (2); wspólny wzór kwartału pokazywałby różnicę zawsze. Program
   umie też teraz powiedzieć, czy ewidencja miesięcy 01.2022–01.2026 różni się od wysłanego pliku (ADR-092 §11.25, ADR-100).
5. **Złożenie czy korekta** — bez zmian: rozstrzyga tabela deklaracji. Za miesiące wzoru (2) bez złożonego pliku w tabeli program uprzedza, że powstanie złożenie, i każe najpierw dodać
   plik wysłany z innego programu (RAPORTY → Deklaracje). Uwaga nie wstrzymuje pliku.
6. Okresy sprzed stycznia 2022 (wzór (1)) zostają poza programem: plik nie powstaje, a komunikat to wyjaśnia. Bez migracji bazy.

### 13.4. Sprawdzenie

`JpkV7SecondVersionTests`: styczeń, luty i marzec 2026 miesięcznie i kwartalnie, granice okresów, korekty z lat 2022–2026, różnice definicji i schematów; każdy plik przechodzi przez schemat
MF swojego miesiąca. `JpkVatFileSqlTests`: cały I kwartał 2026 w JPK_V7K na bazie testowej, z korektą stycznia. `JpkVatFile_RefundTermFollowsMonth_InRealWindow`: terminy zwrotu na ekranie.
Porównanie lokalne, poza repozytorium: ewidencje z trzech plików JPK_V7K właściciela (styczeń, luty, marzec 2026) zbudowane od nowa mają te same wiersze i sumy.
Próby na bramce MF nie było. Specyfikacja usług JPK 5.8.0 wymienia JPK_V7M(2) i JPK_V7K(2) wśród przyjmowanych plików.
