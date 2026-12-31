# Pliki JPK: księga, ryczałt, środki trwałe — instrukcja

Ekran: **RAPORTY → Pliki JPK: księga, ryczałt, środki trwałe**. Do oglądania wystarcza prawo odczytu dokumentów, do wytworzenia pliku potrzebne jest
prawo ich edycji, a do wysyłki — prawo „Wysyłka deklaracji”.

| Plik | Co zawiera | Dla kogo |
| --- | --- | --- |
| JPK_PKPIR | podatkową księgę przychodów i rozchodów | skala podatkowa, podatek liniowy |
| JPK_EWP | ewidencję przychodów | ryczałt |
| JPK_ST | ewidencję środków trwałych i wartości niematerialnych | księga i ryczałt |

## 1. Plik roczny czy na żądanie

**Plik roczny** składa się po zakończeniu roku, do terminu zeznania. Pierwszy raz: do 30 kwietnia 2027 r. za 2026 r., jeżeli firma składa JPK_V7M.
Pozostałe firmy zaczynają od 2027 r. O tym, czy firma ma ten obowiązek, decydujesz Ty — program niczego nie blokuje.

**Plik na żądanie urzędu** można wytworzyć w każdej chwili, za okres z wezwania. Okres musi mieścić się w jednym roku; gdy wezwanie dotyczy kilku lat,
zrób osobny plik za każdy rok. Znak sprawy wpisz w polu **Znak sprawy** — zostanie w tabeli deklaracji, do pliku nie trafia.

JPK_ST za lata 2026–2028 nie składa się co roku, dlatego do tego czasu jest tylko tryb na żądanie.

## 2. Wytworzenie pliku

1. Wybierz plik, rodzaj okresu i rok albo daty.
2. Wybierz **Przelicz**. Program pokaże podsumowanie i listę uwag.
3. Uzupełnij pola pod podsumowaniem, jeżeli dotyczą firmy:
   - **Spis na początek** i **Spis na koniec** — tylko gdy spisu nie ma w księdze. Jeśli towarów i materiałów nie było, wpisz 0,00.
   - **Wynagrodzenia w naturze ujęte podwójnie** — zwykle puste.
   - **Metoda kasowa w podatku dochodowym** — tylko gdy firma ją wybrała.
   - **Wpisy bez kontrahenta** — patrz punkt 4.
4. Popraw uwagi oznaczone „do poprawy”. Dopóki są na liście, plik nie powstanie. Uwagi „do sprawdzenia” tylko przypominają.
5. Wybierz ponownie **Przelicz**, a potem **Wytwórz plik**.

Plik jest sprawdzony oficjalnym schematem Ministerstwa Finansów i zapisany w `Dokumenty\[Firma]\Raporty\JPK`. Trafia też do tabeli
**RAPORTY → Deklaracje** ze statusem „Wytworzony”.

Jeżeli za ten sam okres jest już niewysłany plik, program zapyta, czy go zastąpić.

## 3. Poprawianie uwag

Zaznacz uwagę i naciśnij Ctrl+O. Otworzy się wpis księgi, wpis ewidencji przychodów albo karta środka. Po zamknięciu wrócisz do tego samego pliku.

**Uzupełnij kontrahentów…** wpisuje z kartoteki brakujący kraj, nazwę i adres we wszystkich wpisach okresu, według danych na dzień dokumentu.
Pól już wypełnionych nie zmienia, a zamknięte miesiące pomija.

## 4. Wpisy bez kontrahenta

Raport fiskalny, lista płac czy odpisy amortyzacyjne nie mają kontrahenta, a wzór pliku wymaga tych pól. Program wpisze tam słowo „brak”, gdy
zaznaczysz na to zgodę. Księgi to nie zmienia.

Ministerstwo Finansów nie wyjaśniło, co wpisywać w takim przypadku. Przed pierwszą prawdziwą wysyłką zapytaj Krajową Informację Skarbową albo doradcę
podatkowego.

## 5. Korekta

Jeśli po złożeniu pliku rocznego zmieniła się księga, wytwórz go jeszcze raz za ten sam rok. Program sam oznaczy go jako korektę, a w zakładce **Różnice od
złożonego pliku** pokaże wiersze dodane, usunięte i zmienione. Gdy nic się nie zmieniło, korekta nie powstanie.

Pliku na żądanie się nie koryguje. Można wytworzyć nowy.

## 6. Wysyłka

Na liście **Deklaracje** zaznacz plik i wybierz **Wyślij do MF…**, tak samo jak przy JPK_V7. Każdy plik można podpisać profilem zaufanym albo podpisem
kwalifikowanym. Kwotą przychodu zamiast podpisu może posłużyć się tylko osoba fizyczna, i nie przy JPK_ST
ani przy plikach ryczałtu za okres do końca 2021 r.

Plik na żądanie można też przekazać urzędowi na nośniku. Nie wysyłaj go pocztą elektroniczną.

## 7. Lata przed 2026 r.

Dla starszych okresów program sam wybiera poprzedni wzór pliku. Są one dostępne tylko w trybie na żądanie:

- księga — wzór JPK_PKPIR(2);
- ryczałt — wzór JPK_EWP(1) do 2020 r., (2) za 2021 r., (3) za lata 2022–2025. Program poprosi o województwo, powiat i gminę;
- środki trwałe — osobnego pliku nie było. Przy ryczałcie za lata 2022–2025 wykaz środków jest częścią JPK_EWP(3); w pozostałych przypadkach
  zostaje wydruk ewidencji.

## 8. Wydruk podsumowania

**Zapisz podsumowanie do PDF** tworzy plik z okresem, sumami, obliczeniem dochodu, uwagami i różnicami korekty. Zapisuje się obok plików JPK, a jego wygląd
zmienia administrator instalacji: [wydruki](wydruki.md).
