# ADR-096 — informacja podsumowująca VAT-UE i korekta VAT-UEK

Status: **PRZYJĘTY** 2026-12-25 („Akceptuję ADR-096, wdrażaj, rób commity i pushe”), wdrożony tego samego dnia (§6). Podstawa: decyzja właściciela 2026-12-25 „zaczynamy od kursów walut i VAT-UE”; wymaganie `VAT-009`, które wymaga
zaakceptowanej listy przypadków. Wdrożony po [ADR-095](ADR-095-kurs-waluty-dokumentu.md), bo kwoty VAT-UE są w złotych.

## 1. Przepisy i wzór

- Art. 100–101 ustawy o VAT (t.j. Dz.U. 2026 poz. 1263): zawsze za miesiąc, do 25. dnia następnego miesiąca, za miesiąc powstania obowiązku podatkowego.
  Także firma z JPK_V7K składa VAT-UE co miesiąc.
- Wzory (Dz.U. 2022 poz. 332), obowiązujące od czerwca 2020 r.: `VAT-UE (5)`, schemat 2-0E, [CRD 2021/01/12/10293](http://crd.gov.pl/wzor/2021/01/12/10293/schemat.xsd)
  i `VATUEK (5)`, schemat 2-1E, [CRD 2021/01/26/10316](http://crd.gov.pl/wzor/2021/01/26/10316/schemat.xsd).
- Kwoty w pełnych złotych, mogą być ujemne. Jeden wiersz na kraj, numer i znacznik transakcji trójstronnej.

## 2. Zakres przypadków

| Część | Co obejmuje | Skąd w ewidencji VAT |
|---|---|---|
| C | WDT | `K_21` |
| C, trójstronna | dostawa polskiego podatnika drugiego w kolejności | część `K_11` z oznaczeniem `TT_D` |
| D | WNT | `K_23` |
| D, trójstronna | nabycie drugiego w kolejności | `K_23` z oznaczeniem `TT_WNT` |
| E | usługi dla podatników z UE (art. 100 ust. 1 pkt 4) | `K_12` |

**Poza zakresem:** część F (magazyn call-off stock), którą program zgłosi jako nieobsługiwaną. Importu usług nabywca w VAT-UE nie wykazuje.

## 3. Rozwiązanie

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

## 4. Czego nie potwierdziliśmy

Program działa według przyjętych założeń, a przed pierwszą prawdziwą wysyłką warto je sprawdzić u doradcy albo w Krajowej Informacji Skarbowej.

- Rabat w bieżącym VAT-UE potwierdza tylko źródło wtórne. Interpretacji KIS nie znaleźliśmy.
- Ostatni podatnik w transakcji trójstronnej: ma WNT w `K_23`, ale objaśnienia do wzoru nie mówią wprost o części D. Broszura MF do JPK_V7 (2026)
  podaje, że `K_23` będzie porównywane z VAT-UE, co przemawia za wykazaniem. Program pyta użytkownika.
- Pozycja złożona wcześniej, której ma już nie być: w VAT-UEK ma samo „było”. Schemat na to pozwala, a objaśnienia tego przypadku nie opisują.
- Sposób zaokrąglania: przepisy i objaśnienia go nie podają. Przyjęta suma na kontrahenta to nasz wybór.
- Czy strona do wysyłki plików przyjmuje VAT-UE — nie próbowaliśmy. Pierwszą próbę zrobi właściciel.
- Słownik krajów `KodyKrajowUE_v3-0E.xsd` pochodzi z archiwum internetowego, bo adres w CRD
  przekierowuje na ePUAP. Oba główne schematy porównaliśmy z CRD 2026-12-25 — są zgodne co do bajta.

## 5. Zmiany w przyszłości

Od 1 lipca 2028 r. z przepisów znika część call-off stock (Dz.U. 2026 poz. 1509). Od 1 lipca 2030 r. dyrektywa 2025/516 zastępuje informacje
podsumowujące raportowaniem cyfrowym. Wzór trzymamy więc jako wersję z okresem obowiązywania.

## 6. Wdrożenie (2026-12-25)

- **Wyliczenie:** wyłącznie `EuSummaryCalculator` (Core.Application, bez bazy), z wierszy strony sprzedaży ewidencji, bo tam jest też podatek należny od
  nabyć. Faktury do paragonów (`FP`) nie wchodzą, tak jak do sum JPK. Dostawa trójstronna to `K_11` bez `K_12` w wierszu z `TT_D`.
- **Co wstrzymuje plik:** brak numeru VAT UE, błędny numer, numer polski, usługa dla numeru z prefiksem `XI` i nierozstrzygnięte nabycie trójstronne
  (dokument z opisem `TRIANGULAR` bez oznaczenia `TT_WNT`). Kwota, która zaokrągla się do 0 zł, nie ma pozycji w pliku, a program o tym mówi.
- **Decyzje przy dokumentach** („Nie wykazuj” z powodem, „Wykaż”) są w tabeli `tax.EuSummaryDecisions`, osobno dla każdej części, z historią zmian.
- **Plik** buduje, sprawdza i odczytuje `EuSummaryFile`. Nie powstaje z definicji ADR-089, bo to e-Deklaracja: ma inny element główny, inną bramkę
  i grupy „było/jest” wyliczane z poprzednich plików. Wzory według miesiąca podaje `EuSummaryForms` (od 01.2021 do 06.2028).
- **„Było” w korekcie** wynika z plików ze statusem wysłany, przetwarzany albo przyjęty: z VAT-UE i kolejnych VAT-UEK. Gdy pliku nie da się odczytać
  albo korekty nie układają się w ciąg, program wstrzymuje korektę i mówi, które statusy sprawdzić.
- **Zapis** robi `EuSummaryService` razem z `DeclarationService.AddGenerated`: baza plików, Deklaracje, katalog `Raporty\VAT-UE`. Do Deklaracji można też
  dopisać VAT-UE złożone w innym programie, a korekta je uwzględni.
- **Bramka JPK omija te pliki:** program ich nie wysyła i nie pyta o ich status. Numer referencyjny, status i UPO wpisuje użytkownik. Przy UPO program
  nie porównuje skrótu pliku, bo podpis powstaje dopiero na stronie ministerstwa i treść wysłana różni się od zapisanej.
- **Ekran** RAPORTY → „VAT-UE” (`EuSummaryViewModel`): pozycje u góry, dokumenty zaznaczonej pozycji pod nimi, uwagi i porównanie z JPK_VAT w drugiej
  zakładce. Zawsze jeden miesiąc.
- **Baza firmy:** migracja `EuSummaryAdr096`. Istniejących danych nie zmienia.
- **Testy:** `EuSummaryTests` (wyliczenie, plik, korekta), `EuSummarySqlTests` (ewidencja, decyzje, plik, korekta), `EuSummaryDesktopTests` (ekran).
- **Instrukcja:** [docs/vat-ue.md](../vat-ue.md).
