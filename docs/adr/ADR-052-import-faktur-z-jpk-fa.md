# ADR-052: import faktur sprzedaży z pliku JPK_FA

Data: 2026-11-30. **Status: PROPOZYCJA — do oceny właściciela.**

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
   Uzupełniamy tylko dokumenty bez pozycji (nie nadpisujemy ręcznych zmian);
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
