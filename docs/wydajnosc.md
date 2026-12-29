# Wydajność pracy z dokumentami całego roku

Pomiar sprawdza, jak program działa w firmie z 1000, 10 000 i 50 000 dokumentów w jednym roku.
Decyzje i powody zmian opisuje [ADR-109](adr/ADR-109-wydajnosc-pracy-z-calym-rokiem.md).

## Jak powtórzyć pomiar

Zatrzymaj API i usługę Operations, skompiluj program w Debug i nie uruchamiaj w tym czasie niczego innego:

```powershell
dotnet run --project tools/database/Vatowiec.DatabaseTools -c Debug --no-build -- performance po serwer
dotnet run --project tools/database/Vatowiec.DatabaseTools -c Debug --no-build -- performance po okno
```

1. „po” to dowolna nazwa pomiaru. Części „serwer” i „okno” uruchamiaj po kolei, bo razem zakłóciłyby sobie wyniki.
2. Do sprawdzenia pojedynczej zmiany wystarczy jedna firma, np. `serwer:50000` (około minuty).
3. Pierwsze uruchomienie zakłada fikcyjne firmy w bazach `Vatowiec_Wydajnosc_*`. Zostają między pomiarami, żeby porównywać te same
   dane; usuwa je polecenie `cleanup-performance`. Baz developerskich pomiar nie rusza.
4. Wyniki trafiają do katalogu `artifacts/performance`, poza repozytorium: tabela czasów, najdłuższe zapytania SQL z parametrami
   i skróty odpowiedzi serwera.
5. **Porównaj pliki `*-odpowiedzi.txt` dwóch pomiarów.** Skrót obejmuje całą odpowiedź, także kwoty i kolejność wierszy. Inny skrót znaczy,
   że zmiana zepsuła wynik, a nie tylko go przyspieszyła. Pomiar sprawdza też, że każda firma podaje tylko swoje dokumenty.

Część „okno” używa prawdziwego okna programu, klienta i API, ale bez karty graficznej i sieci. Czasy na innym komputerze będą inne, ważne są proporcje.

## Wyniki z 2026-12-29

Komputer z 14 wątkami i 32 GB pamięci, SQL Server 2025 Express, kompilacja Debug. „Błąd” znaczy, że program nie dostał odpowiedzi
w 20 sekund albo serwer odmówił z powodu zbyt wielu dokumentów. Każda komórka: przed → po.

### Odczyty z serwera

| Czynność | 1000 | 10 000 | 50 000 |
| --- | --- | --- | --- |
| Dokumenty: pierwsza porcja | 439 ms → 274 ms | 3,1 s → 162 ms | 9,6 s → 156 ms |
| Dokumenty: dalsza porcja | 1,5 s → 214 ms | **błąd** → 154 ms | **błąd** → 231 ms |
| Dokumenty: sortowanie po kontrahencie | 1,8 s → 248 ms | **błąd** → 322 ms | **błąd** → 659 ms |
| Dokumenty: sortowanie po kwocie, dalsza porcja | 1,8 s → 238 ms | **błąd** → 147 ms | **błąd** → 179 ms |
| Dokumenty: sortowanie po kategorii VAT | 3,1 s → 248 ms | **błąd** → 467 ms | **błąd** → 1,3 s |
| Dokumenty: filtr po kontrahencie | 337 ms → 197 ms | 1,3 s → 276 ms | 7,2 s → 677 ms |
| Dokumenty: szukanie tekstu | 218 ms → 104 ms | 1,2 s → 133 ms | 7,8 s → 236 ms |
| Dokumenty: tylko do uzupełnienia | 1,0 s → 248 ms | 7,2 s → 196 ms | **błąd** → 211 ms |
| Dokumenty: liczba dokumentów | 26 ms → 29 ms | 35 ms → 34 ms | 166 ms → 143 ms |
| Dokumenty: liczby przy miesiącach | 707 ms → 148 ms | **błąd** → 511 ms | **błąd** → 2,2 s |
| Dokumenty: wartości filtra: kontrahent | 85 ms → 41 ms | 369 ms → 218 ms | 1,6 s → 543 ms |
| Dokumenty: wartości filtra: rejestr VAT | 131 ms → 122 ms | 348 ms → 155 ms | 1,4 s → 468 ms |
| Dokumenty: jeden dokument | 17 ms → 25 ms | 17 ms → 20 ms | 18 ms → 18 ms |
| KPiR: cały rok | 85 ms → 30 ms | 310 ms → 202 ms | 1,0 s → 859 ms |
| KPiR: ostatni miesiąc | 31 ms → 69 ms | 153 ms → 117 ms | 407 ms → 385 ms |
| KPiR: dokumenty do ujęcia | 126 ms → 30 ms | 443 ms → 124 ms | 841 ms → 415 ms |
| KPiR: liczby przy miesiącach | 26 ms → 68 ms | 98 ms → 94 ms | 307 ms → 267 ms |
| Rejestry VAT: pierwsza porcja | 110 ms → 117 ms | 124 ms → 106 ms | 242 ms → 223 ms |
| Rejestry VAT: dalsza porcja | 138 ms → 123 ms | 131 ms → 161 ms | 192 ms → 213 ms |
| Rejestry VAT: zakup, pierwsza porcja | 119 ms → 128 ms | 129 ms → 153 ms | 168 ms → 186 ms |
| Rejestry VAT: sortowanie po kontrahencie | 184 ms → 95 ms | 875 ms → 208 ms | 5,0 s → 748 ms |
| Rejestry VAT: filtr po kontrahencie | 139 ms → 54 ms | 472 ms → 176 ms | 1,7 s → 562 ms |
| Rejestry VAT: sumy sprzedaży | 109 ms → 140 ms | 178 ms → 187 ms | 716 ms → 734 ms |
| Rejestry VAT: sumy zakupu | 95 ms → 38 ms | 142 ms → 104 ms | 453 ms → 451 ms |
| Rejestry VAT: dokumenty do ujęcia | 208 ms → 183 ms | **błąd** → 301 ms | **błąd** → 1,2 s |
| Rejestry VAT: liczby przy miesiącach | 186 ms → 173 ms | 264 ms → 255 ms | 1,1 s → 1,2 s |

### Okno programu: kiedy widać wynik

| Czynność | 1000 | 10 000 | 50 000 |
| --- | --- | --- | --- |
| Dokumenty: otwarcie | 1,1 s → 629 ms | 2,0 s → 616 ms | 7,3 s → 598 ms |
| Dokumenty: zmiana zaznaczenia | 6 ms → 11 ms | 6 ms → 9 ms | 9 ms → 10 ms |
| Dokumenty: kolejna porcja | 838 ms → 273 ms | 3,6 s → 253 ms | 12,1 s → 230 ms |
| Dokumenty: sortowanie | 3,3 s → 516 ms | **błąd** → 542 ms | **błąd** → 1,1 s |
| Dokumenty: filtr | 671 ms → 383 ms | 1,5 s → 701 ms | 6,6 s → 1,7 s |
| KPiR: otwarcie | 526 ms → 412 ms | 577 ms → 529 ms | 1,3 s → 1,1 s |
| KPiR: zmiana zaznaczenia | 7 ms → 6 ms | 7 ms → 6 ms | 5 ms → 5 ms |
| KPiR: sortowanie | 209 ms → 146 ms | 230 ms → 166 ms | 363 ms → 221 ms |
| KPiR: filtr | 106 ms → 65 ms | 100 ms → 72 ms | 132 ms → 102 ms |
| Rejestry VAT: otwarcie | 663 ms → 507 ms | 707 ms → 681 ms | 1,3 s → 1,3 s |
| Rejestry VAT: zmiana zaznaczenia | 12 ms → 9 ms | 9 ms → 9 ms | 5 ms → 9 ms |
| Rejestry VAT: sortowanie | 576 ms → 390 ms | 1,6 s → 558 ms | 5,8 s → 1,7 s |
| Rejestry VAT: filtr | 539 ms → 498 ms | 1,1 s → 895 ms | 3,3 s → 2,2 s |

### Okno programu: kiedy wszystko jest gotowe

Razem z liczbami przy miesiącach i szczegółami zaznaczonego dokumentu.

| Czynność | 1000 | 10 000 | 50 000 |
| --- | --- | --- | --- |
| Dokumenty: otwarcie | 1,8 s → 943 ms | 22,0 s → 1,1 s | 27,4 s → 2,6 s |
| Dokumenty: sortowanie | 4,0 s → 675 ms | 20,2 s → 990 ms | 20,1 s → 3,4 s |
| Dokumenty: filtr | 1,5 s → 591 ms | 21,5 s → 1,2 s | 26,6 s → 3,9 s |
| KPiR: otwarcie | 1,1 s → 984 ms | 1,1 s → 1,1 s | 2,0 s → 1,7 s |
| Rejestry VAT: otwarcie | 1,2 s → 1,0 s | 1,3 s → 1,1 s | 2,5 s → 2,5 s |

### Zapytania, responsywność i pamięć przy 10 000 dokumentów

„Przerwa” to najdłuższy czas, w którym okno nie odpowiadało na klawiaturę i mysz.

| Ekran i czynność | Żądania API | Zapytania SQL | Najdłuższa przerwa okna | Przydzielona pamięć |
| --- | --- | --- | --- | --- |
| Dokumenty: otwarcie | 13 → 13 | 154 → 155 | 195 → 73 ms | 103,6 → 32,6 MB |
| Dokumenty: zmiana zaznaczenia | 2 → 2 | 60 → 59 | 25 → 13 ms | 15,0 → 5,4 MB |
| Dokumenty: kolejna porcja | 2 → 2 | 20 → 18 | 64 → 32 ms | 5,6 → 4,8 MB |
| Dokumenty: sortowanie | 2 → 6 | 11 → 47 | 61 → 81 ms | 11,7 → 28,9 MB |
| Dokumenty: filtr | 6 → 6 | 43 → 44 | 216 → 67 ms | 100,1 → 31,4 MB |
| KPiR: otwarcie | 13 → 13 | 139 → 138 | 116 → 88 ms | 57,8 → 37,3 MB |
| KPiR: zmiana zaznaczenia | 2 → 2 | 34 → 34 | 36 → 13 ms | 12,8 → 4,3 MB |
| KPiR: sortowanie | 0 → 1 | 0 → 5 | 228 → 164 ms | 62,7 → 32,6 MB |
| KPiR: filtr | 0 → 0 | 0 → 0 | 98 → 70 ms | 32,5 → 17,1 MB |
| Rejestry VAT: otwarcie | 16 → 16 | 158 → 161 | 108 → 55 ms | 53,0 → 30,2 MB |
| Rejestry VAT: zmiana zaznaczenia | 2 → 2 | 34 → 34 | 27 → 13 ms | 16,2 → 5,4 MB |
| Rejestry VAT: sortowanie | 9 → 9 | 98 → 99 | 114 → 58 ms | 60,0 → 32,0 MB |
| Rejestry VAT: filtr | 10 → 10 | 101 → 101 | 172 → 152 ms | 58,6 → 37,8 MB |

Dokumenty do ujęcia w księdze: 1104 → 12 zapytań SQL.

Sortowanie dokumentów przed zmianą kończyło się błędem, więc program nie doszedł do szczegółów i liczb przy miesiącach. Stąd mniej żądań
i zapytań „przed”: teraz są to te same odczyty co przy filtrze. Podobnie „gotowe” po około 20 sekundach to chwila, w której program przestawał
czekać na liczby przy miesiącach, a nie ich pokazanie.

### Pamięć programu z otwartym ekranem

| Otwarty ekran | 1000 | 10 000 | 50 000 |
| --- | --- | --- | --- |
| Dokumenty | 19,2 → 19,9 MB | 18,1 → 19,9 MB | 17,4 → 18,7 MB |
| KPiR | 21,2 → 20,4 MB | 50,9 → 52,3 MB | 127,3 → 166,6 MB |
| Rejestry VAT | 19,6 → 18,9 MB | 19,7 → 24,1 MB | 31,5 → 40,4 MB |

Ten wynik waha się między pomiarami: dla księgi z 50 000 wpisów powtórzone próby dały 138,6 i 166,6 MB. Zmiany nie zmniejszyły pamięci zajmowanej
przez otwarty ekran; zmniejszyły tę przydzielaną chwilowo przy każdej czynności.

## Co sprawdzono i zostawiono

- **Wirtualizacja tabel** działa: istnieją tylko wiersze widoczne na ekranie, niezależnie od liczby dokumentów.
- **Księga całego roku** jest w pamięci programu w całości, stąd większe zużycie przy 50 000 dokumentów. Sortowanie, filtr i sumy
  nie pytają dzięki temu serwera, a arkusz zawsze zawiera wszystkie wpisy.
- **Zmiana zaznaczenia** czeka celowo 0,3 sekundy, zanim wczyta szczegóły. Bez tego przytrzymana strzałka wysyłałaby zapytanie o każdy mijany dokument.
