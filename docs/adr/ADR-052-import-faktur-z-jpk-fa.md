# ADR-052: import faktur sprzedaży z pliku JPK_FA

Data: 2026-11-30. **Status: PRZYJĘTY (2026-12-12, potwierdzenie właściciela: „Potwierdza, przyjęty 052”) i WDROŻONY 2026-11-30
(pkt 6)** według decyzji właściciela z pkt 4 i 7.

Powiązane:

- ADR-049 (tabele dokumentów);
- ADR-051 (import rejestru VAT z JPK_V7M/V7K — wspólne zasady: podgląd,
  kontrahenci, GUS, historia importów).

## 1. Po co

Właściciel chce zasilić kartotekę dokumentów pełnymi fakturami sprzedaży
z innego programu. JPK_FA zawiera to, czego brakuje w JPK_V7: pozycje
faktur, stopkę VAT według stawek, adresy stron, oznaczenia (adnotacje)
i powiązania korekt.

## 2. Co jest w pliku (na podstawie schematu XSD)

Sprawdzone na oficjalnym schemacie `Schemat_JPK_FA(4)_v1-0.xsd` (przestrzeń
nazw `http://jpk.mf.gov.pl/wzor/2022/02/17/02171/`, strona KAS „Struktury
JPK”) i na dwóch próbnych plikach jednej firmy za kwiecień–czerwiec 2026
(34 faktury, około 90 pozycji). Pliki nie trafiają do repozytorium.

- Nagłówek: kod `JPK_FA (4)`, wariant 4, okres `DataOd`–`DataDo` (zwykle
  kwartał albo miesiąc, nie okres VAT), NIP i adres podmiotu.
- `Faktura` (nagłówek faktury):
  - waluta, data wystawienia (`P_1`), numer (`P_2A`), data sprzedaży
    (`P_6`);
  - nabywca: nazwa (`P_3A`), adres jednym tekstem (`P_3B`), prefiks
    VAT UE (`P_5A`) i numer (`P_5B`); sprzedawca: nazwa, adres, NIP
    (`P_3C`, `P_3D`, `P_4A`, `P_4B`) — to zawsze firma z pliku;
  - stopka według stawek: `P_13_1`…`P_13_7` (netto) i `P_14_1`…`P_14_5`
    (VAT), `P_14_xW` (VAT w PLN przy walucie obcej), `P_15` (należność
    ogółem);
  - adnotacje `true`/`false`: metoda kasowa (`P_16`), samofakturowanie
    (`P_17`), odwrotne obciążenie (`P_18`), podzielona płatność (`P_18A`),
    zwolnienie (`P_19` z podstawą `P_19A`/`B`/`C`), egzekucja (`P_20`),
    przedstawiciel podatkowy (`P_21`), nowe środki transportu (`P_22`),
    procedura uproszczona (`P_23`), procedury marży (`P_106E_2`, `P_106E_3`);
  - rodzaj: `VAT`, `KOREKTA`, `ZAL`; przy korekcie przyczyna, numer
    i okres faktury korygowanej; numery faktur zaliczkowych.
- `FakturaWiersz` (pozycja): numer faktury (`P_2B`), nazwa (`P_7`),
  jednostka (`P_8A`), ilość (`P_8B`), cena netto i brutto (`P_9A`, `P_9B`),
  rabat (`P_10`), wartość netto i brutto (`P_11`, `P_11A`), stawka (`P_12`:
  23, 22, 8, 7, 5, 4, 3, 0, zw, oo, np).
- Sumy kontrolne: liczba i suma `P_15` faktur, liczba i suma `P_11` pozycji.

Wnioski:

1. JPK_FA to wyłącznie **sprzedaż** firmy. Nie ma okresu VAT ani pól K,
   więc import **nie tworzy wierszy rejestru VAT** (to robi JPK_V7).
2. Adres nabywcy jest jednym tekstem. Kod pocztowy (`NN-NNN`) i miejscowość
   da się z niego wydzielić; reszta to ulica z numerem.
3. Ta sama faktura może już być w kartotece z importu JPK_V7 (nagłówek,
   nabywca, stopka z pól K, bez pozycji) — pkt 4, pytanie 1.

## 3. Propozycja

- Ten sam ekran co ADR-051, rozpoznający rodzaj pliku (JPK_V7 albo JPK_FA),
  z podglądem przed zapisem i historią importów.
- Dokument: rodzaj FS / FKS / FZS według `RodzajFaktury`; numer, daty,
  waluta, kwota należności; strony (sprzedawca = firma, nabywca
  = kontrahent); pozycje; stopka VAT z `P_13_x`/`P_14_x`; adnotacje jako
  opisy dokumentu (rodzaje opisów z ADR-049: CASH, SELFBILL, SPLITPAY,
  EXEMPT_*, TRIANGULAR, NST…); korekta — powiązanie z fakturą korygowaną
  (numer, przyczyna, okres), także gdy tej faktury nie ma w kartotece.
- Kontrahenci jak w ADR-051 (zakładanie brakujących, opcjonalnie GUS), ale
  z adresem z pliku zamiast pustego.
- Sumy kontrolne blokują import przy niezgodności.

## 4. Decyzje właściciela (2026-11-30)

1. Faktura już w kartotece (np. z JPK_V7) jest **uzupełniana**: pozycje,
   adnotacje, powiązania, stopka VAT z JPK_FA zamiast wyliczonej z pól K.
   Uzupełniamy tylko dokumenty bez pozycji (nie nadpisujemy ręcznych zmian;
   od 2026-12-31 treść dokumentu z pozycjami zastępujemy po zgodzie użytkownika,
   ADR-092 §11.30);
   wiersze rejestru VAT zostają. Kolejność importów JPK_V7 i JPK_FA nie ma
   więc znaczenia.

2. Adres nabywcy z faktury trafia do kartoteki **tylko, gdy kontrahent nie
   ma adresu rejestrowego** (także kontrahent założony wcześniej z JPK_V7).
   Istniejących adresów import nie zmienia. Adres tekstowy dzielimy na kod
   pocztowy, miejscowość i ulicę z numerem; gdy się nie da — cały tekst do
   pola ulicy.
3. **Adres z datą obowiązywania** (plik jest historyczny, adres dziś może
   być inny): wdrażamy z ADR-050 kolumnę „obowiązuje od” adresu
   (`ContractorAddresses.ValidFrom`). Data: data sprzedaży (`P_6`), a gdy
   jej brak — data wystawienia (`P_1`). Ten sam adres na kilku fakturach —
   jedna wersja z datą najwcześniejszej faktury.
4. **Różne adresy jednego nabywcy w pliku** zapisujemy jako kolejne wersje,
   każdą od daty pierwszej faktury z tym adresem. Adresem domyślnym jest
   najnowsza wersja.

5. **Import nie zakłada towarów i usług.** Pozycja ma nazwę, jednostkę,
   cenę i stawkę wprost, bez powiązania z kartoteką. Kartoteka towarów jest
   pomocą przy ręcznym wprowadzaniu i wystawianiu faktur; o zapisaniu
   pozycji w kartotece decyduje użytkownik jawnie — przyciskiem przy
   pozycji w formularzu dokumentu („Zapisz w kartotece towarów”).
   Gospodarki magazynowej nie przewidujemy.

## 6. Wdrożenie

### 6.1. Baza (2026-11-30)

Migracja firm `DocumentImportJpkFa`: `core.ContractorAddresses.ValidFrom`
(data, z ADR-050 — tylko adres; historia nazwy nadal czeka), w historii
importów `doc.VatRegisterImports` okres pliku (`DateFrom`, `DateTo`) i liczba
dokumentów uzupełnionych (`DocumentsCompleted`). Import JPK_FA zapisuje się
w tej samej historii co JPK_V7 (`FormCode = JPK_FA (4)`, `Period` = miesiąc
`DataOd`); ponowny import JPK_V7 zastępuje tylko importy JPK_V7.

### 6.2. API (2026-11-30)

- `JpkFaParser`, `JpkFaMapping`, `JpkFile.Kind` (`Core.Application/JpkFa.cs`):
  JPK_FA tylko w wariancie 4; sumy kontrolne faktur (`P_15`) i pozycji
  (`P_11`) blokują import; pozycje bez faktury w pliku — błąd.
- Te same endpointy co ADR-051 (`/vat-register/imports…`); rodzaj pliku
  rozpoznawany po kodzie formularza. Wspólne z JPK_V7: kontrola NIP firmy,
  dopasowanie i zakładanie kontrahentów (`ContractorIndex`,
  `CreateContractors`), kolejka GUS.
- Faktura dopasowana po numerze (sprzedaż firmy). Nowa — pełny dokument;
  istniejąca bez pozycji — uzupełnienie (rodzaj z JPK_FA, puste pola
  nagłówka, pozycje, stopka zastąpiona, opisy i powiązania gdy brak, strony
  gdy brak; historia zmian „Update”); z pozycjami — bez zmian.
  Od 2026-12-24 (przegląd `98c977d`, R07 i R09): ten sam numer to ta sama faktura
  tylko przy zgodnej dacie i kwocie (`SameInvoice`, ADR-055 §12); przy różnicy powstaje
  osobny dokument z opisem w „Wymaga uwagi”. Gdy dokumentów o numerze faktury
  korygowanej albo zaliczkowej jest kilka, powiązanie ma sam numer, a właściwy
  dokument wskazuje użytkownik.
- Rozstrzygnięcia pól wieloznacznych w stopce: `P_13_4` — odwrotne
  obciążenie, gdy pozycje mają „oo” albo VAT 0, inaczej ryczałt taksówek 4%;
  `P_13_5` — OSS, gdy `P_14_5` ≠ 0, inaczej usługi UE (prefiks VAT UE
  nabywcy) albo poza krajem; `P_13_6` — WDT przy nabywcy z UE, inaczej 0%
  krajowe. Kwoty w walucie faktury, VAT w PLN z `P_14_xW`.
- Adnotacje → opisy dokumentu (CASH, SELFBILL, SPLITPAY, TRIANGULAR,
  EXEMPT_*, NST; pozostałe jako DESC z opisem). Korekta → powiązanie COR
  (numer, przyczyna, okres), zaliczki → ADV; dokument wskazywany, gdy jest
  w kartotece.
- Stawka niejednoznaczna w stopce (7% czy 8%, 22% czy 23%) nie odrzuca pliku:
  dokument zapisuje się bez stawki, z opisem w „Wymaga uwagi” (2026-12-24,
  ADR-051 §4 pkt 2).
- Faktura bez NIP nabywcy — dokument bez nabywcy, nazwa i adres w uwagach.
- Próba na plikach właściciela (wycofana): 34 faktury, 26 kontrahentów
  z adresami, bez ostrzeżeń o stawkach i walutach.

### 6.3. Ekrany (2026-11-30)

- DOKUMENTY → Import z JPK (rejestr VAT, faktury): ten sam ekran co
  ADR-051; podgląd JPK_FA pokazuje okres pliku, faktury i pozycje,
  dokumenty nowe / do uzupełnienia / kompletne, nowych kontrahentów i adresy
  do dopisania; historia — okres pliku i liczba uzupełnionych.
- Kartoteka kontrahenta → Adresy: pole „Obowiązuje od”; lista adresów
  pokazuje datę.
- Formularz dokumentu → Pozycje: przycisk „Zapisz w kartotece towarów”
  (nazwa, jednostka, stawka i kategoria VAT pozycji); aktywny tylko dla
  pozycji z nazwą i bez powiązanego towaru.

### 6.4. Wariant 3 i adresy z prawdziwych plików (2026-11-30)

- Przyjmujemy też JPK_FA(3) (schemat `Faktury_VAT_-JPK_FA(3).xsd`,
  przestrzeń `http://jpk.mf.gov.pl/wzor/2019/09/27/09271/`, strona KAS
  „Struktury JPK”). Porównanie ze schematem wariantu 4: te same pola faktur
  i pozycji, w wariancie 3 brak tylko `P_14_5` i `P_12_XII`; różnice opisów
  to doprecyzowania (korekty, podzielona płatność), nie inne znaczenie.
- Adresy w plikach programów mają postać „ulica nr, NN-NNN, Miejscowość,
  województwo, powiat …, gmina …, poczta …, Polska”, czasem bez przecinków
  po miejscowości. Miejscowość kończy się przed nazwą województwa albo
  słowem powiat/gmina/poczta; województwo trafia do pola regionu adresu;
  nazwa kraju na końcu jest pomijana.
- **Decyzja właściciela (2026-11-30): stopka uzupełniana z pozycji.**
  Pola `P_13_5`, `P_13_6`, `P_13_7` są w schemacie opcjonalne i programy je
  pomijają (w próbnym JPK_FA(3) brakowało `P_13_7`, choć pozycje miały
  stawkę „zw”). Gdy pole jest puste, a pozycje mają stawkę np / 0 / zw,
  wiersz stopki powstaje z sumy netto tych pozycji (kategoria jak dla pola).
  Podgląd importu wymienia faktury, których to dotyczy.

## 7. Próby na plikach właściciela (2026-11-30)

Pliki leżą w nieśledzonym `materiały/`; tu tylko wyniki, bez danych podatnika.
Wszystkie pochodzą z jednej firmy (osoba fizyczna, NIP zgodny z kartoteką),
za okres 2026-04-01 – 2026-06-30, wytworzone programem FakturaXL.

| Plik | Wariant | Faktury | Pozycje | Zawartość |
|---|---|---|---|---|
| 1 | JPK_FA(4) | 4 | 4 | faktury sprzedaży firmy |
| 2 | JPK_FA(4) | 30 | 84 | faktury **zakupu** (pkt 7.1) |
| 3 | JPK_FA(3) | 4 | 4 | te same faktury co plik 1 |
| 4 | JPK_FA(3) | 30 | 84 | te same faktury co plik 2 |

Sprawdzone:

1. Wszystkie cztery pliki przechodzą odczyt i sumy kontrolne; stawki
   i waluty są w słownikach (próby w transakcji wycofywanej, test
   `OptionalLocalSamples_*` z `VATOWIEC_JPK_FA_SAMPLES`).
2. Warianty 3 i 4 tej samej faktury różnią się tylko tym, że wariant 3
   pomija `P_13_7` (sprzedaż zwolniona) oraz zapisem adresu (przecinki po
   miejscowości). Stąd decyzja o stopce z pozycji (pkt 6.4): uzupełnione są
   dokładnie dwie faktury, z kwotą równą `P_13_7` z wariantu 4.
3. Import obu wariantów tej samej faktury nie dubluje dokumentów — drugi
   plik zastaje faktury z pozycjami i je pomija.
4. Rozbiór adresów sprawdzony na wszystkich adresach z plików (pkt 6.4).
5. Właściciel zaimportował pliki 3 i 4 do bazy firmy: 34 dokumenty,
   19 nowych kontrahentów (pozostali byli już z JPK_V7).

### 7.1. Zauważony problem: FakturaXL i faktury zakupu w JPK_FA

FakturaXL eksportuje rejestr **zakupów** w strukturze JPK_FA, wstawiając
dostawcę w pola nabywcy (`P_3A`, `P_3B`, `P_5B`), a firmę w pola sprzedawcy
(`P_3C`, `P_3D`, `P_4B`). Z danych pliku nie da się tego odróżnić od
sprzedaży (te same pola, ten sam NIP podmiotu w `P_4B`). Taki plik
importuje się jako faktury sprzedaży z dostawcą jako nabywcą — błędnie.

Zdaniem właściciela JPK_FA dotyczy wyłącznie faktur sprzedaży (wystawionych
przez podatnika); faktur zakupu w tej strukturze nie przekazuje się urzędowi,
także na żądanie. Schemat to potwierdza: `P_3C`/`P_4B` opisuje sprzedawcę,
a nagłówek — podmiot, którego dotyczy plik.

Decyzja właściciela (2026-11-30): **zostawiamy bez zmian** — import
traktuje JPK_FA jako sprzedaż; nie dodajemy opcji „faktury zakupu”. Pliku
zakupów z FakturaXL nie należy importować. Inny program nie wytworzył
właścicielowi JPK_FA zakupów do porównania.

Skutek w bazie deweloperskiej firmy: import pliku 4 (nr 5 w historii
importów) założył 30 dokumentów jako faktury sprzedaży; dokumenty zostały
w bazie, kontrahenci z tego importu są poprawni (to rzeczywiści dostawcy
z ich adresami). Usunięcie tych dokumentów — w razie potrzeby, osobno.
