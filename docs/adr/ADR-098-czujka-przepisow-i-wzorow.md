# ADR-098: czujka przepisów, wzorów MF i API KSeF

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj”. Wdrożony tego samego dnia.

## 1. Po co

Zmiana ustawy, wzoru JPK albo API KSeF psuje program po cichu. Przykład: od 17 do 22
grudnia 2026 KSeF podawał złe daty wystawienia, a informacja była tylko w dzienniku zmian
MF (ADR-055 §13). Dotąd ktoś musiał sam zajrzeć do źródła.

## 2. Co robi

GitHub Actions (`.github/workflows/czujka.yml`) w poniedziałki i czwartki uruchamia
`tools/watch/watch_sources.py`. Skrypt czyta źródła z `sources.json` i porównuje je
z `known.json`. Każda nowa pozycja to zgłoszenie z etykietą `czujka`.

| Źródło | Co jest zmianą |
| --- | --- |
| ELI Sejmu — 12 ustaw i rozporządzeń | nowy akt zmieniający, wykonawczy albo tekst jednolity |
| ELI Sejmu — tytuły aktów | nowe obwieszczenie (limit składki zdrowotnej, odsetki, stawki VAT, zwolnienia z JPK) |
| strony MF ze strukturami JPK | nowy wzór |
| dokumentacja KSeF | nowy wzór faktury albo UPO, nowa wersja API |
| OpenAPI KSeF (produkcja i test) | inna treść operacji, których używa program |
| wzory XSD, których kopie ma program | inny plik pod tym samym adresem |
| kalendarz | od listopada do stycznia: przypomnienie o wzorach PIT i obwieszczeniach na nowy rok |

## 3. Zasady

1. Czujka tylko zawiadamia. Niczego w programie nie zmienia i nie ocenia, czy zmiana nas dotyczy.
2. Źródło niedostępne albo w innym układzie to ostrzeżenie i czerwony bieg, nigdy zgłoszenie.
3. Tytuł zgłoszenia o tej samej zmianie jest stały, więc zgłoszenie nie powtarza się nawet po zamknięciu.
4. Po obejrzeniu zmian stan zapisuje człowiek albo agent: `python tools/watch/watch_sources.py --save`,
   w commicie razem ze zmianą programu.
5. Nowy wzór, akt albo operacja KSeF używana przez program musi trafić do `sources.json`.
6. Zgłoszenia czujki ocenia nocne zadanie na komputerze właściciela (polecenie właściciela 2026-12-30; wcześniej je
   pomijało). Skrypt pobiera pełną treść nowych aktów i plików, a Claude ocenia je i przygotowuje Pull Request z tabelą
   wyników (jak w §6), poprawkami opisów i nowym `known.json`. Zmian stawek, terminów, wzorów ani operacji KSeF nie
   wprowadza: opisuje je i zadaje pytanie, a taka pozycja nie trafia do `known.json`. Zgłoszenie zamyka się dopiero, gdy
   właściciel scali Pull Request.

## 4. Czego nie robi

Katalogu Centralnego Repozytorium Wzorów nie da się czytać skryptem, więc nowych wzorów
PIT i VAT-UE nie wykryje — stąd przypomnienie. Nie czyta komunikatów i objaśnień MF.

Strony `www.gov.pl` i `crd.gov.pl` nie odpowiadają serwerom GitHuba (dwa biegi 2026-12-26).
Bieg na GitHubie pomija te 10 źródeł i wypisuje, czego nie sprawdził. To samo polecenie
uruchomione na komputerze w Polsce sprawdza wszystkie 35:
`python tools/watch/watch_sources.py --issues`.

Od 2026-12-26 robi to co noc zadanie na komputerze właściciela, przed naprawą zgłoszeń
(polecenie właściciela). Tytuł zgłoszenia jest wspólny, więc oba biegi nie zgłaszają tej samej
zmiany dwa razy. Wynik jest w dzienniku nocnego zadania. Błąd czujki nie zatrzymuje naprawy.

Testy: `python -m unittest discover -s tools/watch` (odpowiedzi fikcyjne, bez sieci).
Lista źródeł i sposób odczytu stron MF pochodzą z eLiczydła (MIT).

## 5. Rok 2027 — wynik sprawdzenia (2026-12-26, zgłoszenie #6)

| Temat | Akt | Program |
|---|---|---|
| PIT-28 (28), PIT-36 (32), PIT-36L (21), PIT/B (23), PIT/O (31) za 2026 r. | wzory CRD z września i października 2026 | ma te wzory; nowszych nie znaleziono |
| VAT-UE (5), VAT-UEK (5) | Dz.U. 2026 poz. 1509 | bez zmian; magazyn call-off stock znika dopiero od 1.07.2028 |
| Limit składki zdrowotnej 15 100 zł | M.P. 2026 poz. 1163 | jest w regułach 2027 |
| Najem dla podmiotu powiązanego 15% i 17% | Dz.U. 2026 poz. 1585 | jest w regułach 2027 |
| Stawka amortyzacji do terminu zeznania; limity aut bez zmian | Dz.U. 2026 poz. 1585 | jest w regułach 2027 |
| Zasady składki zdrowotnej | Dz.U. 2026 poz. 1713 | bez wpływu, zmieniają się zwroty nadpłat |
| Ustawa o VAT: skład VAT, nowy załącznik nr 15, kasy | Dz.U. 2026 poz. 1270 | bez zmian w programie; „Załącznik nr 15” zaznacza użytkownik |
| Kary za błędy w KSeF od 1.01.2028 | Dz.U. 2026 poz. 1745 | bez wpływu |
| Przychód sprzed dwóch lat przy danych autoryzujących | Dz.U. 2026 poz. 1526 | tak już działa |
| Ulgi w zeznaniu za 2027 r. (krew, robotyzacja, likwidacja części odliczeń) | Dz.U. 2026 poz. 1541 | do nowych wzorów pod koniec 2027 r. |

**Otwarte:** VAT 8% na paliwa obowiązuje do 31.12.2026 (Dz.U. 2026 poz. 1288). Przedłużenia nie ogłoszono; pilnuje tego źródło „obniżone stawki VAT”.
Bez przedłużenia od 1 stycznia wraca 23%, więc stawkę paliwa w kartotece towarów trzeba wtedy zmienić.

## 6. Zgłoszenia #8–#10 — wynik sprawdzenia (2026-12-30)

| Akt | Czego dotyczy | Program |
|---|---|---|
| Dz.U. 2026 poz. 1771 (#8 i #10) | tokeny KSeF: nowa ważność i nowy rodzaj tokenu od 1.01.2027 | logowanie bez zmian; dodane ostrzeżenie o końcu ważności tokenu, terminy w ADR-099 §1 |
| Dz.U. 2026 poz. 1771 (#8 i #10) | certyfikat i token ograniczone do jednego NIP | bez zmian; program loguje się zawsze w kontekście NIP firmy |
| Dz.U. 2026 poz. 1771 (#8 i #10) | uprawnienie do identyfikatorów zbiorczych | bez wpływu, program ich nie używa |
| Dz.U. 2026 poz. 1776 (#9) | program pilotażowy leczenia zapalenia stawów | bez wpływu, składki zdrowotnej nie dotyczy |

## 7. Zgłoszenia #12–#15 — wynik sprawdzenia (2026-12-31)

| Akt | Czego dotyczy | Program |
|---|---|---|
| Dz.U. 2026 poz. 1803 (#12 i #15) | § 1: termin w § 11c rozporządzenia o obniżonych stawkach VAT przesunięty z 31.12.2026 na 31.01.2027; § 2: obowiązuje od dnia ogłoszenia (29.12.2026) | kod bez zmian, nieaktualny był tylko zapis w §5: stawka 8% na paliwa zostaje do 31.01.2027 |
| Dz.U. 2026 poz. 1800 (#13) | właściwość urzędów skarbowych od 1.01.2027: informacja OKI-IN, podatek od wartości aktywów osób spoza Polski, zgłoszenia i deklaracje z art. 138w i 138y oraz wpłata z art. 138z ustawy o VAT | bez wpływu, program nie sporządza tych dokumentów ani wpłat |
| Dz.U. 2026 poz. 1801 (#13) | przeciwdziałanie praniu pieniędzy (m.in. rejestr beneficjentów rzeczywistych, system SIGIIF); art. 2: sposób przekazywania informacji z art. 84a § 2 Ordynacji; od 1.01.2027, część od 1.04.2027, 1.10.2027 i 1.01.2028 | bez wpływu, program nie przekazuje tych informacji i nie korzysta z tego rejestru |
| Dz.U. 2026 poz. 1783, 1784 i 1792 (#14) | świadczenia zdrowotne: trombektomia, program pilotażowy po traumie, opieka hospicyjna | bez wpływu, składki zdrowotnej nie dotyczą |

**Paliwa (zastępuje „Otwarte” z §5):** 8% obowiązuje do 31.01.2027. Stawkę paliwa w kartotece towarów trzeba zmienić na 23%
dopiero od 1.02.2027, o ile termin nie zostanie znowu przesunięty. Listy towarów z § 11c nie było w pobranym materiale
(rozporządzenie bazowe ma tekst sprzed dodania tego paragrafu); to, że chodzi o paliwa, wynika z §5 (Dz.U. 2026 poz. 1288).

## 8. Zgłoszenia #17–#19 — wynik sprawdzenia (2027-01-01)

| Akt | Czego dotyczy | Program |
|---|---|---|
| Dz.U. 2026 poz. 1804 (#18 i #19) | świadczenia opieki zdrowotnej: taryfy, kontrole NFZ, czas pracy i wynagrodzenia osób wykonujących zawody medyczne; w art. 193 nowe brzmienie wykroczeń, także dotyczących składki; od 31.01.2027 | bez wpływu, odliczanie składki zdrowotnej się nie zmienia |
| Dz.U. 2026 poz. 1814 (#19) | refundacja leków i prawo farmaceutyczne; od 1.01.2027, część później | bez wpływu, składki zdrowotnej nie dotyczy |
| Dz.U. 2026 poz. 1811 § 1 pkt 1, pkt 2 lit. a tiret drugie, pkt 5 (#17) | z deklaracji i ewidencji JPK_V7 znika podatek od wewnątrzwspólnotowego nabycia środków transportu (dotąd P_35 i K_35), także z pomniejszeń podatku należnego; od okresów od 1.01.2027 | **wymaga zmiany programu i decyzji właściciela** — pozycja zostaje poza `known.json` |
| Dz.U. 2026 poz. 1811 § 1 pkt 2 lit. a tiret pierwsze, lit. b i pkt 3 (#17) | import towarów z art. 33a: obok zgłoszenia celnego także zgłoszenie uzupełniające i rozliczenie zamknięcia | bez zmian w programie, numer, datę i kontrahenta wpisuje użytkownik |
| Dz.U. 2026 poz. 1811 § 1 pkt 2 lit. c (#17) | GTU_05, GTU_06 i GTU_08: nowe numery pozycji załącznika nr 15 | bez zmian, słownik GTU wskazuje przepis bez numerów pozycji |
| Dz.U. 2026 poz. 1811 § 1 pkt 4 (#17) | § 11b rozporządzenia: termin z 31.12.2026 na 30.06.2030, bez słów „w systemie elektroenergetycznym” | bez zmian, w programie nie ma tego terminu; samej treści § 11b nie było w pobranym materiale (tekst bazowy sprzed jego dodania) |

**Otwarte (Dz.U. 2026 poz. 1811):** program nie wypełnia K_35 sam, ale pozwala go wpisać w ewidencji każdego miesiąca,
a plik pomniejsza wtedy P_38 o P_35 (`JpkV7DeclarationCalculator`, `JpkV7Fields.SaleTaxMinus`). Za okresy od stycznia 2027
dałoby to zaniżony podatek należny. Propozycja: jak dla pola spoza wzoru miesiąca (`JpkV7Fields.MissingField`) — nie przyjmować
K_35 od okresu 202701 i wstrzymywać plik z taką kwotą; do tego opisy w `VatEntryContracts` i `JpkVatContracts`. Wzór XSD
JPK_V7(3) nadal ma P_35 i K_35 jako pola nieobowiązkowe.
