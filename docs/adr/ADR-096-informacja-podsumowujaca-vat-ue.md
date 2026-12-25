# ADR-096 — informacja podsumowująca VAT-UE i korekta VAT-UEK

Status: **PROPOZYCJA** (2026-12-25). Podstawa: decyzja właściciela 2026-12-25 „zaczynamy od kursów walut i VAT-UE”; wymaganie `VAT-009`, które wymaga
zaakceptowanej listy przypadków. Wdrożenie po [ADR-095](ADR-095-kurs-waluty-dokumentu.md), bo kwoty VAT-UE są w złotych.

## 1. Przepisy i wzór

- Art. 100–101 ustawy o VAT (t.j. Dz.U. 2026 poz. 1263): zawsze za miesiąc, do 25. dnia następnego miesiąca, za miesiąc powstania obowiązku podatkowego.
  Także firma z JPK_V7K składa VAT-UE co miesiąc.
- Wzory (Dz.U. 2022 poz. 332), obowiązujące od czerwca 2020 r.: `VAT-UE (5)`, schemat 2-0E, [CRD 2021/01/12/10293](http://crd.gov.pl/wzor/2021/01/12/10293/schemat.xsd)
  i `VATUEK (5)`, schemat 2-1E, [CRD 2021/01/26/10316](http://crd.gov.pl/wzor/2021/01/26/10316/schemat.xsd).
- Kwoty w pełnych złotych, mogą być ujemne. Jeden wiersz na kraj, numer i znacznik transakcji trójstronnej.

## 2. Proponowany zakres przypadków

| Część | Co obejmuje | Skąd w ewidencji VAT |
|---|---|---|
| C | WDT | `K_21` |
| C, trójstronna | dostawa polskiego podatnika drugiego w kolejności | część `K_11` z oznaczeniem `TT_D` |
| D | WNT | `K_23` |
| D, trójstronna | nabycie drugiego w kolejności | `K_23` z oznaczeniem `TT_WNT` |
| E | usługi dla podatników z UE (art. 100 ust. 1 pkt 4) | `K_12` |

**Poza zakresem:** część F (magazyn call-off stock), którą program zgłosi jako nieobsługiwaną. Importu usług nabywca w VAT-UE nie wykazuje.

## 3. Propozycja

1. **Źródłem są wiersze ewidencji VAT miesiąca**, nie dokumenty, więc VAT-UE zgadza się z JPK_V7. Suma groszy na kontrahenta, zaokrąglona raz.
2. **Program niczego nie pomija po cichu.** Wstrzymuje plik i wskazuje dokumenty, gdy kontrahent nie ma numeru VAT UE albo numer ma zły format. Usługi
   zwolnione albo ze stawką 0% w kraju nabywcy użytkownik wyłącza sam przy dokumencie, z powodem.
3. **Ekran RAPORTY → „VAT-UE”** pokazuje wiersze kontrahentów, dokumenty każdego z nich i porównanie z `K_12`, `K_21` i `K_23`. Różnica ma wyjaśnienie.
   Miesiąc bez transakcji nie ma pliku.
4. **Plik XML** sprawdzony oficjalnym XSD wbudowanym w program trafia do Deklaracji, bazy plików firmy i `Raporty\VAT-UE` (jak JPK, ADR-072 i ADR-073).
5. **Korekta VAT-UEK:** program porównuje stan bieżący z ostatnią złożoną informacją i pokazuje pozycje „było” i „jest”. Rabat albo zwrot po dostawie trafia
   do bieżącego VAT-UE, także z kwotą ujemną, bo wynika z miesiąca wiersza w ewidencji. VAT-UEK poprawia błąd.
6. **Wysyłka w dwóch krokach.** VAT-UE idzie przez bramkę e-Deklaracje, inną niż bramka JPK. Najpierw plik do ręcznego wysłania na
   [stronie Ministerstwa Finansów](https://klient-eformularz.mf.gov.pl/declaration-client/upload), z ręcznym wpisaniem numeru i UPO. Wysyłka z programu
   później, po próbie na bramce testowej.

## 4. Do sprawdzenia przed wdrożeniem

- Rabat w bieżącym VAT-UE potwierdza tylko źródło wtórne. Interpretacji KIS nie znaleźliśmy.
- Ostatni podatnik w transakcji trójstronnej: ma WNT w `K_23`, ale nie potwierdziliśmy ujęcia w części D. Program zapyta użytkownika.
- Sposób zaokrąglania: przepisy i objaśnienia go nie podają. Przyjęta suma na kontrahenta to nasz wybór.
- Czy strona do wysyłki plików przyjmuje VAT-UE — nie próbowaliśmy.
- Słownik krajów `KodyKrajowUE_v3-0E.xsd` pochodzi z archiwum internetowego, bo CRD było niedostępne. Przed wbudowaniem porównać z CRD.

## 5. Zmiany w przyszłości

Od 1 lipca 2028 r. z przepisów znika część call-off stock (Dz.U. 2026 poz. 1509). Od 1 lipca 2030 r. dyrektywa 2025/516 zastępuje informacje
podsumowujące raportowaniem cyfrowym. Wzór trzymamy więc jako wersję z okresem obowiązywania.
