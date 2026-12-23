# ADR-061: aktywna komórka tabeli, karta kontrahenta z dokumentu i okienka stron dokumentu

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05** (polecenie właściciela;
rozwiązanie szczegółowe zaproponował agent).

**Zmiana 2026-12-23 ([ADR-092](ADR-092-uklad-lista-i-szczegoly.md) §3.5):** Enter przechodzi wiersz niżej jak w Excelu; rekord otwiera Ctrl+O
albo przycisk.

Źródło: uwagi właściciela po zapisaniu nabywcy z dokumentu: „Podaj kod wyskakuje w niewidocznym miejscu —
zorientowałem się dopiero po pasku przewijania. Polecenie powinno otwierać kartotekę ze szczegółami
kontrahenta i kursorem w polu kod. Z wyraźną informacją, że kod jest niezbędny do zapisania. Po zapisaniu,
zamknięciu szczegółów kontrahenta, wracam w to samo miejsce dokumentu.” — „Na dokumencie w jednym małym
oknie chcę widzieć podstawowe dane sprzedawcy, a w drugim podstawowe dane nabywcy.” — „Jak rozpocząć edycję
komórki? Dwuklik działa, ale nie F2. Nie wiadomo, w której komórce jestem — zaznacza się cały wiersz (to
dobrze), ale chcę też widzieć aktywną komórkę i móc w niej od razu pisać.”

Rozszerza: ADR-057 (wspólne tabele, edycja w komórce), ADR-058 („Zapisz w kartotece” przy stronie
dokumentu), ADR-059 (karta kontrahenta), ADR-050 (dane strony na dzień wystawienia).

## 1. Aktywna komórka we wspólnych tabelach

1. Zaznaczony jest nadal **cały wiersz**; dodatkowo jedna komórka tego wiersza jest **aktywna** —
   ma granatową ramkę (2 px). Aktywna kolumna jest wspólna dla wszystkich wierszy tabeli.
2. **← / →** przesuwają aktywną komórkę (tabela przewija się w poziomie, żeby była widoczna);
   **↑ / ↓** jak dotąd zmieniają wiersz. Kliknięcie komórki czyni ją aktywną.
3. **F2** zaczyna edycję aktywnej komórki (zaznaczony cały tekst); **pisanie** (litera, cyfra, znak)
   zaczyna edycję i zastępuje treść wpisanym znakiem. W edycji: **Enter** zapisuje i zostaje w wierszu,
   **↑ / ↓** zapisuje i przechodzi do wiersza wyżej/niżej, **Tab / Shift+Tab** zapisuje i przechodzi
   do komórki obok, **Esc** anuluje, wyjście z pola zapisuje.
4. Komórka nieedytowalna (albo podgląd bez prawa edycji): F2 działa jak dotąd — otwiera szczegóły
   (kartę kontrahenta, pozycję); pisanie nic nie robi.
5. **Enter** na wierszu nadal otwiera szczegóły (zasada ADR-057). Zmiana Entera na edycję komórki wymaga
   osobnej decyzji właściciela.
6. Dotyczy każdej tabeli z edycją w komórce (kartoteka kontrahentów, adresy/kontakty/rachunki karty);
   pozostałe tabele pokazują aktywną komórkę i reagują na ← / →.

## 1a. Gęsta tabela (uwaga właściciela 2026-12-05: „niedociągnięte linie siatki, zaznaczona komórka
mniejsza od komórki, po co te wiersze są takie wysokie”)

1. Wiersz ma **jedną linię tekstu** (28 px), nagłówek 34 px; dłuższy tekst ucinany wielokropkiem,
   pełna treść w dymku. Zastępuje „dwa wiersze tekstu” z ADR-057.
2. Komórki wypełniają całą wysokość wiersza — pionowe linie siatki dochodzą do linii poziomych,
   ramka aktywnej komórki ma rozmiar komórki (białe tło, granatowa ramka 2 px).
3. Wiersz tabeli nie ma czarnej ramki fokusu (zasłaniała aktywną komórkę); zaznaczenie pokazuje tło.
4. Odstęp tekstu w komórce 6 px w poziomie; edytor komórki wypełnia komórkę.

## 1b. Zwarty podgląd karty kontrahenta (uwaga właściciela: „nic nie widać, brak różnicy między etykietą
a danymi, po co pola niewypełnione, odstępy między wierszami”)

**Zmienione przez [ADR-062](ADR-062-tozsamosc-kontrahenta-i-komorki-adresu.md) pkt 4 (2026-12-05):** w podglądzie nie ma
zakładki „Dane główne”; pod nazwą zawsze Dane / Numery / Adres (tylko rejestrowy), pod nimi zakładki; bez
wiersza „Rejestry”.

1. W **podglądzie** zakładka „Dane główne” nie pokazuje formularza z polami. Zamiast niego krótkie
   grupy w liniach: **Dane** (kod lub „poza kartoteką”, kraj, status), **Numery** (NIP, VAT UE, REGON,
   KRS, BDO, IDWew, PESEL z prawem), **Adres** (rejestrowy i do korespondencji obowiązujące dziś,
   pierwszy kontakt), **Grupa** (nadrzędny, podmioty grupy), **Rejestry** (data stanu wykazu MF,
   środowisko). Pokazujemy **tylko wypełnione** dane; kilka danych mieści się w jednej linii.
2. Etykieta mała i szara, wartość pogrubiona i ciemna; wartości da się zaznaczyć i skopiować.
3. Nazwa jest w nagłówku karty; linia faktów pod nazwą nie powtarza się w podglądzie zakładki „Dane główne”.
4. Adres i kontakt do podglądu czyta klient z istniejącego API pozycji (bez zmian serwera); błąd odczytu
   nie blokuje karty.
5. **Edycja** zostaje formularzem z polami (pola puste też, bo można je wypełnić), z mniejszymi odstępami.

## 2. Karta kontrahenta z dokumentu

1. Strona dokumentu (zakładka Strony i okienka stron, pkt 3) ma przyciski **„Karta kontrahenta”**
   (podgląd) i **„Zapisz w kartotece…”**. Pole „Kod w kartotece” wpisywane w wierszu strony (ADR-058)
   zniknęło.
2. Karta otwiera się **w miejscu dokumentu** (cały obszar roboczy, działania w kolumnie po prawej jak
   w ADR-059). Dokument zostaje w pamięci: ten sam dokument, zakładka i niezapisane zmiany.
3. „Zapisz w kartotece…” dla kontrahenta bez kodu: karta **w edycji, kursor w polu Kod**, nad kartą
   wyraźny pasek: „Kontrahent z dokumentu nie jest jeszcze w kartotece. Wpisz kod (nazwę skróconą) —
   bez kodu nie da się go zapisać w kartotece. Po zapisie Esc wraca do dokumentu.” Zapis z pustym kodem
   jest wstrzymany (błąd przy polu Kod). Zapis idzie zwykłą ścieżką karty (walidacja, ostrzeżenia,
   wersja, audyt). Można przy okazji uzupełnić inne dane, sprawdzić w rejestrach, dodać adres.
4. Działanie „Zamknij (Esc)” nazywa się wtedy **„Wróć do dokumentu (Esc)”**. Pytanie o porzucenie zmian
   dotyczy tylko niezapisanych zmian karty — niezapisany dokument pod spodem go nie wywołuje.
5. Po powrocie odświeżają się etykiety listy wyboru kontrahentów (kod) i okienka stron dokumentu.
6. Twoja firma (kontrahent 0) nie wymaga kodu; „Zapisz w kartotece…” wymaga prawa `EditContractors`,
   „Karta kontrahenta” — `ViewContractors`.

## 3. Okienka „Sprzedawca” i „Nabywca” na dokumencie

1. Pod tytułem formularza dokumentu dwa małe okienka obok siebie: **Sprzedawca** i **Nabywca** —
   nazwa, NIP (nr podatkowy z krajem dla zagranicznych) i numer VAT UE, adres rejestrowy (i adres do
   korespondencji, jeśli jest), stan w kartotece („W kartotece: KOD” / „Poza kartoteką (bez kodu)”
   wyróżnione / „Twoja firma”) oraz przyciski z pkt 2. Teksty da się zaznaczyć i skopiować.
2. Okienko pokazuje pierwszą stronę w roli o kodzie `Seller` / `Buyer` (role z `ref.DocumentPartyRoles`);
   brak strony — „nie wskazano”. Strony nadal wybiera się na zakładce Strony.
3. Dane są z kartoteki **na dzień wystawienia** (ADR-050; bez daty — na dziś), nie z treści faktury.
   Zapisany dokument startuje z danymi z odpowiedzi API (`DocumentResponse.PartyViews`); zmiana strony
   lub daty wystawienia doczytuje dane nowym zapytaniem
   `POST /api/v1/companies/{companyId}/documents/party-views` (`DocumentPartyViewsRequest`: do 20 Id
   kontrahentów i data; prawo `ViewDocuments`, CSRF). Zapytanie tylko czyta — te same reguły co
   `PartyViews` zapisanego dokumentu. `DocumentPartyView` dostał pola `Code`, `CountryCode`, `TaxId`,
   `VatEuId`. Błąd odczytu nie blokuje formularza (zostaje nazwa z listy wyboru).

## 4. Pliki

- `Desktop/ConfigurableTable.cs` — dziedziczona właściwość `CurrentColumn`, ← / →, F2, pisanie,
  `AfterCellEdit`; `Desktop/TableCells.cs` — ramka aktywnej komórki, `BeginEdit(kolumna, tekst)`, klawisze
  w edycji; `TableStyles.axaml` — styl `currentCell`.
- `Desktop/ViewModels/MainViewModel.CardFromDocument.cs` — otwarcie karty z dokumentu, wymagany kod,
  powrót do dokumentu; `DocumentPartyBox.cs`, `DocumentEditor` — okienka stron;
  `DocumentsViewModel.OpenContractorCard`/`ContractorCardClosed`; `DocumentsView.axaml` — okienka
  i przyciski; `CardStyles.axaml` — `cardNotice`.
- `Api/Endpoints/DocumentEndpoints.cs` — `party-views`; `SharedContracts/DocumentContracts.cs`.

## 5. Testy

- `DocumentPartyRegisterTests` — okienko nabywcy z danymi i stanem „poza kartoteką”; „Zapisz
  w kartotece…” otwiera kartę w edycji z wymaganym kodem; zapis bez kodu wstrzymany; zapis z kodem;
  powrót do tego samego niezapisanego dokumentu bez pytania o porzucenie; odświeżone okienko; podgląd
  karty z dokumentu bez wymogu kodu.
- `WorkspaceUiTests` (natywne okno) — tabela adresów: → przesuwa aktywną komórkę, F2 edytuje aktywną
  komórkę, wpisany znak zaczyna edycję; zrzut `table-current-cell.png`.
