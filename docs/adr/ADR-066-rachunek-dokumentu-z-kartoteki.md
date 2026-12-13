# ADR-066: rachunek bankowy dokumentu — domyślny rachunek sprzedawcy przy przelewie

Data: 2026-12-07. **Status: PRZYJĘTY przez właściciela 2026-12-07, wdrożony** (formularz dokumentu).
**Zmieniony decyzją właściciela 2026-12-12 (§6): program nie wpisuje rachunku do dokumentu — tylko pokazuje domyślny.**
**Przy przelewie bez wybranego rachunku plik FA(3) i wizualizacja PDF podają domyślny rachunek z kartoteki (§7).**
Punkty 2.4, 2.5 i 3 (wstawianie i wymiana rachunku, `IsAutomatic`) są nieaktualne; 2.1–2.3 (który rachunek jest domyślny) obowiązują.

Powiązane: ADR-049 (`doc.DocumentBankAccounts` wskazuje `core.ContractorBankAccounts`), ADR-018 §3.9 i
AGENTS.md (najwyżej jeden domyślny rachunek na kontrahenta i grupę waluty, także grupę bez waluty),
ADR-065 (wizualizacja PDF — rachunek trafia do `Platnosc/RachunekBankowy`).

## 1. Polecenie właściciela (2026-12-07)

Po obejrzeniu wizualizacji faktury z formą płatności „przelew” bez numeru rachunku:

> Jeżeli faktura jest Przelew, jeżeli waluta jest PLN, to automatycznie bierzesz rachunek domyślny
> z kartoteki kontrahenta. Nic nie trzeba dodatkowo wybierać. On po prostu ma się zapisać sam w momencie
> wybrania przelew, a przy zmianie waluty zmienić. Dobrze, że rachunek jest zapisywany w dokumencie
> i jak użytkownik wybierze/wpisze inny, to jest ważniejsze.

## 2. Decyzje

1. **Przelew** = forma płatności, której słownik ma „forma FA(3)” = 6 (Przelew). Kod formy płatności
   jest edytowalny przez użytkownika, więc nie porównujemy kodu ani nazwy.
2. **Rachunek do zapłaty to rachunek sprzedawcy** (strona w roli „Sprzedawca”): przy sprzedaży — własna
   firma (kontrahent 0), przy zakupie — dostawca.
3. **Wybór rachunku:** aktywny rachunek domyślny sprzedawcy w walucie dokumentu. Dla PLN (i dokumentu bez
   waluty) — domyślny rachunek PLN, a gdy go nie ma — domyślny rachunek bez waluty. Dla innej waluty tylko
   rachunek tej waluty.
4. **Kiedy:** program wstawia rachunek sam, gdy użytkownik wybierze formę „przelew”, oraz wymienia go
   przy zmianie waluty albo sprzedawcy (gdy dokument ma przelew). Brak domyślnego rachunku dla nowej
   waluty — rachunek wstawiony przez program znika. Bez pytań i potwierdzeń.
5. **Wybór użytkownika jest ważniejszy:** jeżeli dokument ma rachunek (nie faktora) wybrany przez
   użytkownika, program niczego nie zmienia. Rachunek wstawiony przez program przestaje być „automatyczny”,
   gdy użytkownik wybierze inny.
6. **Otwarcie dokumentu niczego nie zmienia** (także dokumentów z importów z przelewem bez rachunku) —
   formularz nie staje się „zmieniony” bez działania użytkownika.
7. Rachunek zapisuje się w dokumencie zwykłym „Zapisz” (`doc.DocumentBankAccounts`), jak dotąd.

## 3. Rozwiązanie

- `DocumentEditor` (Desktop): śledzi formę płatności w wierszach płatności, walutę i strony; odczyt rachunków
  sprzedawcy przez istniejące `GET …/contractors/{id}/bank-accounts` (prawo odczytu kontrahentów; bez niego
  rachunek wybiera się ręcznie jak dotąd). Rachunki jednego kontrahenta są czytane raz na formularz.
- `BankAccountRow.IsAutomatic` — znacznik tylko w pamięci formularza (nie trafia do bazy ani do porównania
  zmian); zmiana rachunku przez użytkownika go zdejmuje.
- Bez zmian API i bazy.

## 4. Testy

`DocumentDesktopTests.Documents_TransferTakesSellerDefaultAccountForCurrency_UserChoiceWins` — przelew
z pustą walutą bierze domyślny rachunek PLN, zmiana na EUR — rachunek EUR, brak domyślnego PLN — rachunek
bez waluty, wybór użytkownika zostaje przy zmianie waluty, otwarcie dokumentu niczego nie dopisuje.

## 5. Poza zakresem

- Uzupełnianie rachunku w dokumentach już zapisanych (np. z FakturaXL) — tylko przez działanie użytkownika
  w formularzu.
- Rachunek faktora (`IsFactorAccount`) — zawsze ręcznie.

## 6. Zmiana decyzji (właściciel, 2026-12-12)

> Wprowadzam fakturę, mogę ale nie muszę wybrać rachunek do zapłaty. Jak nie wybiorę to w dokumencie jest null
> i program pokazuje domyślny z kartoteki kontrahenta, a jak wybiorę to ten który wybrałem. Nie powinno być tak,
> że program sam po cichu wpisuje do dokumentu domyślny rachunek bankowy.

1. **Program nigdy sam nie wpisuje rachunku do dokumentu** — ani przy wyborze przelewu, ani przy zmianie waluty
   czy sprzedawcy. `doc.DocumentBankAccounts` zawiera wyłącznie rachunki wybrane przez użytkownika (albo
   zapisane przez import z treści faktury).
2. **Bez wybranego rachunku formularz pokazuje** (napis pod „Rachunki na fakturze”) domyślny rachunek sprzedawcy
   z kartoteki według pkt 2.2–2.3 — na dziś, przy każdej zmianie waluty i sprzedawcy, niezależnie od formy płatności.
   Napis nie jest daną dokumentu: nie zmienia zapisu ani porównania zmian. Po wybraniu rachunku napis znika.
3. Wybrany rachunek dokument trzyma jako odnośnik do kartoteki i pokazuje jego aktualny numer (stabilizacja 2, A14).
4. Zapisanych wcześniej dokumentów nie zmieniamy: rachunku wstawionego kiedyś przez program nie da się odróżnić
   od wybranego (znacznik był tylko w pamięci), więc zostaje — usunąć go może użytkownik.
5. Rozwiązanie: `DocumentEditor.DefaultAccountText`/`DefaultAccountLoading` (Desktop), odczyt rachunków jak w §3;
   bez zmian API i bazy. Testy: `DocumentDesktopTests.Documents_NoAccountChosen_ShowsSellerDefaultAccountWithoutWritingIt`,
   `Stability_DefaultAccountLookupFailuresAndLateResponseIgnored`.
6. Plik FA(3) i wizualizacja PDF — §7.

## 7. Rachunek w pliku FA(3) i wizualizacji PDF (właściciel, 2026-12-12)

> Tak, jeśli przelew to mają podawać domyślny rachunek z kartoteki kontrahenta.

1. Dokument **bez żadnego rachunku**, z formą płatności „przelew” (forma FA(3) = 6 w którymkolwiek wierszu płatności)
   i z jednym sprzedawcą: plik FA(3) budowany z tabel (`DocumentFaSource`, także wizualizacja PDF i jej sprawdzenie)
   podaje w `Platnosc/RachunekBankowy` domyślny rachunek sprzedawcy z kartoteki — na dziś, według reguły pkt 2.3.
2. Dokument w bazie się nie zmienia (`doc.DocumentBankAccounts` zostaje puste). Rachunek wybrany przez użytkownika ma
   pierwszeństwo — wtedy plik podaje tylko wybrane rachunki.
3. Brak domyślnego rachunku dla waluty, kilka pasujących albo kilku sprzedawców — plik bez rachunku (program nie zgaduje).
4. Regułę wyboru ma jedno miejsce: `BankAccountDefaults.Choose` (SharedContracts) — używają jej formularz (napis)
   i serwer. Oryginał faktury z KSeF nie podlega tej regule (zawsze treść wystawcy).
5. Testy: `BankAccountDefaultsTests`, `KsefApiSqlTests` (przelew bez rachunku — `NrRB` domyślnego rachunku w pliku
   zgodnym z XSD, dokument bez rachunku).

## 8. Rachunek z importowanej faktury (właściciel, 2026-12-13)

> Na fakturze od Orange nie ma nr rach. bankowego […] może przy imporcie jednak zapisujmy ten numer — jeśli nie
> bezpośrednio w rekordzie faktury, to przynajmniej w kartotece kontrahenta, a w ogóle to chyba i tu, i tu.

1. Rachunek podany w samej fakturze nie jest zgadywaniem programu, tylko treścią dokumentu. Import (FakturaXL —
   `<nr_konta_bankowego>` sprzedawcy; KSeF — `Platnosc/RachunekBankowy/NrRB`) zapisuje go:
   - w kartotece sprzedawcy (w kosztach kontrahent, w przychodach firma — kontrahent 0), gdy takiego numeru tam nie ma
     (porównanie bez spacji i myślników, NRB z „PL” albo bez); nowy wpis z audytem `ContractorBankAccount`, **nie
     domyślny** (domyślny wybiera użytkownik); z FakturaXL także nazwa banku i waluta, gdy je podano;
   - jako rachunek dokumentu (`doc.DocumentBankAccounts`, odnośnik do wpisu kartoteki).
2. Numer sprawdza wspólny walidator (`IBankAccountValidator`); niepoprawnego import nie zapisuje — uwaga przy pobraniu
   z numerem faktury. Koszt bez kontrahenta (brak numeru podatkowego) — rachunku nie zapisujemy (nie ma karty).
3. Dokumenty z FakturaXL zapisane wcześniej bez rachunku: ponowne pobranie tej samej treści dopisuje sam rachunek (akcja
   „dopisanie rachunku bankowego”, treść dokumentu bez zmian, także gdy dokument jest w ewidencji VAT); dokument
   poprawiony ręcznie zostaje bez zmian.
4. Pkt 2–7 nadal obowiązują przy wpisywaniu dokumentu w formularzu: program sam nie wybiera rachunku.
5. Jedno miejsce reguły: `ImportedBankAccounts` (Core.Infrastructure/Imports). Testy: `FakturaXlTests`,
   `FakturaXlSqlTests`, `KsefApiSqlTests`.
6. Okienka stron w formularzu dokumentu (polecenie właściciela 2026-12-13: „rachunek w okienku sprzedawcy, w okienku
   nabywcy również, jeśli przelew”): okienko „Sprzedawca” pokazuje rachunek wybrany w dokumencie, a bez wyboru — domyślny
   rachunek sprzedawcy z kartoteki z dopiskiem „nie zapisany w dokumencie”; okienko „Nabywca” pokazuje domyślny rachunek
   nabywcy z kartoteki w walucie dokumentu tylko przy formie płatności „przelew” (forma FA(3) = 6). Oba napisy są tylko
   informacją — nie trafiają do dokumentu (`DocumentEditor.ShowAccounts`, ta sama reguła `BankAccountDefaults`).
