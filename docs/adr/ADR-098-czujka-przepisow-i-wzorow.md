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
6. Nocna naprawa zgłoszeń pomija etykietę `czujka` — wymagają decyzji, a nie poprawki błędu.

## 4. Czego nie robi

Katalogu Centralnego Repozytorium Wzorów nie da się czytać skryptem, więc nowych wzorów
PIT i VAT-UE nie wykryje — stąd przypomnienie. Nie czyta komunikatów i objaśnień MF.

Strony `www.gov.pl` i `crd.gov.pl` nie odpowiadają serwerom GitHuba (dwa biegi 2026-12-26).
Bieg na GitHubie pomija te 10 źródeł i wypisuje, czego nie sprawdził. To samo polecenie
uruchomione na komputerze w Polsce sprawdza wszystkie 32:
`python tools/watch/watch_sources.py --issues`.

Od 2026-12-26 robi to co noc zadanie na komputerze właściciela, przed naprawą zgłoszeń
(polecenie właściciela). Tytuł zgłoszenia jest wspólny, więc oba biegi nie zgłaszają tej samej
zmiany dwa razy. Wynik jest w dzienniku nocnego zadania. Błąd czujki nie zatrzymuje naprawy.

Testy: `python -m unittest discover -s tools/watch` (odpowiedzi fikcyjne, bez sieci).
Lista źródeł i sposób odczytu stron MF pochodzą z eLiczydła (MIT).
