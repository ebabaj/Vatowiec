# ADR-066: rachunek bankowy dokumentu — domyślny rachunek sprzedawcy przy przelewie

Data: 2026-12-07. **Status: PRZYJĘTY przez właściciela 2026-12-07, wdrożony** (formularz dokumentu).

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
