# ADR-109: Wydajność pracy z dokumentami całego roku

- **Status:** PRZYJĘTY i wdrożony 2026-12-29 (polecenie właściciela: „Przeprowadź przegląd i optymalizację wydajności VATowca podczas pracy z dokumentami całego roku”)
- **Pomiar i wyniki:** [wydajnosc.md](../wydajnosc.md)

## 1. Po co

Lista dokumentów firmy z 10 000 dokumentów w roku otwierała się kilka sekund, a dalszej części, sortowania
po kontrahencie ani liczb przy miesiącach program nie doczekał się wcale: po 20 sekundach klient przerywa odczyt.
Przyspieszenie nie może zmienić sum księgowych, kompletności eksportu ani izolacji firm.

## 2. Co spowalniało

1. **Dane liczone dla całego roku, a pokazywane dla stu wierszy.** Zapytanie o porcję listy liczyło kilkadziesiąt
   podzapytań dla każdego dokumentu spełniającego kryteria, a dopiero potem brało pierwsze sto.
2. **Kontrahent jako zagnieżdżone podzapytanie.** SQL Server nie mógł szukać po nim w indeksie i dla każdego wiersza
   przeglądał całą kartotekę adresów, osobno dla ulicy, numeru, kodu i miasta. Warunek firmy wykonywał się przy tym miliony razy.
3. **Reguła „ewidencja różni się od dokumentu”** liczyła sumy osobno dla każdego wiersza ewidencji i nie miała pasującego indeksu.
4. **Zapytania w pętli (N+1).** Dokumenty do ujęcia w księdze i w ewidencji przychodów pytały o kontrahentów osobno dla każdej daty
   wystawienia: ponad 1000 zapytań na jedno otwarcie widoku.
5. **Limit 5000 dokumentów** w widoku „do ujęcia” rejestrów VAT dotyczył dokumentów sprawdzanych, a nie pokazywanych.
   Firma z 10 000 dokumentów nie mogła otworzyć tego widoku wcale.
6. **Klient** budował komórki każdego wiersza kilka razy, przy sortowaniu odczytywał wartość wiersza przy każdym porównaniu,
   a zaznaczenie wpisu księgi odświeżało cały ekran.

## 3. Zasady

1. **Porcja listy ma dwa kroki:** najpierw same identyfikatory (kryteria, porządek, `Skip`/`Take`), potem dane tylko tych wierszy.
   Robi to `DocumentTableQuery.Items` i `VatEntryTableQuery.Page`; nowa lista porcjami ma robić tak samo.
   Gdy wiersz zniknie między odczytami, porcję czyta się od nowa, bo krótsza oznaczałaby koniec listy.
2. **Wartość używana w kilku kolumnach albo w sortowaniu** (kontrahent, jego nazwa na dzień, pierwsza i ostatnia kategoria) jest wierszem
   `OUTER APPLY`, w LINQ `from x in (…).Take(1).DefaultIfEmpty()`, a nie `let` z podzapytaniem.
3. **Nazwa na dzień** w listach pochodzi wprost z `core.ContractorNames`. Reguła jest ta sama co w `ContractorHistory.NameOn`
   i funkcji `core.ContractorNameOn`; zmieniaj wszystkie trzy razem.
4. **Różnicę kwot ewidencji i dokumentu** liczy na liście `DocumentTableQuery.ChangedAmounts` jednym przejściem po sumach. Zgodność
   z `VatEntryService.Differs` sprawdza test.
5. **Strony wielu dokumentów** czyta `DocumentStore.PartyViews` dla par kontrahent–data, trzema zapytaniami łącznie. Nie pytaj w pętli po dniach ani dokumentach.
6. **Filtr firmy w `CompanyDbContext`** jest zabezpieczeniem i zostaje w każdym zapytaniu, choć kosztuje.
7. **Klient:** zaznaczenie wiersza powiadamia tylko o zaznaczeniu, a nie o całym ekranie; komórki wiersza powstają raz, przy pierwszym pomiarze.
8. **Limit widoku** dotyczy wierszy pokazywanych. Program sprawdza do 200 000 dokumentów, pokazuje do 5000, a powyżej prosi o węższy okres.

## 4. Baza danych

Migracja `WydajnoscAdr109` dodaje w bazie firmy dwa indeksy i niczego więcej nie zmienia:

| Tabela | Indeks | Po co |
| --- | --- | --- |
| `doc.VatRegisterEntryBases` | `EntryId` z kwotami, kategorią i stawką | porównanie ewidencji z dokumentem, sumy części |
| `core.ContractorAddresses` | `ContractorId` | adres kontrahenta na liście i w dokumencie |

Dotychczasowe indeksy tych tabel miały warunek (`WHERE`), więc do zwykłego odczytu się nie nadawały.
Indeksu na dacie wystawienia nie dodano: lista zwykle obejmuje cały rok, czyli prawie całą tabelę, a odczyt porcji i bez niego jest szybki.

## 5. Czego nie zmieniono

1. Księga całego roku nadal przychodzi do programu w całości. Dzięki temu sortowanie, filtr i sumy są od ręki, a eksport jest kompletny.
2. Szczegóły zaznaczonego dokumentu to stałe około 20 krótkich zapytań (razem kilkadziesiąt milisekund), niezależnie od wielkości firmy.
3. Kolejność pliku JPK (`VatJpkOrder`) i sumy ewidencji liczą te same funkcje co wcześniej.
